using Common;
using OpenGL;
using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Terrain.Streamer
{
    /// <summary>
    /// Mid 타일(1024m 커버, 257×257px)을 비동기로 스트리밍한다.
    /// ZoneReady 이후 Start()를 호출하고, _targetCount개 완료 시 일괄 교체한다.
    /// </summary>
    public sealed class MidTerrainStreamer : IDisposable
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const int TILE_PX = 257;    // 257
        private const int RADIUS = 3;
        private const int ELEV_BYTES = TILE_PX * TILE_PX * 4;        // Float32
        private const int NORMAL_BYTES = TILE_PX * TILE_PX * 4;        // RGBA8
        private const int EDGE_BYTES = TILE_PX * 4;                  // 열 1개 Float32

        // ── 필드 ─────────────────────────────────────────────────────
        private readonly string _basePath;
        private readonly int _worldMidTileSize;
        private readonly HashSet<string> _existingFiles;
        private int _currentCenterX = 0;
        private int _currentCenterY = 0;


        // 캐시 (메인스레드 전용)
        private readonly Dictionary<ValueTuple<int, int>, MidTileEntry> _cache
            = new Dictionary<ValueTuple<int, int>, MidTileEntry>();

        // 큐
        private readonly ConcurrentQueue<MidLoadJob> _normalQueue = new ConcurrentQueue<MidLoadJob>();
        private readonly ConcurrentQueue<MidLoadJob> _lowQueue = new ConcurrentQueue<MidLoadJob>();
        private readonly ConcurrentQueue<MidUploadJob> _uploadQueue = new ConcurrentQueue<MidUploadJob>();
        private readonly ConcurrentQueue<ValueTuple<int, int>> _failedQueue = new ConcurrentQueue<ValueTuple<int, int>>();

        // BgThread
        private readonly Thread _bgThread;
        private volatile bool _disposing = false;

        // 상태 (메인스레드 전용)
        private int _targetCount = 0;
        private int _readyCount = 0;
        private bool _isMidAllReady = false;
        private int _globalGen = 0;

        public static bool ReadyMidTerrainLoading = false;

        // ── 속성 ─────────────────────────────────────────────────────
        public bool IsAllReady { get { return _isMidAllReady; } }

        // ── 생성자 ───────────────────────────────────────────────────
        public MidTerrainStreamer(string basePath, int worldMidTileSize, HashSet<string> existingFiles)
        {
            _basePath = Path.GetFullPath(basePath);
            _existingFiles = existingFiles;
            _worldMidTileSize = worldMidTileSize;

            _bgThread = new Thread(BgLoop);
            _bgThread.IsBackground = true;
            _bgThread.Name = "MidTerrainIO";
            _bgThread.Start();
        }

        // ── 공개 API ─────────────────────────────────────────────────

        public void Start(int centerX, int centerY)
        {
            string testPath = GetElevPath(centerX, centerY);
            Console.WriteLine("[MidDBG] Start 호출: center=(" + centerX + "," + centerY + ")");
            Console.WriteLine("[MidDBG] 테스트 경로: " + testPath);
            Console.WriteLine("[MidDBG] 파일 존재 여부: " + _existingFiles.Contains(testPath));
            Console.WriteLine("[MidDBG] existingFiles 총 개수: " + _existingFiles.Count);

            // ★ 추가: existingFiles에서 mid 포함된 것 몇 개만 출력
            int cnt = 0;
            foreach (var f in _existingFiles)
            {
                if (f.IndexOf("mid", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Console.WriteLine("[MidDBG] existingFiles 샘플: " + f);
                    if (++cnt >= 3) break;
                }
            }
            // ★ 끝

            _targetCount = 0;
            _readyCount = 0;
            _isMidAllReady = false;

            for (int dy = -RADIUS; dy <= RADIUS; dy++)
            {
                for (int dx = -RADIUS; dx <= RADIUS; dx++)
                {
                    int tx = centerX + dx;
                    int ty = centerY + dy;
                    var key = new ValueTuple<int, int>(tx, ty);

                    // 이미 캐시에 업로드된 타일 → readyCount 선반영, Enqueue 생략
                    MidTileEntry existing;
                    if (_cache.TryGetValue(key, out existing) && existing.IsUploaded)
                    {
                        _targetCount++;
                        _readyCount++;
                        continue;
                    }

                    // 파일 유무 사전 검사
                    string elevPath = GetElevPath(tx, ty);
                    string normalPath = GetNormalPath(tx, ty);
                    if (!_existingFiles.Contains(elevPath) || !_existingFiles.Contains(normalPath))
                        continue;

                    _targetCount++;

                    // 캐시 entry 생성 또는 Generation 갱신
                    if (!_cache.ContainsKey(key))
                        _cache[key] = new MidTileEntry();
                    _cache[key].Generation = _globalGen;

                    var job = new MidLoadJob
                    {
                        TileX = tx,
                        TileY = ty,
                        Generation = _globalGen,
                        ElevPath = elevPath,
                        NormalPath = normalPath,
                    };

                    bool isCenter = Math.Abs(dx) <= 1 && Math.Abs(dy) <= 1;
                    if (isCenter) _normalQueue.Enqueue(job);
                    else _lowQueue.Enqueue(job);
                }
            }

            // 전부 재사용 타일인 경우
            if (_targetCount > 0 && _readyCount >= _targetCount)
                ActivateMid();
        }

        public void Reset(int newCenterX, int newCenterY)
        {
            _globalGen++;
            _isMidAllReady = false;
            _readyCount = 0;

            // 큐 비우기
            MidLoadJob lj;
            while (_normalQueue.TryDequeue(out lj)) { }
            while (_lowQueue.TryDequeue(out lj)) { }

            MidUploadJob uj;
            while (_uploadQueue.TryDequeue(out uj))
            {
                ArrayPool<byte>.Shared.Return(uj.ElevBuf);
                ArrayPool<byte>.Shared.Return(uj.NormalBuf);
                ReturnBuf(uj.ElevEdge);
            }

            // 범위 밖 타일 GL 삭제 (ToList로 foreach 중 Remove 방지)
            var toRemove = _cache.Keys
                .Where(k => Math.Abs(k.Item1 - newCenterX) > RADIUS ||
                            Math.Abs(k.Item2 - newCenterY) > RADIUS)
                .ToList();

            foreach (var key in toRemove)
            {
                MidTileEntry e = _cache[key];
                // ★ 추가: Bindless 해제
                if (e.ElevHandle != 0) { Gl.MakeTextureHandleNonResidentARB(e.ElevHandle); e.ElevHandle = 0; }
                if (e.NormalHandle != 0) { Gl.MakeTextureHandleNonResidentARB(e.NormalHandle); e.NormalHandle = 0; }

                if (e.ElevTexId != 0) Gl.DeleteTextures(e.ElevTexId);
                if (e.NormalTexId != 0) Gl.DeleteTextures(e.NormalTexId);
                ReturnBuf(e.PendingEdge);
                e.PendingEdge = null;
                _cache.Remove(key);
            }

            Start(newCenterX, newCenterY);
        }

        public void Update(float x, float y)
        {
            GetTileCoord(x, y, out int tx, out int ty);
            _currentCenterX = tx;
            _currentCenterY = ty;

            // IO 실패 처리 (BgThread → 메인스레드)
            ValueTuple<int, int> failed;
            while (_failedQueue.TryDequeue(out failed))
            {
                _targetCount--;
                if (_targetCount > 0 && _readyCount >= _targetCount)
                    ActivateMid();
            }

            DrainUploadQueue();
        }

        public uint GetElevTexture(int tx, int ty)
        {
            MidTileEntry e;
            if (_cache.TryGetValue(new ValueTuple<int, int>(tx, ty), out e) && e.IsUploaded)
                return e.ElevTexId;
            return 0;
        }

        public uint GetNormalTexture(int tx, int ty)
        {
            MidTileEntry e;
            if (_cache.TryGetValue(new ValueTuple<int, int>(tx, ty), out e) && e.IsUploaded)
                return e.NormalTexId;
            return 0;
        }

        public ulong GetElevHandle(int tx, int ty)
        {
            MidTileEntry e;
            if (_cache.TryGetValue(new ValueTuple<int, int>(tx, ty), out e) && e.IsUploaded)
                return e.ElevHandle;
            return 0;
        }

        public ulong GetNormalHandle(int tx, int ty)
        {
            MidTileEntry e;
            if (_cache.TryGetValue(new ValueTuple<int, int>(tx, ty), out e) && e.IsUploaded)
                return e.NormalHandle;
            return 0;
        }

        // ── 내부 ─────────────────────────────────────────────────────

        private void DrainUploadQueue()
        {
            MidUploadJob job;
            while (_uploadQueue.TryDequeue(out job))
            {
                var key = new ValueTuple<int, int>(job.TileX, job.TileY);
                MidTileEntry entry;

                // Generation 재검사
                if (!_cache.TryGetValue(key, out entry) || entry.Generation != job.Generation)
                {
                    ArrayPool<byte>.Shared.Return(job.ElevBuf);
                    ArrayPool<byte>.Shared.Return(job.NormalBuf);
                    ReturnBuf(job.ElevEdge);
                    continue;
                }

                UploadElevTexture(entry, job.ElevBuf);
                UploadNormalTexture(entry, job.NormalBuf);

                ArrayPool<byte>.Shared.Return(job.ElevBuf);
                ArrayPool<byte>.Shared.Return(job.NormalBuf);

                // ★ Bindless 핸들 생성
                if (entry.ElevHandle == 0)
                {
                    entry.ElevHandle = Gl.GetTextureHandleARB(entry.ElevTexId);
                    Gl.MakeTextureHandleResidentARB(entry.ElevHandle);
                }
                if (entry.NormalHandle == 0)
                {
                    entry.NormalHandle = Gl.GetTextureHandleARB(entry.NormalTexId);
                    Gl.MakeTextureHandleResidentARB(entry.NormalHandle);
                }

                entry.PendingEdge = job.ElevEdge; // Stitch 후 반환
                entry.IsUploaded = true;

                _readyCount++;
                if (_targetCount > 0 && _readyCount >= _targetCount)
                    ActivateMid();
            }
        }

        private void ActivateMid()
        {
            StitchMidEdges();

            foreach (var kvp in _cache)
            {
                ReturnBuf(kvp.Value.PendingEdge);
                kvp.Value.PendingEdge = null;
            }

            _isMidAllReady = true;
            Console.WriteLine(string.Format("[MidTerrainStreamer] Mid 활성화 ({0}/{1})", _readyCount, _targetCount));
        }

        private void StitchMidEdges()
        {
            const int N = TILE_PX;
            var t2d = (BufferTarget)Gl.TEXTURE_2D;

            // 수평: (x-1, y) 오른쪽 열 → (x, y) 왼쪽 열
            foreach (var kvp in _cache)
            {
                MidTileEntry dst = kvp.Value;
                if (!dst.IsUploaded) continue;

                var srcKey = new ValueTuple<int, int>(kvp.Key.Item1 - 1, kvp.Key.Item2);
                MidTileEntry src;
                if (!_cache.TryGetValue(srcKey, out src) || !src.IsUploaded) continue;

                Gl.CopyImageSubData(src.ElevTexId, t2d, 0, N - 1, 0, 0,
                                    dst.ElevTexId, t2d, 0, 0, 0, 0, 1, N, 1);
                Gl.CopyImageSubData(src.NormalTexId, t2d, 0, N - 1, 0, 0,
                                    dst.NormalTexId, t2d, 0, 0, 0, 0, 1, N, 1);
            }

            // 수직: (x, y-1) 아랫 행 → (x, y) 윗 행
            foreach (var kvp in _cache)
            {
                MidTileEntry dst = kvp.Value;
                if (!dst.IsUploaded) continue;

                var srcKey = new ValueTuple<int, int>(kvp.Key.Item1, kvp.Key.Item2 - 1);
                MidTileEntry src;
                if (!_cache.TryGetValue(srcKey, out src) || !src.IsUploaded) continue;

                Gl.CopyImageSubData(src.ElevTexId, t2d, 0, 0, N - 1, 0,
                                    dst.ElevTexId, t2d, 0, 0, 0, 0, N, 1, 1);
                Gl.CopyImageSubData(src.NormalTexId, t2d, 0, 0, N - 1, 0,
                                    dst.NormalTexId, t2d, 0, 0, 0, 0, N, 1, 1);
            }
        }

        // ── BgThread ─────────────────────────────────────────────────

        private void BgLoop()
        {
            while (!_disposing)
            {
                // ★ 추가: 플래그가 참이 될 때까지 대기
                if (!ReadyMidTerrainLoading)
                {
                    Thread.Sleep(50);
                    continue;
                }

                MidLoadJob job;
                if (!_normalQueue.TryDequeue(out job) && !_lowQueue.TryDequeue(out job))
                {
                    Thread.Sleep(5);
                    continue;
                }

                byte[] elevBuf = ArrayPool<byte>.Shared.Rent(ELEV_BYTES);
                byte[] normalBuf = ArrayPool<byte>.Shared.Rent(NORMAL_BYTES);
                byte[] edgeBuf = ArrayPool<byte>.Shared.Rent(EDGE_BYTES);

                try
                {
                    using (var fs = File.OpenRead(job.ElevPath))
                        fs.Read(elevBuf, 0, ELEV_BYTES);

                    using (var fs = File.OpenRead(job.NormalPath))
                        fs.Read(normalBuf, 0, NORMAL_BYTES);

                    // 왼쪽 열(열 0) Edge 추출
                    for (int row = 0; row < TILE_PX; row++)
                        System.Buffer.BlockCopy(elevBuf, row * TILE_PX * 4, edgeBuf, row * 4, 4);

                    _uploadQueue.Enqueue(new MidUploadJob
                    {
                        TileX = job.TileX,
                        TileY = job.TileY,
                        Generation = job.Generation,
                        ElevBuf = elevBuf,
                        NormalBuf = normalBuf,
                        ElevEdge = edgeBuf,
                    });

                }
                catch (Exception ex)
                {
                    Console.WriteLine(string.Format("[MidTerrainStreamer] IO 실패 ({0},{1}): {2}",
                        job.TileX, job.TileY, ex.Message));

                    ArrayPool<byte>.Shared.Return(elevBuf);
                    ArrayPool<byte>.Shared.Return(normalBuf);
                    ArrayPool<byte>.Shared.Return(edgeBuf);

                    _failedQueue.Enqueue(new ValueTuple<int, int>(job.TileX, job.TileY));
                }
            }
        }

        // ── GL 업로드 ─────────────────────────────────────────────────

        private static void UploadElevTexture(MidTileEntry entry, byte[] buf)
        {
            if (entry.ElevTexId == 0)
            {
                entry.ElevTexId = Gl.GenTexture();
                Gl.BindTexture(TextureTarget.Texture2d, entry.ElevTexId);
                SetTexParams();
                Gl.TexImage2D(TextureTarget.Texture2d, 0, InternalFormat.R32f,
                    TILE_PX, TILE_PX, 0, PixelFormat.Red, PixelType.Float, buf);
            }
            else
            {
                Gl.BindTexture(TextureTarget.Texture2d, entry.ElevTexId);
                Gl.TexSubImage2D(TextureTarget.Texture2d, 0, 0, 0, TILE_PX, TILE_PX,
                    PixelFormat.Red, PixelType.Float, buf);
            }
        }

        private static void UploadNormalTexture(MidTileEntry entry, byte[] buf)
        {
            if (entry.NormalTexId == 0)
            {
                entry.NormalTexId = Gl.GenTexture();
                Gl.BindTexture(TextureTarget.Texture2d, entry.NormalTexId);
                SetTexParams();
                Gl.TexImage2D(TextureTarget.Texture2d, 0, InternalFormat.Rgba8,
                    TILE_PX, TILE_PX, 0, PixelFormat.Rgba, PixelType.UnsignedByte, buf);
            }
            else
            {
                Gl.BindTexture(TextureTarget.Texture2d, entry.NormalTexId);
                Gl.TexSubImage2D(TextureTarget.Texture2d, 0, 0, 0, TILE_PX, TILE_PX,
                    PixelFormat.Rgba, PixelType.UnsignedByte, buf);
            }
        }

        private static void SetTexParams()
        {
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter,
                (int)TextureMinFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter,
                (int)TextureMagFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS,
                (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT,
                (int)TextureWrapMode.ClampToEdge);
        }

        // ── 유틸 ─────────────────────────────────────────────────────

        private string GetElevPath(int tx, int ty)
            => Path.Combine(_basePath, string.Format("tile_{0}_{1}_elev_mid.raw", tx, ty));

        private string GetNormalPath(int tx, int ty)
            => Path.Combine(_basePath, string.Format("tile_{0}_{1}_normal_mid.raw", tx, ty));

        private static void ReturnBuf(byte[] buf)
        {
            if (buf != null)
                ArrayPool<byte>.Shared.Return(buf);
        }

        /// <summary>월드 좌표를 Tile 좌표로 변환한다.</summary>
        public void GetTileCoord(float worldX, float worldY, out int tileX, out int tileY)
        {
            tileX = (int)Math.Floor(worldX / _worldMidTileSize);
            tileY = (int)Math.Floor(worldY / _worldMidTileSize);
        }

        // ── 해제 ─────────────────────────────────────────────────────

        public void Dispose()
        {
            _disposing = true;
            if (_bgThread != null) _bgThread.Join(500);

            MidUploadJob uj;
            while (_uploadQueue.TryDequeue(out uj))
            {
                ArrayPool<byte>.Shared.Return(uj.ElevBuf);
                ArrayPool<byte>.Shared.Return(uj.NormalBuf);
                ReturnBuf(uj.ElevEdge);
            }

            foreach (var kvp in _cache)
            {
                MidTileEntry e = kvp.Value;
                // ★ 추가
                if (e.ElevHandle != 0) Gl.MakeTextureHandleNonResidentARB(e.ElevHandle);
                if (e.NormalHandle != 0) Gl.MakeTextureHandleNonResidentARB(e.NormalHandle);

                if (e.ElevTexId != 0) Gl.DeleteTextures(e.ElevTexId);
                if (e.NormalTexId != 0) Gl.DeleteTextures(e.NormalTexId);
                ReturnBuf(e.PendingEdge);
            }
            _cache.Clear();
        }

        // ── 내부 타입 ─────────────────────────────────────────────────
        private sealed class MidTileEntry
        {
            public uint ElevTexId;
            public uint NormalTexId;
            public ulong ElevHandle;      // ★ 추가
            public ulong NormalHandle;    // ★ 추가
            public bool IsUploaded;
            public int Generation;
            public byte[] PendingEdge;
        }

        private struct MidLoadJob
        {
            public int TileX, TileY, Generation;
            public string ElevPath, NormalPath;
        }

        private struct MidUploadJob
        {
            public int TileX, TileY, Generation;
            public byte[] ElevBuf, NormalBuf, ElevEdge;
        }


    }
}