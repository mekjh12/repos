using Common;
using OpenGL;
using System.Collections.Generic;
using System.IO;
using Terrain.Streamer;

namespace Terrain
{
    /// <summary>
    /// 물 타일(65×65, RGB Float32) 전용 비동기 스트리머.
    ///
    ///   tile_{gx}_{gy}_water.raw
    ///     R : 수면 높이 (Float32, NaN = 강 없음)
    ///     G : 흐름 X   (Float32, 강줄기 방향 단위벡터)
    ///     B : 흐름 Y   (Float32, 강줄기 방향 단위벡터)
    ///
    /// 포맷 : 헤더 없음, 65×65×3ch×4B = 50,700 bytes
    /// GPU  : GL_RGB32F, GL_LINEAR 필터, Bindless 핸들
    ///
    /// GpuTextureConfig + TileBase 를 통해 GPU 헬퍼·풀·페이드인을 베이스에 위임한다.
    /// </summary>
    public class WaterTileStreamer
        : AsyncPriorityTileStreamer<WaterTileStreamer.CachedTile, WaterTileStreamer.LoadPayload>
    {
        // ────────────────────────────────────────────────────────────────────
        //  타일 포맷 상수
        // ────────────────────────────────────────────────────────────────────

        public const int TILE_PIXEL_SIZE = 65;
        public const int TILE_WORLD_SIZE = 1024;

        private const int CHANNELS = 3;             // R=height G=flowX B=flowY
        private const int BYTES_PER_CH = 4;             // Float32
        private const int BYTES_PER_PX = CHANNELS * BYTES_PER_CH;   // 12

        public const int RAW_FILE_BYTES =
            TILE_PIXEL_SIZE * TILE_PIXEL_SIZE * BYTES_PER_PX;       // 50,700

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
        //  필드
        // ────────────────────────────────────────────────────────────────────

        private readonly string _tileName;
        private readonly string _suffix;

        // ────────────────────────────────────────────────────────────────────
        //  공개 API
        // ────────────────────────────────────────────────────────────────────

        /// <summary>물 타일 Bindless 핸들. 미로드 또는 강 없는 타일이면 0.</summary>
        public ulong GetWaterHandle(int gx, int gy) => TryGetTile((gx, gy), out var t) ? t.Handle : 0UL;
        // GetBlendFactor(gx, gy) : 베이스 클래스에 이미 정의됨

        // ────────────────────────────────────────────────────────────────────
        //  생성자
        // ────────────────────────────────────────────────────────────────────

        public WaterTileStreamer(
            string basePath,
            string tileName = "water",
            string suffix = "",
            HashSet<string> existingFiles = null)
            : base(
                basePath,
                worldTileSize: TILE_WORLD_SIZE,
                gpuConfig: new GpuTextureConfig
                {
                    InternalFormat = (InternalFormat)Gl.RGB32F,
                    PixelFormat = PixelFormat.Rgb,
                    PixelType = PixelType.Float,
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
            StartBackgroundThread("WaterTileStreamer.BG");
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
        /// 메인 스레드: 풀에서 텍스처 꺼내기 → GL_RGB32F 업로드 → Bindless 핸들 → 캐시 등록.
        /// 파일 없음(강 없는 타일)이면 조용히 스킵.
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
            public byte[] RawBuf;     // null = 파일 없음(강 없는 타일) 또는 읽기 실패
        }
    }

    // ── 우선순위 열거형 ───────────────────────────────────────────────────────
    public enum WaterPriority
    {
        Critical = 0,
        High = 1,
        Normal = 2,
        Low = 3,
        OutOfRange = 4,
    }
}