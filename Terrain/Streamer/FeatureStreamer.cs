using Common;
using OpenGL;
using System.Collections.Generic;
using System.IO;

namespace Terrain.Streamer
{
    /// <summary>
    /// Feature 타일(512×512, R8ui) 전용 스트리머.
    /// GpuTextureConfig 와 TileBase 를 통해 GPU 헬퍼 / 풀 / 페이드인을 베이스에 위임한다.
    /// </summary>
    public class FeatureStreamer
        : AsyncPriorityTileStreamer<FeatureStreamer.CachedTile, FeatureStreamer.LoadPayload>
    {
        // ────────────────────────────────────────────────────────────────────
        //  타일 포맷 상수
        // ────────────────────────────────────────────────────────────────────

        public const int TILE_PIXEL_SIZE = 512;
        public const int TILE_WORLD_SIZE = 1024;
        public const int BYTES_PER_PIXEL = 1;
        public const int TILE_BYTES = TILE_PIXEL_SIZE * TILE_PIXEL_SIZE * BYTES_PER_PIXEL;

        // ────────────────────────────────────────────────────────────────────
        //  반경 상수
        // ────────────────────────────────────────────────────────────────────

        public const int RADIUS_CRITICAL = 0;
        public const int RADIUS_HIGH = 1;
        public const int RADIUS_NORMAL = 2;
        public const int RADIUS_LOW = 3;

        private const int COUNT_ACTIVE = 49;   // 7×7
        private const int MAX_RETIRED_CNT = 9;

        // ────────────────────────────────────────────────────────────────────
        //  기반 클래스 설정
        // ────────────────────────────────────────────────────────────────────

        protected override int MaxRadius => RADIUS_LOW;
        protected override float RetireTtl => 3.0f;
        protected override float RetireMinAge => 0.5f;
        protected override int MaxRetiredCount => MAX_RETIRED_CNT;

        // ────────────────────────────────────────────────────────────────────
        //  공개 API
        // ────────────────────────────────────────────────────────────────────

        public uint GetTexture(int tx, int ty) => TryGetTile((tx, ty), out var t) ? t.TexId : 0u;
        public ulong GetHandle(int tx, int ty) => TryGetTile((tx, ty), out var t) ? t.Handle : 0UL;

        // ────────────────────────────────────────────────────────────────────
        //  생성자
        // ────────────────────────────────────────────────────────────────────

        public FeatureStreamer(string basePath, HashSet<string> existingFiles = null)
            : base(
                basePath,
                worldTileSize: TILE_WORLD_SIZE,
                gpuConfig: new GpuTextureConfig
                {
                    InternalFormat = InternalFormat.R8ui,
                    PixelFormat = PixelFormat.RedInteger,
                    PixelType = PixelType.UnsignedByte,
                    FilterMode = Gl.NEAREST,
                    Width = TILE_PIXEL_SIZE,
                    Height = TILE_PIXEL_SIZE,
                    UnpackAlignment = 1,
                },
                existingFiles)
        {
            InitializePool();
            StartBackgroundThread("FeatureStreamer.BG");
        }

        // ────────────────────────────────────────────────────────────────────
        //  AsyncPriorityTileStreamer 구현
        // ────────────────────────────────────────────────────────────────────

        /// <summary>백그라운드: 파일 읽기 → 업로드 큐 등록.</summary>
        protected override void OnProcessRequest(int tx, int ty, int priority)
        {
            string path = GetFeaturePath(tx, ty);
            byte[] buf = FileExists(path) ? ReadRaw(path, TILE_BYTES) : null;
            EnqueueUpload(new LoadPayload { Tx = tx, Ty = ty, Priority = priority, Buf = buf }, priority);
        }

        /// <summary>
        /// 메인 스레드: 풀에서 텍스처 꺼내기 → 업로드 → Bindless 핸들 → 캐시 등록.
        /// 파일 없는 타일(feature 없는 곳)은 조용히 스킵한다.
        /// </summary>
        protected override void UploadPayload(LoadPayload payload)
        {
            var key = (payload.Tx, payload.Ty);

            try
            {
                if (!IsInRange(key) || _cache.ContainsKey(key)) return;

                if (payload.Buf == null) { _skippedNoData++; return; }

                uint texId = GetFromPool();
                UploadToTexture(texId, payload.Buf);

                ulong handle = MakeResident(texId);
                if (handle == 0) { ReturnToPool(texId); _failedUpload++; return; }

                _cache[key] = new CachedTile(FadeSpeedOf(payload.Priority))
                {
                    TexId = texId,
                    Handle = handle,
                };
                _gpuReadyCount++;
            }
            finally
            {
                ReturnBuf(payload.Buf);
                _pendingLoads.Remove(key);
            }
        }

        protected override void OnDisposePayload(LoadPayload payload) => ReturnBuf(payload.Buf);

        // ────────────────────────────────────────────────────────────────────
        //  파일 IO
        // ────────────────────────────────────────────────────────────────────

        private string GetFeaturePath(int tx, int ty)
            => Path.Combine(_basePath, $"lowtile_{tx}_{ty}_feature.raw");

        // ────────────────────────────────────────────────────────────────────
        //  디버그
        // ────────────────────────────────────────────────────────────────────

        public void DumpDebugState(int tx, int ty)
        {
            Log($"=== FeatureStreamer Debug ===");
            Log($"현재 타일  : ({_currentTileX}, {_currentTileY})");
            Log($"캐시       : {CacheCount}  은퇴: {RetiringCount}");
            Log($"GPU 준비   : {_gpuReadyCount}/{COUNT_ACTIVE}  대기 로드: {PendingLoadsCount}");
            Log($"스킵(없음) : {_skippedNoData}  업로드 실패: {_failedUpload}");

            var key = (tx, ty);
            if (_cache.TryGetValue(key, out var tile))
                Log($"타일({tx},{ty}): 캐시 IN  texId={tile.TexId}  handle={tile.Handle}  blend={tile.BlendFactor:F2}");
            else if (_retiring.TryGetValue(key, out var retired))
                Log($"타일({tx},{ty}): 은퇴 중  texId={retired.Tile.TexId}  handle={retired.Tile.Handle}");
            else if (IsPending(tx, ty))
                Log($"타일({tx},{ty}): 로드 대기 중");
            else
                Log($"타일({tx},{ty}): 미등록");
        }

        // ────────────────────────────────────────────────────────────────────
        //  내부 타입
        // ────────────────────────────────────────────────────────────────────

        /// <summary>TexId / Handle / BlendFactor / FadeSpeed 는 TileBase 에서 상속.</summary>
        public class CachedTile : TileBase
        {
            public CachedTile(float fadeSpeed) : base(fadeSpeed) { }
        }

        public class LoadPayload
        {
            public int Tx, Ty;
            public int Priority;   // 0=Critical 1=High 2=Normal 3=Low
            public byte[] Buf;        // null = 파일 없음 또는 읽기 실패
        }
    }
}