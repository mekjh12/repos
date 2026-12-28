using Common;
using Common.Abstractions;
using OpenGL;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Terrain.Farm;

namespace Terrain.Streamer
{
    /// <summary>
    /// # 먼 땅의 쓰임새 (LandUseMap)
    /// 논, 밭, 마을의 흙바닥이 땅을 덮는 정도를 4 m 간격의 그림 한 장에 둔다. 정밀한 존이 없는 약 900 m 밖의 땅(중거리 지형)이 읽어 색을 칠한다
    ///
    /// ## 그림 (RGBA8, `SIDE` × `SIDE`)
    /// | 채널 | 내용 |
    /// |---|---|
    /// | R | 논의 흙이나 벼가 덮는 비율 |
    /// | G | 밭이 덮는 비율 |
    /// | B | 마당과 고샅의 흙이 덮는 비율 |
    /// | A | 가장 넓은 배미의 땅빛 번호 × 32 + 16. 작물의 종류와 때가 여기서 나온다 |
    ///
    /// ## 쪽
    /// - 그림을 중거리 타일(1,024 m) 크기의 쪽 8 × 8 로 나눈다. 쪽의 자리는 타일 번호를 8 로 나눈 나머지이다 -> 움직여도 그림을 밀지 않고, 새로 다가온 타일의 쪽만 바꾼다
    /// - 가까운 타일부터 하나씩 백그라운드에서 만든다. 논밭이나 집이 바뀌면 `SETTLE_TIME` 뒤에 그 쪽만 다시 만든다
    /// - 밉도 쪽마다 따로 만든다. R, G, B 는 평균이고, A 는 섞을 수 없는 번호라 가장 많이 덮은 것을 고른다
    ///
    /// ---
    /// > 저장하지 않는다. 논밭(`FarmStore`)과 저장된 구조물에서 언제든 다시 나온다
    /// > 칠할 것이 생기기 전에는 텍스처를 만들지 않는다 (22 MB)
    /// ! 메인 스레드 전용이다. 백그라운드에서는 `Bake` 만 부른다
    /// </summary>
    public sealed class LandUseMap : IDisposable
    {
        private const int TILE_SIZE = Constants.TERRAIN_TILE_SIZE_LOW;      // 쪽 하나가 덮는 거리 (m)
        private const int TEXEL = 4;                    // 텍셀의 크기 (m). inc_land_use.glsl 의 LAND_USE_TEXEL 과 같게
        private const int PAGE = TILE_SIZE / TEXEL;     // 쪽 한 변의 텍셀 수
        private const int PAGES = 8;                    // 그림 한 변의 쪽 수. 읽는 범위(7)보다 커야 겹치지 않는다
        private const int SIDE = PAGE * PAGES;          // 그림 한 변의 텍셀 수
        private const int LEVELS = 9;                   // 밉의 수. 쪽 하나가 텍셀 하나가 될 때까지
        private const int RADIUS = 3;                   // 읽는 거리 (타일). 중거리 지형의 범위와 같다
        private const int CHECKS = 4;                   // 한 프레임에 바뀌었는지 살피는 타일 수
        private const double SETTLE_TIME = 3.0;         // 바뀐 뒤 다시 만들기까지 기다리는 시간 (초). 마을을 만드는 동안 거듭 만들지 않는다
        private const int GL_TEXTURE_MAX_ANISOTROPY = 0x84FE;       // OpenGL.Net 의 열거형에 없는 값
        private const float MAX_ANISOTROPY = 8.0f;      // 비스듬히 볼 때 뭉개지지 않게 하는 정도

        /// <summary>쪽 하나의 상태</summary>
        private struct Page
        {
            public int TileX;           // 담긴 타일 X
            public int TileY;           // 담긴 타일 Y
            public bool IsKnown;        // 이 타일을 만든 적이 있는가
            public bool HasContent;     // 칠할 것이 있는가. 없으면 0 으로 차 있다
            public int Stamp;           // 만들 때의 내용의 버전
            public int SeenStamp;       // 마지막으로 본 버전
            public double SeenTime;     // 그 버전을 처음 본 때 (초)
        }

