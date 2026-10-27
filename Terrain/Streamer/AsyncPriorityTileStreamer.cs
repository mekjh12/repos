using Common;
using OpenGL;
using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Terrain.Streamer
{
    /// <summary>
    /// 4단계 우선순위 큐(Critical / High / Normal / Low) 기반 비동기 타일 스트리밍 중간 추상 클래스.
    ///
    /// AsyncTileStreamerBase 가 담당하는 것:
    ///   - 월드 좌표 → 타일 좌표 변환 / 센터 타일 변경 감지
    ///   - 캐시 / 은퇴(retire) 생명주기
    ///   - 페이드인(BlendFactor) 업데이트
    ///
    /// 이 클래스(AsyncPriorityTileStreamer)가 추가로 담당하는 것:
    ///   - 4단계 요청 큐 / 업로드 큐 선언 및 관리
    ///   - 백그라운드 스레드 루프 (우선순위 높은 큐 먼저 소진)
    ///   - FlushRequestQueues / RefreshVisibleTiles / DrainUploadQueue 구현
    ///   - 텍스처 풀 생명주기 (GpuTextureConfig 기반)
    ///   - GPU 헬퍼 (CreateTexture / UploadToTexture / MakeResident / ClearGlErrors)
    ///   - ReadRaw / ReturnBuf 공용 IO 헬퍼
    ///
    /// 파생 클래스 책임:
    ///   - OnProcessRequest(x,y,p)    : 백그라운드에서 파일 읽기 → EnqueueUpload 호출
    ///   - UploadPayload(TPayload)    : 메인 스레드에서 GetFromPool → UploadToTexture
    ///                                  → MakeResident → _cache 등록 → _gpuReadyCount++
    ///   - OnDisposePayload (optional): Dispose 시 남은 페이로드 버퍼 반환
    /// </summary>
    public abstract class AsyncPriorityTileStreamer<TTile, TPayload>
        : AsyncTileStreamerBase<TTile>
        where TTile : AsyncPriorityTileStreamer<TTile, TPayload>.TileBase
        where TPayload : class
    {
        // ────────────────────────────────────────────────────────────────────
        //  TileBase — 파생 CachedTile 의 공통 기반
        // ────────────────────────────────────────────────────────────────────

        /// <summary>
        /// 모든 파생 CachedTile 이 상속하는 기반 클래스.
        /// GPU 리소스(TexId / Handle)와 페이드인 상태를 보유한다.
        /// </summary>
        public abstract class TileBase : IFadableTile
        {
            public uint TexId;
            public ulong Handle;

            public float BlendFactor { get; set; } = 0f;
            public float FadeSpeed { get; }

            protected TileBase(float fadeSpeed) { FadeSpeed = fadeSpeed; }
        }

        // ────────────────────────────────────────────────────────────────────
        //  GpuTextureConfig — 텍스처 포맷 설정
        // ────────────────────────────────────────────────────────────────────

        /// <summary>
        /// 파생 클래스 생성자에서 전달하는 GPU 텍스처 포맷 설정.
        /// 베이스가 이 값으로 CreateTexture / UploadToTexture 를 수행한다.
        /// </summary>
        protected struct GpuTextureConfig
        {
            /// <summary>TexStorage2D 에 전달하는 내부 포맷 (예: InternalFormat.R8ui).</summary>
            public InternalFormat InternalFormat;
            /// <summary>TexSubImage2D 의 픽셀 포맷 (예: PixelFormat.RedInteger).</summary>
            public PixelFormat PixelFormat;
            /// <summary>TexSubImage2D 의 픽셀 타입 (예: PixelType.UnsignedByte).</summary>
            public PixelType PixelType;
            /// <summary>텍스처 필터 (Gl.NEAREST 또는 Gl.LINEAR).</summary>
            public int FilterMode;
            /// <summary>텍스처 픽셀 너비.</summary>
            public int Width;
            /// <summary>텍스처 픽셀 높이.</summary>
            public int Height;
            /// <summary>GL_UNPACK_ALIGNMENT (R8=1, 그 외=4).</summary>
            public int UnpackAlignment;
        }

        // ────────────────────────────────────────────────────────────────────
        //  업로드 상한 상수
        // ────────────────────────────────────────────────────────────────────

        // Critical: 전량 소진, High: 3, Normal: 2, Low: 1
        private static readonly int[] UploadLimits = { int.MaxValue, 3, 2, 1 };

        // ────────────────────────────────────────────────────────────────────
        //  4단계 요청 큐 (메인 → 백그라운드)
        // ────────────────────────────────────────────────────────────────────

        private readonly ConcurrentQueue<(int, int)>[] _requestQueues =
        {
            new ConcurrentQueue<(int, int)>(),   // 0 = Critical
            new ConcurrentQueue<(int, int)>(),   // 1 = High
            new ConcurrentQueue<(int, int)>(),   // 2 = Normal
            new ConcurrentQueue<(int, int)>(),   // 3 = Low
        };

        // ────────────────────────────────────────────────────────────────────
        //  4단계 업로드 큐 (백그라운드 → 메인)
        // ────────────────────────────────────────────────────────────────────

        private readonly ConcurrentQueue<TPayload>[] _uploadQueues =
        {
            new ConcurrentQueue<TPayload>(),     // 0 = Critical
            new ConcurrentQueue<TPayload>(),     // 1 = High
            new ConcurrentQueue<TPayload>(),     // 2 = Normal
            new ConcurrentQueue<TPayload>(),     // 3 = Low
        };

        // ────────────────────────────────────────────────────────────────────
        //  텍스처 풀
        // ────────────────────────────────────────────────────────────────────

        private GpuTextureConfig _gpuConfig;
        private int _poolCapacity;
        private Queue<uint> _texPool;

        // ────────────────────────────────────────────────────────────────────
        //  진단 카운터 (파생 클래스에서 직접 사용)
        // ────────────────────────────────────────────────────────────────────

        protected int _gpuReadyCount = 0;
        protected int _skippedNoData = 0;
        protected int _failedUpload = 0;

        // ────────────────────────────────────────────────────────────────────
        //  공개 속성
        // ────────────────────────────────────────────────────────────────────

        /// <summary>활성 범위 내 타일이 모두 GPU에 올라갔으면 true.</summary>
        public bool IsGpuReady
        {
            get
            {
                int side = 2 * MaxRadius + 1;
                return _gpuReadyCount >= side * side;
            }
        }

        /// <summary>페이드인 블렌드 팩터 (0→1).</summary>
        public float GetBlendFactor(int x, int y)
            => TryGetTile((x, y), out var t) ? t.BlendFactor : 0f;

        // ────────────────────────────────────────────────────────────────────
        //  생성자
        // ────────────────────────────────────────────────────────────────────

        protected AsyncPriorityTileStreamer(
            string basePath,
            int worldTileSize,
            GpuTextureConfig gpuConfig,
            HashSet<string> existingFiles = null)
            : base(basePath, worldTileSize, existingFiles)
        {
            _gpuConfig = gpuConfig;
        }

        // ────────────────────────────────────────────────────────────────────
        //  풀 초기화 — 파생 클래스 생성자에서 StartBackgroundThread 전에 호출
        // ────────────────────────────────────────────────────────────────────

        /// <summary>
        /// 텍스처 풀을 생성한다. 파생 클래스 생성자에서 반드시 1회 호출할 것.
        /// (생성자에서 가상 멤버 호출 방지를 위해 분리)
        /// </summary>
        protected void InitializePool()
        {
            int side = 2 * MaxRadius + 1;
            _poolCapacity = side * side + MaxRetiredCount;
            _texPool = new Queue<uint>(_poolCapacity);

            for (int i = 0; i < _poolCapacity; i++)
                _texPool.Enqueue(CreateTexture());
        }

        // ────────────────────────────────────────────────────────────────────
        //  백그라운드 스레드
        // ────────────────────────────────────────────────────────────────────

        /// <summary>
        /// 백그라운드 스레드를 시작한다.
        /// 파생 클래스 생성자 마지막에 호출할 것.
        /// </summary>
        protected void StartBackgroundThread(string threadName)
        {
            new Thread(() =>
            {
                while (!_disposed)
                {
                    try
                    {
                        bool found = false;
                        for (int p = 0; p < 4; p++)
                        {
                            if (_requestQueues[p].TryDequeue(out var key))
                            {
                                OnProcessRequest(key.Item1, key.Item2, p);
                                found = true;
                                break;
                            }
                        }
                        if (!found) Thread.Sleep(1);
                    }
                    catch (Exception ex)
                    {
                        OnWorkerException(ex);
                    }
                }
            })
            {
                IsBackground = true,
                Name = threadName,
            }.Start();
        }

        // ────────────────────────────────────────────────────────────────────
        //  AsyncTileStreamerBase 구현
        // ────────────────────────────────────────────────────────────────────

        protected override void FlushRequestQueues()
        {
            foreach (var q in _requestQueues)
                while (q.TryDequeue(out _)) { }
            _pendingLoads.Clear();
        }

        protected override void RefreshVisibleTiles()
        {
            for (int radius = 0; radius <= MaxRadius; radius++)
                for (int dy = -radius; dy <= radius; dy++)
                    for (int dx = -radius; dx <= radius; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius) continue;

                        var key = (_currentTileX + dx, _currentTileY + dy);
                        int priority = GetPriorityIndex(key);

                        if (_cache.TryGetValue(key, out var cached))
                        {
                            if (IsTileValid(cached)) continue;
                            OnBadCacheEntry(key);
                            ReleaseGpu(cached);
                            _cache.Remove(key);
                        }

                        if (_retiring.TryGetValue(key, out var revived))
                        {
                            _retiring.Remove(key);
                            if (IsTileValid(revived.Tile)) { _cache[key] = revived.Tile; continue; }
                            OnBadRetiredEntry(key);
                            ReleaseGpu(revived.Tile);
                        }

                        if (_pendingLoads.Contains(key)) continue;
                        EnqueueRequest(key, priority);
                    }
        }

        protected override void DrainUploadQueue()
        {
            for (int p = 0; p < 4; p++)
            {
                int limit = UploadLimits[p];
                for (int i = 0; i < limit; i++)
                {
                    if (!_uploadQueues[p].TryDequeue(out var payload)) break;
                    UploadPayload(payload);
                }
            }
        }

        protected override void ReleaseGpu(TTile tile)
        {
            if (tile.Handle != 0)
            {
                Gl.MakeTextureHandleNonResidentARB(tile.Handle);
                _gpuReadyCount--;
                tile.Handle = 0UL;
            }
            ReturnToPool(tile.TexId);
            tile.TexId = 0;
        }

        protected virtual bool IsTileValid(TTile tile) => tile.Handle != 0;

        // ────────────────────────────────────────────────────────────────────
        //  텍스처 풀 헬퍼
        // ────────────────────────────────────────────────────────────────────

        /// <summary>풀에서 텍스처를 꺼낸다. 풀이 비어 있으면 새로 생성한다.</summary>
        protected uint GetFromPool()
            => _texPool.Count > 0 ? _texPool.Dequeue() : CreateTexture();

        /// <summary>텍스처를 풀에 반환한다. 풀이 가득 찼으면 삭제한다.</summary>
        protected void ReturnToPool(uint texId)
        {
            if (texId == 0) return;
            if (_texPool.Count < _poolCapacity) _texPool.Enqueue(texId);
            else Gl.DeleteTextures(texId);
        }

        // ────────────────────────────────────────────────────────────────────
        //  GPU 헬퍼
        // ────────────────────────────────────────────────────────────────────

        /// <summary>
        /// GpuTextureConfig 를 기반으로 불변 스토리지 텍스처를 생성한다 (TexStorage2D).
        /// 데이터는 이후 UploadToTexture 로 올린다.
        /// </summary>
        protected uint CreateTexture()
        {
            uint texId = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, texId);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, _gpuConfig.FilterMode);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, _gpuConfig.FilterMode);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureBaseLevel, 0);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMaxLevel, 0);
            Gl.TexStorage2D(TextureTarget.Texture2d, 1,
                _gpuConfig.InternalFormat,
                _gpuConfig.Width, _gpuConfig.Height);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            return texId;
        }

        /// <summary>
        /// TexSubImage2D 로 텍스처에 픽셀 데이터를 올린다.
        /// Bindless 핸들이 이미 발급된 풀 텍스처 재사용 시에도 안전하다.
        /// </summary>
        protected void UploadToTexture(uint texId, byte[] buf)
        {
            Gl.BindBuffer(BufferTarget.PixelUnpackBuffer, 0);

            if (_gpuConfig.UnpackAlignment != 4)
                Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_ALIGNMENT, _gpuConfig.UnpackAlignment);

            Gl.BindTexture(TextureTarget.Texture2d, texId);
            var h = GCHandle.Alloc(buf, GCHandleType.Pinned);
            try
            {
                Gl.TexSubImage2D(TextureTarget.Texture2d, 0,
                    0, 0, _gpuConfig.Width, _gpuConfig.Height,
                    _gpuConfig.PixelFormat, _gpuConfig.PixelType,
                    h.AddrOfPinnedObject());
            }
            finally { h.Free(); }

            Gl.BindTexture(TextureTarget.Texture2d, 0);

            if (_gpuConfig.UnpackAlignment != 4)
                Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_ALIGNMENT, 4);
        }

        /// <summary>
        /// Bindless 핸들을 발급하고 상주시킨다. 실패 시 0 반환.
        /// 풀 재사용 시 GetTextureHandleARB 는 동일 핸들을 반환하므로 안전하게 재호출 가능.
        /// 순서: (TexStorage2D → UploadToTexture) → GetHandle → MakeResident
        /// </summary>
        protected ulong MakeResident(uint texId)
        {
            ClearGlErrors();

            ulong handle = Gl.GetTextureHandleARB(texId);
            ErrorCode err = Gl.GetError();

            if (handle == 0 || err != ErrorCode.NoError)
            {
                Log($"핸들 발급 실패: {err}  texId={texId}");
                return 0;
            }

            Gl.MakeTextureHandleResidentARB(handle);
            err = Gl.GetError();

            if (err != ErrorCode.NoError)
            {
                Log($"핸들 상주 실패: {err}  handle=0x{handle:X16}");
                return 0;
            }

            return handle;
        }

        /// <summary>이전 GL 에러를 모두 소비한다 (핸들 발급 전 호출).</summary>
        protected static void ClearGlErrors()
        {
            int guard = 0;
            while (Gl.GetError() != ErrorCode.NoError && ++guard < 64) { }
        }

        // ────────────────────────────────────────────────────────────────────
        //  공용 헬퍼
        // ────────────────────────────────────────────────────────────────────

        /// <summary>우선순위 인덱스(0~3)를 반환. 범위 밖이면 -1.</summary>
        protected int GetPriorityIndex((int, int) key)
        {
            int d = GetChebyshevDist(key);
            if (d <= 0) return 0;   // Critical
            if (d <= 1) return 1;   // High
            if (d <= 2) return 2;   // Normal
            if (d <= 3) return 3;   // Low
            return -1;
        }

        protected void EnqueueRequest((int, int) key, int priority)
        {
            if ((uint)priority >= 4u) return;
            _requestQueues[priority].Enqueue(key);
            _pendingLoads.Add(key);
        }

        protected void EnqueueUpload(TPayload payload, int priority)
            => _uploadQueues[Math.Min(Math.Max(priority, 0), 3)].Enqueue(payload);

        /// <summary>우선순위별 페이드인 속도.</summary>
        protected static float FadeSpeedOf(int priority)
        {
            switch (priority)
            {
                case 0: return 6.0f;
                case 1: return 3.0f;
                case 2: return 1.5f;
                default: return 0.8f;
            }
        }

        protected byte[] ReadRaw(string path, int expectedBytes)
        {
            byte[] buf = ArrayPool<byte>.Shared.Rent(expectedBytes);
            try
            {
                using (var fs = new FileStream(
                    path, FileMode.Open, FileAccess.Read,
                    FileShare.Read, bufferSize: 65536,
                    FileOptions.SequentialScan))
                {
                    if (fs.Length != expectedBytes)
                    {
                        Log($"파일 크기 불일치: {Path.GetFileName(path)}" +
                            $"  expected={expectedBytes}  actual={fs.Length}");
                        ArrayPool<byte>.Shared.Return(buf);
                        return null;
                    }

                    int read = 0;
                    while (read < expectedBytes)
                    {
                        int n = fs.Read(buf, read, expectedBytes - read);
                        if (n <= 0) break;
                        read += n;
                    }

                    if (read != expectedBytes)
                    {
                        Log($"부분 읽기: {Path.GetFileName(path)}  {read}/{expectedBytes}");
                        ArrayPool<byte>.Shared.Return(buf);
                        return null;
                    }

                    return buf;
                }
            }
            catch (IOException ex)
            {
                Log($"IO 예외: {Path.GetFileName(path)}  {ex.Message}");
                ArrayPool<byte>.Shared.Return(buf);
                return null;
            }
        }

        protected static void ReturnBuf(byte[] buf)
        {
            if (buf != null) ArrayPool<byte>.Shared.Return(buf);
        }

        // ────────────────────────────────────────────────────────────────────
        //  추상 메서드
        // ────────────────────────────────────────────────────────────────────

        protected abstract void OnProcessRequest(int x, int y, int priority);
        protected abstract void UploadPayload(TPayload payload);

        // ────────────────────────────────────────────────────────────────────
        //  가상 메서드
        // ────────────────────────────────────────────────────────────────────

        protected virtual void OnDisposePayload(TPayload payload) { }

        protected virtual void OnWorkerException(Exception ex)
            => Log($"백그라운드 예외: {ex.Message}");

        protected virtual void OnBadCacheEntry((int, int) key)
            => Log($"불량 엔트리 재로드: tile={key}");

        protected virtual void OnBadRetiredEntry((int, int) key)
            => Log($"불량 은퇴 엔트리 폐기 후 재로드: tile={key}");

        protected void Log(string msg)
            => Console.WriteLine($"[{GetType().Name}] {msg}");

        // ────────────────────────────────────────────────────────────────────
        //  Dispose
        // ────────────────────────────────────────────────────────────────────

        public override void Dispose()
        {
            base.Dispose();

            foreach (var q in _uploadQueues)
                while (q.TryDequeue(out var p))
                    OnDisposePayload(p);

            if (_texPool != null)
                while (_texPool.Count > 0)
                    Gl.DeleteTextures(_texPool.Dequeue());
        }
    }
}