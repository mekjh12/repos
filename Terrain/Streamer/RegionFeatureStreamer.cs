using Common;
using OpenGL;
using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Terrain.Streamer
{
    /// <summary>
    /// 중거리 지형용 SDF 피처맵 스트리머.
    ///
    /// ┌ 파일 ──────────────────────────────────────────────────────┐
    /// │ region_sdf_{rx}_{ry}.raw                                   │
    /// │ 1024×1024 RGBA8, 4MB/리전                                  │
    /// │ 채널: R=waterway, G=motorway, B=primary, A=water SDF       │
    /// └────────────────────────────────────────────────────────────┘
    ///
    /// ┌ 캐시 전략 ─────────────────────────────────────────────────┐
    /// │ 활성(_cache)   : 플레이어 주변 2×2 리전 최대 4개          │
    /// │ 은퇴(_retired) : 범위 밖으로 나간 리전 TTL=10s 보관        │
    /// │                  범위 안으로 복귀하면 파일 재로드 없이 복귀 │
    /// └────────────────────────────────────────────────────────────┘
    ///
    /// ┌ 스레드 모델 ───────────────────────────────────────────────┐
    /// │ 백그라운드 : 파일 읽기 → _uploadQueue 적재                 │
    /// │ 메인스레드 : DrainUploadQueue() → GPU 업로드               │
    /// └────────────────────────────────────────────────────────────┘
    /// </summary>
    public class RegionFeatureStreamer : IDisposable
    {
        // ── 텍스처 상수 ───────────────────────────────────────────────
        private const int TEX_WIDTH = 512;
        private const int TEX_HEIGHT = 512;
        private const int TEX_CHANNELS = 4;                                 // RGBA8
        private const int FILE_SIZE = TEX_WIDTH * TEX_HEIGHT * TEX_CHANNELS; // 4 MB

        // ── 동작 상수 ─────────────────────────────────────────────────
        private const float TTL_SECONDS = 10f;
        private const int UPLOAD_PER_FRAME = 2;

        // ── 파일 ─────────────────────────────────────────────────────
        private readonly string _basePath;
        private readonly HashSet<string> _existingFiles;

        private int _currentRegionX = int.MinValue;
        private int _currentRegionY = int.MinValue;

        // ── 캐시 ─────────────────────────────────────────────────────
        private class RegionCachedFeature
        {
            public uint TexId;
            public ulong Handle;
        }

        private class RetiredRegionFeature
        {
            public uint TexId;
            public ulong Handle;
            public float ExpireTime;   // _currentTime 기준
        }

        public int CurrentRegionX => _currentRegionX;
        public int CurrentRegionY => _currentRegionY;

        public enum RegionLoadState { None, Pending, Retired, Cached }

        public RegionLoadState GetState(int rx, int ry)
        {
            var key = (rx, ry);
            if (_cache.ContainsKey(key)) return RegionLoadState.Cached;
            if (_pendingLoads.Contains(key)) return RegionLoadState.Pending;
            if (_retired.ContainsKey(key)) return RegionLoadState.Retired;
            return RegionLoadState.None;
        }

        public (int, int)[] GetCurrent2x2() => _current2x2;


        private readonly Dictionary<(int, int), RegionCachedFeature> _cache
            = new Dictionary<(int, int), RegionCachedFeature>();
        private readonly Dictionary<(int, int), RetiredRegionFeature> _retired
            = new Dictionary<(int, int), RetiredRegionFeature>();

        // ── 텍스처 풀 (재사용) ────────────────────────────────────────
        private readonly Queue<uint> _texPool = new Queue<uint>();

        // ── 비동기 큐 ─────────────────────────────────────────────────
        private class RegionLoadPayload
        {
            public int Rx;
            public int Ry;
            public byte[] Buf;   // FILE_SIZE 크기, ArrayPool 반납 필요
        }

        private readonly ConcurrentQueue<(int Rx, int Ry)> _requestQueue
            = new ConcurrentQueue<(int, int)>();
        private readonly ConcurrentQueue<RegionLoadPayload> _uploadQueue
            = new ConcurrentQueue<RegionLoadPayload>();

        // ── 중복 요청 방지 (메인스레드 전용) ─────────────────────────
        private readonly HashSet<(int, int)> _pendingLoads = new HashSet<(int, int)>();

        // ── 내부 상태 ─────────────────────────────────────────────────
        private (int, int)[] _current2x2 = new (int, int)[4];
        private float _currentTime;

        // ── 속성 ─────────────────────────────────────────────────────
        public int CacheCount => _cache.Count;
        public int RetiredCount => _retired.Count;
        public int PendingCount => _pendingLoads.Count;
        public int UploadCount => _uploadQueue.Count;

        // ────────────────────────────────────────────────────────────
        public RegionFeatureStreamer(string basePath, HashSet<string> existingFiles)
        {
            _basePath = basePath;
            _existingFiles = existingFiles;
            StartBackgroundThread();
        }

        // ── 경로 헬퍼 ────────────────────────────────────────────────
        private string GetPath(int rx, int ry)
            => Path.Combine(_basePath, $"region_sdf_{rx}_{ry}.raw");

        private bool FileExists(string path)
            => _existingFiles.Contains(Path.GetFullPath(path));


        // ────────────────────────────────────────────────────────────
        // Update — 메인스레드, 매 프레임
        // ────────────────────────────────────────────────────────────
        public void Update(float deltaTime, float worldX, float worldY)
        {
            _currentTime += deltaTime;

            var next2x2 = Compute2x2(worldX, worldY);

            _currentRegionX = (int)Math.Floor(worldX / (float)Constants.TERRAIN_REGION_SIZE);
            _currentRegionY = (int)Math.Floor(worldY / (float)Constants.TERRAIN_REGION_SIZE);

            // ── 1. Retired → Cache 복귀 (범위 안으로 돌아온 리전) ────
            foreach (var key in next2x2)
            {
                if (_cache.ContainsKey(key)) continue;

                if (_retired.TryGetValue(key, out var retired))
                {
                    _cache[key] = new RegionCachedFeature
                    {
                        TexId = retired.TexId,
                        Handle = retired.Handle,
                    };
                    _retired.Remove(key);
                    _pendingLoads.Remove(key);
                    Console.WriteLine(
                        $"[RegionFeature] Retired 복귀: region=({key.Item1},{key.Item2})");
                }
            }

            // ── 2. Cache → Retired (범위 밖으로 나간 리전) ───────────
            var toRetire = new List<(int, int)>();
            foreach (var key in _cache.Keys)
                if (!IsIn2x2(next2x2, key)) toRetire.Add(key);

            foreach (var key in toRetire)
            {
                var entry = _cache[key];
                _retired[key] = new RetiredRegionFeature
                {
                    TexId = entry.TexId,
                    Handle = entry.Handle,
                    ExpireTime = _currentTime + TTL_SECONDS,
                };
                _cache.Remove(key);
                Console.WriteLine(
                    $"[RegionFeature] Retired 이동: region=({key.Item1},{key.Item2})");
            }

            // ── 3. TTL 만료 Retired 해제 ─────────────────────────────
            var toRelease = new List<(int, int)>();
            foreach (var kv in _retired)
                if (_currentTime >= kv.Value.ExpireTime) toRelease.Add(kv.Key);

            foreach (var key in toRelease)
            {
                ReleaseRetiredEntry(_retired[key]);
                _retired.Remove(key);
            }

            // ── 4. 새 로드 요청 ───────────────────────────────────────
            foreach (var key in next2x2)
            {
                if (_cache.ContainsKey(key)) continue;
                if (_retired.ContainsKey(key)) continue;
                if (_pendingLoads.Contains(key)) continue;

                string path = GetPath(key.Item1, key.Item2);
                if (!FileExists(path)) continue;

                _pendingLoads.Add(key);
                _requestQueue.Enqueue((key.Item1, key.Item2));
                Console.WriteLine(
                    $"[RegionFeature] 로드 요청: region=({key.Item1},{key.Item2})");
            }

            _current2x2 = next2x2;

            // ── 5. GPU 업로드 ─────────────────────────────────────────
            DrainUploadQueue();
        }

        // ────────────────────────────────────────────────────────────
        // 2×2 계산 — 플레이어가 리전 내 어느 사분면에 있냐에 따라 결정
        // ────────────────────────────────────────────────────────────
        private static (int, int)[] Compute2x2(float worldX, float worldY)
        {
            float size = Constants.TERRAIN_REGION_SIZE;
            float half = size * 0.5f;

            int rx = (int)Math.Floor(worldX / size);
            int ry = (int)Math.Floor(worldY / size);

            // 리전 내 로컬 좌표
            float localX = worldX - rx * size;
            float localY = worldY - ry * size;

            // 절반보다 왼쪽/위쪽이면 이전 리전도 포함
            int rx0 = localX < half ? rx - 1 + 4 : rx + 4;
            int ry0 = localY < half ? ry - 1 + 4 : ry + 4;

            return new[]
            {
                (rx0,     ry0    ),
                (rx0 + 1, ry0    ),
                (rx0,     ry0 + 1),
                (rx0 + 1, ry0 + 1),
            };
        }

        private static bool IsIn2x2((int, int)[] arr, (int, int) key)
        {
            foreach (var k in arr)
                if (k == key) return true;
            return false;
        }

        // ────────────────────────────────────────────────────────────
        // 백그라운드 스레드 — 파일 읽기
        // ────────────────────────────────────────────────────────────
        private void StartBackgroundThread()
        {
            Task.Run(() =>
            {
                while (true)
                {
                    if (_requestQueue.TryDequeue(out var req))
                    {
                        ProcessRequest(req.Rx, req.Ry);
                        continue;
                    }
                    Thread.Sleep(1);
                }
            });
        }

        private void ProcessRequest(int rx, int ry)
        {
            string path = GetPath(rx, ry);
            if (!FileExists(path)) return;

            byte[] buf = ArrayPool<byte>.Shared.Rent(FILE_SIZE);
            try
            {
                using (var fs = new FileStream(
                    path, FileMode.Open, FileAccess.Read, FileShare.Read,
                    bufferSize: 65536, useAsync: false))
                {
                    int totalRead = 0;
                    while (totalRead < FILE_SIZE)
                    {
                        int read = fs.Read(buf, totalRead, FILE_SIZE - totalRead);
                        if (read == 0) break;
                        totalRead += read;
                    }

                    if (totalRead != FILE_SIZE)
                    {
                        Console.WriteLine(
                            $"[RegionFeature] 크기 불일치: {totalRead} bytes (예상 {FILE_SIZE})");
                        ArrayPool<byte>.Shared.Return(buf);
                        return;
                    }
                }

            }
            catch (Exception e)
            {
                Console.WriteLine($"[RegionFeature] 파일 읽기 실패: {path}\n{e.Message}");
                ArrayPool<byte>.Shared.Return(buf);
                return;
            }

            _uploadQueue.Enqueue(new RegionLoadPayload { Rx = rx, Ry = ry, Buf = buf });
            Console.WriteLine(
                $"[RegionFeature 백그라운드] 읽기 완료: region=({rx},{ry})");
        }

        // ────────────────────────────────────────────────────────────
        // GPU 업로드 — 메인스레드
        // ────────────────────────────────────────────────────────────
        private void DrainUploadQueue()
        {
            for (int i = 0; i < UPLOAD_PER_FRAME; i++)
            {
                if (!_uploadQueue.TryDequeue(out var payload)) break;
                UploadPayload(payload);
            }
        }

        private void UploadPayload(RegionLoadPayload payload)
        {
            var key = (payload.Rx, payload.Ry);

            // 범위 밖이거나 이미 캐시에 있으면 버퍼만 반납
            if (!IsIn2x2(_current2x2, key) || _cache.ContainsKey(key))
            {
                ArrayPool<byte>.Shared.Return(payload.Buf);
                _pendingLoads.Remove(key);
                return;
            }

            // ── GPU 업로드 ────────────────────────────────────────────
            uint texId = _texPool.Count > 0 ? _texPool.Dequeue() : CreateTexture();
            UploadToGpu(texId, payload.Buf);
            ArrayPool<byte>.Shared.Return(payload.Buf);

            // ── Bindless 핸들 ────────────────────────────────────────
            ulong handle = MakeResident(texId);
            if (handle == 0)
            {
                Console.WriteLine($"[RegionFeature] 핸들 생성 실패: region={key}");
                _texPool.Enqueue(texId);
                _pendingLoads.Remove(key);
                return;
            }

            _cache[key] = new RegionCachedFeature { TexId = texId, Handle = handle };
            _pendingLoads.Remove(key);

            Console.WriteLine(
                $"[RegionFeature] GPU 업로드 완료: region={key}  texId={texId}");
        }

        // ────────────────────────────────────────────────────────────
        // GPU 헬퍼
        // ────────────────────────────────────────────────────────────

        /// <summary>파라미터만 설정한 빈 텍스처 오브젝트를 생성한다. 데이터는 UploadToGpu에서.</summary>
        private static uint CreateTexture()
        {
            uint texId = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, texId);

            // SDF 는 반드시 LINEAR — Nearest 이면 경계 계단이 다시 생김
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMinFilter, (int)TextureMinFilter.LinearMipmapLinear);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);

            Gl.BindTexture(TextureTarget.Texture2d, 0);
            return texId;
        }

        private static void UploadToGpu(uint texId, byte[] data)
        {
            Gl.BindTexture(TextureTarget.Texture2d, texId);

            Gl.TexImage2D(
                TextureTarget.Texture2d, 0,
                InternalFormat.Rgba8,           // 비-sRGB RGBA8 (거리값 감마 왜곡 방지)
                TEX_WIDTH, TEX_HEIGHT, 0,
                PixelFormat.Rgba,
                PixelType.UnsignedByte,
                data);

            // 밉맵: 원거리에서 거리값 평균 → 선이 서서히 흐려짐 (자연스러운 LOD)
            Gl.GenerateMipmap(TextureTarget.Texture2d);

            Gl.BindTexture(TextureTarget.Texture2d, 0);
        }

        private static ulong MakeResident(uint texId)
        {
            ulong handle = Gl.GetTextureHandleARB(texId);
            if (handle == 0) return 0;
            Gl.MakeTextureHandleResidentARB(handle);
            return handle;
        }

        private void ReleaseRetiredEntry(RetiredRegionFeature r)
        {
            if (r.Handle != 0)
                Gl.MakeTextureHandleNonResidentARB(r.Handle);
            _texPool.Enqueue(r.TexId);   // 텍스처 오브젝트는 재사용
            Console.WriteLine($"[RegionFeature] TTL 만료 해제: texId={r.TexId}");
        }

        // ────────────────────────────────────────────────────────────
        // 공개 API
        // ────────────────────────────────────────────────────────────

        /// <summary>현재 2×2의 (rx0, ry0) 원점 반환</summary>
        public void GetCurrent2x2Origin(out int rx0, out int ry0)
        {
            rx0 = _current2x2[0].Item1;
            ry0 = _current2x2[0].Item2;
        }

        /// <summary>2×2 인덱스(0~3)로 핸들 반환. 순서: (rx0,ry0),(rx0+1,ry0),(rx0,ry0+1),(rx0+1,ry0+1)</summary>
        public ulong GetHandleByIndex(int index)
        {
            var key = _current2x2[index];
            return GetHandle(key.Item1, key.Item2);
        }

        /// <summary>리전의 Bindless 텍스처 핸들. 없으면 0.</summary>
        public ulong GetHandle(int rx, int ry)
            => _cache.TryGetValue((rx, ry), out var e) ? e.Handle : 0UL;

        /// <summary>리전의 텍스처 ID. 없으면 0.</summary>
        public uint GetTexture(int rx, int ry)
            => _cache.TryGetValue((rx, ry), out var e) ? e.TexId : 0u;

        /// <summary>월드 좌표 → 리전 좌표</summary>
        public static void GetRegionCoord(float worldX, float worldY, out int rx, out int ry)
        {
            float size = Constants.TERRAIN_REGION_SIZE;
            rx = (int)Math.Floor(worldX / size) + 4;
            ry = (int)Math.Floor(worldY / size) + 4;
        }

        // ────────────────────────────────────────────────────────────
        public void Dispose()
        {
            foreach (var e in _cache.Values)
            {
                if (e.Handle != 0) Gl.MakeTextureHandleNonResidentARB(e.Handle);
                Gl.DeleteTextures(e.TexId);
            }
            foreach (var e in _retired.Values)
            {
                if (e.Handle != 0) Gl.MakeTextureHandleNonResidentARB(e.Handle);
                Gl.DeleteTextures(e.TexId);
            }
            while (_texPool.Count > 0)
                Gl.DeleteTextures(_texPool.Dequeue());

            _cache.Clear();
            _retired.Clear();
        }
    }
}