        /// <summary>백그라운드에서 만든 쪽</summary>
        private sealed class Baked
        {
            public int TileX;           // 타일 X
            public int TileY;           // 타일 Y
            public int Stamp;           // 부탁할 때의 버전
            public byte[][] Levels;     // 밉마다의 그림. 칠할 것이 없으면 null
        }

        private readonly Page[] _pages = new Page[PAGES * PAGES];           // 쪽마다의 상태
        private readonly List<(int x, int y)> _offsets = new List<(int, int)>();       // 가까운 것부터 늘어놓은 타일의 자리
        private readonly Stopwatch _clock = Stopwatch.StartNew();           // 기다린 시간을 재는 시계
        private Task<Baked> _task;          // 만드는 일 (null = 없음)
        private int _cursor;                // 다음에 살필 `_offsets` 의 번호
        private int _centerX = int.MinValue;        // 캐릭터가 있는 타일 X
        private int _centerY = int.MinValue;        // 캐릭터가 있는 타일 Y
        private FarmStore _farms;           // 월드의 논밭
        private IFarYards _yards;           // 먼 마을의 흙바닥
        private bool _isDescribed;          // 다 만든 것을 콘솔에 알렸는가
        private uint _texture;              // 그림 (0 = 아직 만들지 않음)

        /// <summary>월드의 논밭. null 이면 논밭을 칠하지 않는다</summary>
        public FarmStore Farms
        {
            get => _farms;
            set
            {
                _farms = value;
                Forget();
            }
        }

        /// <summary>먼 마을의 흙바닥. null 이면 칠하지 않는다</summary>
        public IFarYards Yards
        {
            get => _yards;
            set
            {
                _yards = value;
                Forget();
            }
        }

        /// <summary>그림의 바인드리스 핸들. 칠할 것이 없으면 0</summary>
        public ulong Handle { get; private set; }

        /// <summary>
        /// 생성자
        /// </summary>
        public LandUseMap()
        {
            for (int radius = 0; radius <= RADIUS; radius++)
                for (int y = -radius; y <= radius; y++)
                    for (int x = -radius; x <= radius; x++)
                        if (Math.Max(Math.Abs(x), Math.Abs(y)) == radius) _offsets.Add((x, y));
        }

        /// <summary>다 만든 쪽을 올리고, 새로 다가왔거나 바뀐 타일 하나를 맡긴다. 매 프레임 부른다 (GL 컨텍스트).</summary>
        /// <param name="tileX">캐릭터가 있는 중거리 타일 X</param>
        /// <param name="tileY">캐릭터가 있는 중거리 타일 Y</param>
        public void Update(int tileX, int tileY)
        {
            if (tileX != _centerX || tileY != _centerY)
            {
                _centerX = tileX;
                _centerY = tileY;
                _cursor = 0;
            }
            if (_task != null)
            {
                if (!_task.IsCompleted) return;
                if (_task.IsFaulted) Console.WriteLine($"[LandUse] 먼 땅의 색을 만들지 못함: {_task.Exception.InnerException}");
                else Apply(_task.Result);
                _task = null;
                return;     // 한 프레임에 올리는 일 하나만 한다
            }
            for (int i = 0; i < CHECKS && _task == null; i++)
            {
                (int x, int y) offset = _offsets[_cursor];
                _cursor = (_cursor + 1) % _offsets.Count;
                Check(tileX + offset.x, tileY + offset.y);
                if (_cursor == 0 && _task == null) Describe();
            }
        }

        /// <summary>GL 자원을 해제한다. 만들던 일은 끝나기를 기다린다.</summary>
        public void Dispose()
        {
            try { _task?.Wait(); }
            catch (AggregateException ex) { Console.WriteLine($"[LandUse] 먼 땅의 색을 만들지 못함: {ex.InnerException}"); }
            _task = null;
            if (_texture == 0) return;

            Gl.MakeTextureHandleNonResidentARB(Handle);
            Gl.DeleteTextures(_texture);
            _texture = 0;
            Handle = 0;
        }

        /// <summary>모두 새로 만들게 한다. 올라와 있는 그림은 새 그림이 나올 때 바뀐다.</summary>
        private void Forget()
        {
            for (int i = 0; i < _pages.Length; i++) _pages[i].IsKnown = false;
            _cursor = 0;
        }

