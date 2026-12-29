using Common;
using OpenGL;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Structures
{
    /// <summary>
    /// # 굴뚝 연기 (ChimneySmoke)
    /// 둘레의 굴뚝을 모아 연기를 그린다. 디퍼드가 끝난 화면 위에 덮는다
    ///
    /// ## 하는 일
    /// 1. `REFRESH_TIME` 초마다 굴뚝의 목록을 새로 모은다. 가까운 존은 저장소에서, 먼 존은 `StructureFarZone` 에서
    /// 2. 매 프레임 카메라 뒤의 것을 빼고, 먼 것부터 늘어놓아 버퍼에 올린다
    /// 3. 그리기 호출 한 번으로 그린다. 뭉치의 움직임은 버텍스 셰이더가 시계로 구한다
    ///
    /// ---
    /// > 뭉치의 자리를 저장하지 않으므로 CPU 가 할 일은 굴뚝의 목록뿐이다
    /// > 마을 만들기가 놓은 굴뚝은 `LitShare` 만큼만 불을 땐다. 손으로 놓은 굴뚝은 늘 땐다
    /// ! 디퍼드가 올린 UBO (카메라, 조명, 대기)를 읽는다. 디퍼드, 강, 안개를 그린 뒤에 그린다
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class ChimneySmoke : IDisposable
    {
        private const int PUFF_COUNT = 32;              // 굴뚝 하나의 뭉치 수. ChimneySmoke.vert 와 같아야 한다
        private const int VERTICES_PER_PUFF = 6;        // 뭉치 하나의 꼭짓점 수
        private const int MAX_CHIMNEYS = 1024;          // 한 번에 그리는 굴뚝의 최대 수. 넘으면 나머지는 그리지 않는다
        private const float REFRESH_TIME = 0.5f;        // 굴뚝의 목록을 새로 모으는 간격 (초)
        private const float MAX_DISTANCE = 2900.0f;     // 그리는 거리 (m). ChimneySmoke.vert 의 uFade.y 와 같다
        private const float SMOKE_REACH = 60.0f;        // 연기가 굴뚝에서 벗어나는 최대 거리 (m). 카메라 뒤의 굴뚝을 뺄 때 쓴다
        private const float MOUTH_DEPTH = 0.42f;        // 굴뚝의 윗면에서 연기 구멍까지 (m). PieceMeshBuilder.BuildChimney 의 구멍 가운데이다
        private const float DRIFT_SHARE = 0.3f;         // 바람의 빠르기 가운데 연기가 따라가는 비율. 집 사이의 바람은 들판보다 약하다
        private const int NOISE_SIZE = 128;             // 무늬 한 변 (픽셀)
        private const int NOISE_CELLS = 8;              // 가장 큰 얼룩의 수 (무늬 한 변에)
        private const int NOISE_OCTAVES = 4;            // 겹치는 얼룩의 수

        /// <summary>모아 둔 굴뚝 하나. 원점에서 멀어도 흔들리지 않게 월드 자리를 double 로 갖는다</summary>
        private struct Source
        {
            public double X;        // 월드 X (m)
            public double Y;        // 월드 Y (m)
            public float Z;         // 연기가 나오는 높이 (월드, m)
            public float Seed;      // 굴뚝마다의 난수 (0 ~ 1)
        }

        private readonly StructureStore _store;                 // 가까운 구조물
        private readonly StructureStreamer _streamer;           // 먼 존
        private readonly StructureGround _ground;               // 화면에 그려지는 땅. 먼 굴뚝을 거친 지형에 맞춘다
        private readonly ChimneySmokeShader _shader;            // 연기 셰이더
        private readonly List<StructureFarZone> _farZones = new List<StructureFarZone>();       // 먼 존 (재사용)
        private readonly List<Source> _sources = new List<Source>();                            // 불을 때는 굴뚝
        private readonly float[] _keys = new float[MAX_CHIMNEYS];                               // 늘어놓는 값 (거리의 제곱에 음수를 붙인 것)
        private readonly Vertex4f[] _instances = new Vertex4f[MAX_CHIMNEYS];                    // 올릴 굴뚝 (카메라 상대 자리와 난수)
        private uint _vao;                                      // 꼭짓점 배열
        private uint _buffer;                                   // 굴뚝 버퍼
        private uint _noise;                                    // 무늬 텍스처
        private float _refreshTimer;                            // 목록을 새로 모을 때까지 남은 시간 (초)

        /// <summary>연기를 그리는가</summary>
        public bool IsEnabled { get; set; } = true;

        /// <summary>마을 만들기가 놓은 굴뚝 가운데 불을 때는 비율 (0 ~ 1). 나중에 때와 계절이 바꾼다</summary>
        public float LitShare { get; set; } = 0.55f;

        /// <summary>풀과 나무가 함께 읽는 바람</summary>
        public Wind Wind { get; set; }

        /// <summary>안개. 연기가 안개에 잠긴 만큼 옅어진다. 없으면 null</summary>
        public FogRenderer Fog { get; set; }

        /// <summary>둘레에서 불을 때는 굴뚝의 수</summary>
        public int LitCount => _sources.Count;

        /// <summary>마지막으로 그린 굴뚝의 수</summary>
        public int DrawnCount { get; private set; }

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        /// <param name="store">가까운 구조물</param>
        /// <param name="streamer">먼 존을 가진 스트리머</param>
        /// <param name="ground">화면에 그려지는 땅</param>
        public ChimneySmoke(string projectPath, StructureStore store, StructureStreamer streamer, StructureGround ground)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _streamer = streamer ?? throw new ArgumentNullException(nameof(streamer));
            _ground = ground ?? throw new ArgumentNullException(nameof(ground));

            _shader = new ChimneySmokeShader(projectPath);
            _noise = UploadNoise(MakeNoise());
            CreateBuffer();
        }

        /// <summary>
        /// 연기를 그린다. 디퍼드로 그린 화면이 붙어 있고 뷰포트가 그 크기여야 한다.
        /// </summary>
        /// <param name="duration">이번 프레임 시간 (초)</param>
        /// <param name="eye">카메라 자리 (월드)</param>
        /// <param name="forward">카메라가 보는 쪽 (단위벡터)</param>
        /// <param name="depth">G-버퍼의 선형 깊이 텍스처</param>
        /// <param name="airLut">공기의 색 표 (`SkyLutShader.AirTexture`)</param>
        /// <param name="width">화면 너비 (픽셀)</param>
        /// <param name="height">화면 높이 (픽셀)</param>
        public void Render(float duration, Vertex3f eye, Vertex3f forward, uint depth, uint airLut, int width, int height)
        {
            DrawnCount = 0;
            if (!IsEnabled) return;

            _refreshTimer -= duration;
            if (_refreshTimer <= 0.0f)
            {
                _refreshTimer = REFRESH_TIME;
                CollectSources(eye);
            }

            int count = FillInstances(eye, forward);
            if (count == 0) return;
            DrawnCount = count;

            Gl.BindBuffer(BufferTarget.ArrayBuffer, _buffer);
            Gl.BufferData(BufferTarget.ArrayBuffer, (uint)(MAX_CHIMNEYS * Marshal.SizeOf<Vertex4f>()), IntPtr.Zero, BufferUsage.StreamDraw);   // 앞 프레임이 아직 읽는 버퍼를 기다리지 않게 새로 받는다
            StructureInstanceBuffer.SetSubData(BufferTarget.ArrayBuffer, _instances, count * Marshal.SizeOf<Vertex4f>(), 0);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);

            bool isDepthTested = Gl.IsEnabled(EnableCap.DepthTest);
            bool isCulled = Gl.IsEnabled(EnableCap.CullFace);
            Gl.Disable(EnableCap.DepthTest);        // 가려졌는지는 셰이더가 G-버퍼의 깊이로 본다
            Gl.Disable(EnableCap.CullFace);
            Gl.Enable(EnableCap.Blend);
            Gl.BlendFunc(BlendingFactor.One, BlendingFactor.OneMinusSrcAlpha);

            _shader.Bind();
            _shader.LoadTextures(depth, _noise, airLut);
            _shader.LoadFog(Fog);
            _shader.LoadScreenSize(width, height);
            if (Wind != null) _shader.LoadWind(Wind.Flow, Wind.Speed * DRIFT_SHARE);
            Gl.BindVertexArray(_vao);
            Gl.DrawArraysInstanced(PrimitiveType.Triangles, 0, PUFF_COUNT * VERTICES_PER_PUFF, count);
            Gl.BindVertexArray(0);
            _shader.Unbind();

            Gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
            Gl.Disable(EnableCap.Blend);
            if (isDepthTested) Gl.Enable(EnableCap.DepthTest);
            if (isCulled) Gl.Enable(EnableCap.CullFace);
        }

        /// <summary>GL 자원을 해제한다.</summary>
        public void Dispose()
        {
            _shader.Dispose();
            if (_vao != 0) Gl.DeleteVertexArrays(_vao);
            if (_buffer != 0) Gl.DeleteBuffers(_buffer);
            if (_noise != 0) Gl.DeleteTextures(_noise);
            _vao = 0;
            _buffer = 0;
            _noise = 0;
        }

        /// <summary>불을 때는 굴뚝을 새로 모은다.</summary>
        private void CollectSources(Vertex3f eye)
        {
            _sources.Clear();
            foreach (StructureZone zone in _store.Zones) AddZone(zone.ZoneX, zone.ZoneY, zone.GetChimneys(), eye);

            _streamer.CollectFarZones(_farZones);
            for (int i = 0; i < _farZones.Count; i++) AddZone(_farZones[i].ZoneX, _farZones[i].ZoneY, _farZones[i].Chimneys, eye);
        }

        private void AddZone(int zoneX, int zoneY, List<Chimney> chimneys, Vertex3f eye)
        {
            if (chimneys.Count == 0) return;

            int size = _store.ZoneSize;
            bool isHigh = _ground.IsHighDrawn(zoneX, zoneY, size);
            for (int i = 0; i < chimneys.Count; i++)
            {
                Chimney chimney = chimneys[i];
                if (chimney.IsGenerated && chimney.Seed >= LitShare) continue;

                double x = zoneX * (double)size + chimney.LocalX;
                double y = zoneY * (double)size + chimney.LocalY;
                if (Math.Abs(x - eye.x) > MAX_DISTANCE || Math.Abs(y - eye.y) > MAX_DISTANCE) continue;

                // 먼 집은 거친 지형에 맞춰 옮겨 그린다. 굴뚝도 그 땅 위에 있는 것으로 본다
                float top = chimney.TopZ;
                if (!isHigh) top = (_ground.GetLow((float)x, (float)y) + PieceKind.Chimney.Rise) ?? top;

                _sources.Add(new Source
                {
                    X = x,
                    Y = y,
                    Z = top - MOUTH_DEPTH,
                    Seed = chimney.IsGenerated ? chimney.Seed / LitShare : chimney.Seed
                });
            }
        }

        /// <summary>보일 수 있는 굴뚝을 먼 것부터 늘어놓는다. 수를 돌려준다.</summary>
        private int FillInstances(Vertex3f eye, Vertex3f forward)
        {
            int count = 0;
            for (int i = 0; i < _sources.Count && count < MAX_CHIMNEYS; i++)
            {
                Source source = _sources[i];
                float x = (float)(source.X - eye.x);
                float y = (float)(source.Y - eye.y);
                float z = source.Z - eye.z;
                if (x * forward.x + y * forward.y + z * forward.z < -SMOKE_REACH) continue;     // 카메라 뒤

                float square = x * x + y * y + z * z;
                if (square > MAX_DISTANCE * MAX_DISTANCE) continue;

                _keys[count] = -square;
                _instances[count] = new Vertex4f(x, y, z, source.Seed);
                count++;
            }
            Array.Sort(_keys, _instances, 0, count);
            return count;
        }

        private void CreateBuffer()
        {
            _vao = Gl.GenVertexArray();
            _buffer = Gl.GenBuffer();

            Gl.BindVertexArray(_vao);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _buffer);
            Gl.BufferData(BufferTarget.ArrayBuffer, (uint)(MAX_CHIMNEYS * Marshal.SizeOf<Vertex4f>()), IntPtr.Zero, BufferUsage.StreamDraw);
            Gl.EnableVertexAttribArray(ChimneySmokeShader.CHIMNEY_LOCATION);
            Gl.VertexAttribPointer(ChimneySmokeShader.CHIMNEY_LOCATION, 4, VertexAttribType.Float, false, 0, IntPtr.Zero);
            Gl.VertexAttribDivisor(ChimneySmokeShader.CHIMNEY_LOCATION, 1);
            Gl.BindVertexArray(0);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);
        }

        /// <summary>무늬를 되풀이되는 밉맵 텍스처로 올린다.</summary>
        private static uint UploadNoise(byte[] pixels)
        {
            uint texture = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, texture);

            GCHandle handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try
            {
                Gl.TexImage2D(TextureTarget.Texture2d, 0, InternalFormat.R8, NOISE_SIZE, NOISE_SIZE, 0,
                    PixelFormat.Red, PixelType.UnsignedByte, handle.AddrOfPinnedObject());
            }
            finally { handle.Free(); }

            Gl.GenerateMipmap(TextureTarget.Texture2d);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.LinearMipmapLinear);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, (int)TextureWrapMode.Repeat);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, (int)TextureWrapMode.Repeat);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            return texture;
        }

        /// <summary>크기가 다른 얼룩을 겹친 무늬. 가장자리가 이어지고, 가장 어두운 곳이 0, 가장 밝은 곳이 255 이다.</summary>
        private static byte[] MakeNoise()
        {
            float[] sum = new float[NOISE_SIZE * NOISE_SIZE];
            Random random = new Random(7);
            float weight = 1.0f;
            for (int octave = 0; octave < NOISE_OCTAVES; octave++)
            {
                int cells = NOISE_CELLS << octave;
                float[] lattice = new float[cells * cells];
                for (int i = 0; i < lattice.Length; i++) lattice[i] = (float)random.NextDouble();

                for (int y = 0; y < NOISE_SIZE; y++)
                    for (int x = 0; x < NOISE_SIZE; x++)
                        sum[y * NOISE_SIZE + x] += weight * SampleLattice(lattice, cells, x * cells / (float)NOISE_SIZE, y * cells / (float)NOISE_SIZE);
                weight *= 0.5f;
            }

            float min = float.MaxValue, max = float.MinValue;
            for (int i = 0; i < sum.Length; i++)
            {
                min = Math.Min(min, sum[i]);
                max = Math.Max(max, sum[i]);
            }

            byte[] pixels = new byte[sum.Length];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = (byte)((sum[i] - min) / (max - min) * 255.0f + 0.5f);
            return pixels;
        }

        /// <summary>격자의 값을 부드럽게 섞는다. 가장자리에서는 반대쪽 값으로 이어진다.</summary>
        private static float SampleLattice(float[] lattice, int cells, float x, float y)
        {
            int x0 = (int)x, y0 = (int)y;
            float u = x - x0, v = y - y0;
            u = u * u * (3.0f - 2.0f * u);
            v = v * v * (3.0f - 2.0f * v);

            int x1 = (x0 + 1) % cells, y1 = (y0 + 1) % cells;
            float low = lattice[y0 * cells + x0] * (1.0f - u) + lattice[y0 * cells + x1] * u;
            float high = lattice[y1 * cells + x0] * (1.0f - u) + lattice[y1 * cells + x1] * u;
            return low * (1.0f - v) + high * v;
        }
    }
}