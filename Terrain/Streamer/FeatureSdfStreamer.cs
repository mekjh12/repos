using Common;
using OpenGL;
using System.Collections.Generic;
using System.IO;

namespace Terrain.Streamer
{
    /// <summary>
    /// SDF 로우타일(513×513, RGBA16 RAW) 전용 스트리머.
    ///
    ///   lowtile_{gx}_{gy}.raw
    ///     R : 수계 (강줄기 river/stream + 강 면적 water polygon)
    ///     G : 고속도로 (motorway / trunk)
    ///     B : 대로 (primary / secondary / *_link)
    ///     A : 소로 (tertiary / residential / path / track 등)
    ///
    /// 포맷 : 헤더 없음, 513×513×4ch×2B = 2,105,352 bytes
    /// 인코딩: dist_m / 160.0 * 65535  (0=지형지물 위, 65535=160m 이상)
    /// GPU   : GL_RGBA16, GL_LINEAR 필터, Bindless 핸들
    ///
    /// GpuTextureConfig + TileBase 를 통해 GPU 헬퍼·풀·페이드인을 베이스에 위임한다.
    /// </summary>
    public class FeatureSdfStreamer
        : AsyncPriorityTileStreamer<FeatureSdfStreamer.CachedTile, FeatureSdfStreamer.LoadPayload>
    {
        // ────────────────────────────────────────────────────────────────────
        //  타일 포맷 상수
        // ────────────────────────────────────────────────────────────────────

        public const int TILE_PIXEL_SIZE = 513;
        public const int TILE_WORLD_SIZE = 1024;
        public const float SDF_RANGE = 160.0f;

        private const int CHANNELS = 4;
        private const int BYTES_PER_CH = 2;                           // UInt16
        private const int BYTES_PER_PX = CHANNELS * BYTES_PER_CH;    // 8

        public const int RAW_FILE_BYTES =
            TILE_PIXEL_SIZE * TILE_PIXEL_SIZE * BYTES_PER_PX;        // 2,105,352

        // ────────────────────────────────────────────────────────────────────
        //  반경 / 업로드 상수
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
        //  필드
        // ────────────────────────────────────────────────────────────────────

        private readonly string _tileName;
        private readonly string _suffix;

        // ────────────────────────────────────────────────────────────────────
        //  공개 API
        // ────────────────────────────────────────────────────────────────────

        /// <summary>SDF 타일 Bindless 핸들. 미로드 또는 도로·수계 없는 타일이면 0.</summary>
        public ulong GetSdfHandle(int gx, int gy) => TryGetTile((gx, gy), out var t) ? t.Handle : 0UL;
        // GetBlendFactor(gx, gy) : 베이스 클래스에 이미 정의됨

        // ────────────────────────────────────────────────────────────────────
        //  생성자
        // ────────────────────────────────────────────────────────────────────

        public FeatureSdfStreamer(
            string basePath,
            string tileName,
            string suffix,
            HashSet<string> existingFiles = null)
            : base(
                basePath,
                worldTileSize: TILE_WORLD_SIZE,
                gpuConfig: new GpuTextureConfig
                {
                    InternalFormat = (InternalFormat)Gl.RGBA16,
                    PixelFormat = PixelFormat.Rgba,
                    PixelType = PixelType.UnsignedShort,
                    FilterMode = Gl.LINEAR,
                    Width = TILE_PIXEL_SIZE,
                    Height = TILE_PIXEL_SIZE,
                    UnpackAlignment = 4,
                },
                existingFiles)
        {
            _tileName = tileName;
            _suffix = suffix;

            InitializePool();
            StartBackgroundThread("FeatureSdfStreamer.BG");
        }

        // ────────────────────────────────────────────────────────────────────
        //  AsyncPriorityTileStreamer 구현
        // ────────────────────────────────────────────────────────────────────

        /// <summary>백그라운드: 파일 읽기 → 업로드 큐 등록.</summary>
        protected override void OnProcessRequest(int gx, int gy, int priority)
        {
            string path = GetRawPath(gx, gy);
            byte[] rawBuf = FileExists(path) ? ReadRaw(path, RAW_FILE_BYTES) : null;
            EnqueueUpload(new LoadPayload { Gx = gx, Gy = gy, Priority = priority, RawBuf = rawBuf }, priority);
        }

        /// <summary>
        /// 메인 스레드: 풀에서 텍스처 꺼내기 → GL_RGBA16 업로드 → Bindless 핸들 → 캐시 등록.
        /// 데이터 없는 타일(강·도로 없는 곳)은 조용히 스킵.
        /// </summary>
        protected override void UploadPayload(LoadPayload payload)
        {
            var key = (payload.Gx, payload.Gy);

            try
            {
                if (!IsInRange(key) || _cache.ContainsKey(key)) return;

                if (payload.RawBuf == null) { _skippedNoData++; return; }

                uint texId = GetFromPool();
                UploadToTexture(texId, payload.RawBuf);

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
                ReturnBuf(payload.RawBuf);
                _pendingLoads.Remove(key);
            }
        }

        protected override void OnDisposePayload(LoadPayload payload) => ReturnBuf(payload.RawBuf);

        // ────────────────────────────────────────────────────────────────────
        //  파일 IO
        // ────────────────────────────────────────────────────────────────────

        private string GetRawPath(int gx, int gy)
            => Path.Combine(_basePath, $"{_tileName}_{gx}_{gy}{_suffix}.raw");

        // ────────────────────────────────────────────────────────────────────
        //  디버그
        // ────────────────────────────────────────────────────────────────────

        public void DumpDebugState(int gx, int gy)
        {
            Log($"=== FeatureSdfStreamer Debug ===");
            Log($"현재 타일     : ({_currentTileX}, {_currentTileY})");
            Log($"캐시          : {CacheCount}  은퇴: {RetiringCount}");
            Log($"GPU 준비      : {_gpuReadyCount}/{COUNT_ACTIVE}  대기 로드: {PendingLoadsCount}");
            Log($"건너뜀(NoData): {_skippedNoData}  업로드 실패: {_failedUpload}");

            var key = (gx, gy);
            if (_cache.TryGetValue(key, out var tile))
                Log($"타일({gx},{gy}): 캐시 IN  handle=0x{tile.Handle:X16}  blend={tile.BlendFactor:F2}");
            else if (_retiring.TryGetValue(key, out var retired))
                Log($"타일({gx},{gy}): 은퇴 중  handle=0x{retired.Tile.Handle:X16}");
            else if (IsPending(gx, gy))
                Log($"타일({gx},{gy}): 로드 대기 중");
            else
                Log($"타일({gx},{gy}): 미등록");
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
            public int Gx, Gy;
            public int Priority;   // 0=Critical 1=High 2=Normal 3=Low
            public byte[] RawBuf;     // null = 파일 없음 또는 읽기 실패
        }
    }
}