        /// <summary>둘레를 처음으로 다 만들었을 때 한 번 콘솔에 알린다.</summary>
        private void Describe()
        {
            if (_isDescribed) return;
            _isDescribed = true;
            int count = 0;
            for (int i = 0; i < _pages.Length; i++) if (_pages[i].HasContent) count++;
            Console.WriteLine($"[LandUse] 먼 땅의 논밭과 마을: 둘레의 타일 {_offsets.Count}곳 가운데 {count}곳 ({_clock.Elapsed.TotalSeconds:F1}초)");
        }

        /// <summary>타일의 쪽이 옛것이면 새로 만들게 한다.</summary>
        private void Check(int tileX, int tileY)
        {
            int index = GetIndex(tileX, tileY);
            Page page = _pages[index];
            int stamp = GetStamp(tileX, tileY);
            if (!page.IsKnown || page.TileX != tileX || page.TileY != tileY)
            {
                // 다른 타일이 쓰던 쪽이다. 새 그림이 나올 때까지 그 타일의 논밭이 보이지 않게 비운다
                if (page.HasContent) Upload(tileX, tileY, null);
                _pages[index] = new Page { TileX = tileX, TileY = tileY, IsKnown = true, Stamp = stamp, SeenStamp = stamp };
                Request(tileX, tileY, stamp);
                return;
            }
            if (page.Stamp == stamp) return;

            if (page.SeenStamp != stamp)
            {
                page.SeenStamp = stamp;
                page.SeenTime = _clock.Elapsed.TotalSeconds;
                _pages[index] = page;
            }
            else if (_clock.Elapsed.TotalSeconds - page.SeenTime >= SETTLE_TIME) Request(tileX, tileY, stamp);
        }

        private void Request(int tileX, int tileY, int stamp)
        {
            FarmStore farms = _farms;
            IFarYards yards = _yards;
            _task = Task.Run(() => new Baked { TileX = tileX, TileY = tileY, Stamp = stamp, Levels = Bake(tileX, tileY, farms, yards) });
        }

        /// <summary>만든 쪽을 올린다. 그사이 다른 타일이 차지한 쪽이면 버린다.</summary>
        private void Apply(Baked baked)
        {
            int index = GetIndex(baked.TileX, baked.TileY);
            Page page = _pages[index];
            if (!page.IsKnown || page.TileX != baked.TileX || page.TileY != baked.TileY) return;

            if (baked.Levels != null || page.HasContent) Upload(baked.TileX, baked.TileY, baked.Levels);
            page.HasContent = baked.Levels != null;
            page.Stamp = baked.Stamp;
            _pages[index] = page;
        }

        /// <summary>쪽 하나를 텍스처에 올린다.</summary>
        /// <param name="levels">밉마다의 그림. null 이면 비운다</param>
        private void Upload(int tileX, int tileY, byte[][] levels)
        {
            if (_texture == 0) CreateTexture();
            int pageX = tileX & (PAGES - 1), pageY = tileY & (PAGES - 1);
            Gl.BindTexture(TextureTarget.Texture2d, _texture);
            Gl.PixelStore(PixelStoreParameter.UnpackAlignment, 4);
            for (int level = 0; level < LEVELS; level++)
            {
                int size = PAGE >> level;
                Gl.TexSubImage2D(TextureTarget.Texture2d, level, pageX * size, pageY * size, size, size, PixelFormat.Rgba, PixelType.UnsignedByte, levels != null ? levels[level] : new byte[size * size * 4]);
            }
            Gl.BindTexture(TextureTarget.Texture2d, 0);
        }

        /// <summary>0 으로 찬 그림을 만든다.</summary>
        private void CreateTexture()
        {
            _texture = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, _texture);
            GCHandle zeros = GCHandle.Alloc(new byte[SIDE * SIDE * 4], GCHandleType.Pinned);
            try
            {
                for (int level = 0; level < LEVELS; level++)
                    Gl.TexImage2D(TextureTarget.Texture2d, level, InternalFormat.Rgba8, SIDE >> level, SIDE >> level, 0, PixelFormat.Rgba, PixelType.UnsignedByte, zeros.AddrOfPinnedObject());
            }
            finally { zeros.Free(); }
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMaxLevel, LEVELS - 1);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.LinearMipmapLinear);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, (int)TextureWrapMode.Repeat);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, (int)TextureWrapMode.Repeat);
            Gl.TexParameter(TextureTarget.Texture2d, (TextureParameterName)GL_TEXTURE_MAX_ANISOTROPY, MAX_ANISOTROPY);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            Handle = Gl.GetTextureHandleARB(_texture);      // ! 만든 뒤에는 텍스처의 설정을 바꿀 수 없다. 내용은 바꿀 수 있다
            Gl.MakeTextureHandleResidentARB(Handle);
        }

        /// <summary>타일의 논밭과 구조물의 버전을 섞은 값</summary>
        private int GetStamp(int tileX, int tileY)
        {
            const int ZONES = TILE_SIZE / Constants.TERRAIN_ZONE_SIZE;
            int stamp = _yards?.GetVersion(tileX, tileY) ?? 0;
            if (_farms == null) return stamp;
            unchecked
            {
                for (int y = 0; y < ZONES; y++)
                    for (int x = 0; x < ZONES; x++) stamp = stamp * 31 + _farms.GetVersion(tileX * ZONES + x, tileY * ZONES + y);
            }
            return stamp;
        }

        private static int GetIndex(int tileX, int tileY) => (tileY & (PAGES - 1)) * PAGES + (tileX & (PAGES - 1));

        /// <summary>(백그라운드) 타일 하나의 그림과 밉을 만든다. 칠할 것이 없으면 null.</summary>
        private static byte[][] Bake(int tileX, int tileY, FarmStore farms, IFarYards yards)
        {
            const int ZONES = TILE_SIZE / Constants.TERRAIN_ZONE_SIZE;
            byte[] page = null;
            HashSet<FarmPlot> plots = new HashSet<FarmPlot>();      // 존의 경계에 걸친 배미는 여러 존에 들어 있다
            for (int y = 0; farms != null && y < ZONES; y++)
                for (int x = 0; x < ZONES; x++)
                {
                    ZoneFarm zone = farms.Find(tileX * ZONES + x, tileY * ZONES + y);
                    if (zone != null) plots.UnionWith(zone.Plots);
                }
            if (plots.Count > 0)
            {
                page = new byte[PAGE * PAGE * 4];
                FarmGround.DrawCover(tileX * (double)TILE_SIZE, tileY * (double)TILE_SIZE, plots, page, PAGE, TEXEL);
            }

            byte[] cover = yards == null ? null : new byte[PAGE * PAGE];
            if (cover != null && yards.Fill(tileX, tileY, cover, PAGE))
            {
                if (page == null) page = new byte[PAGE * PAGE * 4];
                for (int i = 0; i < cover.Length; i++) page[i * 4 + 2] = cover[i];
            }
            if (page == null) return null;

            byte[][] levels = new byte[LEVELS][];
            levels[0] = page;
            for (int level = 1; level < LEVELS; level++) levels[level] = Halve(levels[level - 1], PAGE >> level);
            return levels;
        }

        /// <summary>그림을 반으로 줄인다. 땅빛은 네 칸 가운데 논밭이 가장 많이 덮은 것을 고른다.</summary>
        /// <param name="size">줄인 그림 한 변의 텍셀 수</param>
        private static byte[] Halve(byte[] source, int size)
        {
            byte[] result = new byte[size * size * 4];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    int paddy = 0, dry = 0, yard = 0, most = -1;
                    byte tone = 0;
                    for (int k = 0; k < 4; k++)
                    {
                        int i = ((y * 2 + (k >> 1)) * size * 2 + x * 2 + (k & 1)) * 4, farm = source[i] + source[i + 1];
                        paddy += source[i];
                        dry += source[i + 1];
                        yard += source[i + 2];
                        if (farm <= most) continue;
                        most = farm;
                        tone = source[i + 3];
                    }
                    int to = (y * size + x) * 4;
                    result[to] = (byte)((paddy + 2) / 4);
                    result[to + 1] = (byte)((dry + 2) / 4);
                    result[to + 2] = (byte)((yard + 2) / 4);
                    result[to + 3] = tone;
                }
            return result;
        }
    }
}
