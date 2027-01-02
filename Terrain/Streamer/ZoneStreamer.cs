using Common;
using OpenGL;
using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Terrain.Edit;
using Terrain.Loader2;
using ZetaExt;

namespace Terrain.Streamer
{
    /// <summary>
    /// Zone 우선순위 등급.
    /// </summary>
    public enum ZonePriority
    {
        OutOfRange = -1,  // 범위 밖
        Critical = 0,  // 최우선존 — 반경 1 (3×3)
        High = 1,  // 우선존   — 반경 2 링 (5×5)
        Normal = 2,  // 일반존   — 반경 3 링 (7×7)
    }

    /// <summary>
    /// Zone(256m 단위, 257×257px) 전용 스트리머.
    /// 3단계 존 반경으로 로드/유지한다.
    ///
    ///   최우선존 (Critical) : 반경 1 →        3×3  =  9 개  (CPU 고도 데이터 포함)
    ///   우선존   (High)     : 반경 2 링 → 5×5-3×3  = 16 개  (GPU 텍스처만)
    ///   일반존   (Normal)   : 반경 3 링 → 7×7-5×5  = 24 개  (GPU 텍스처만)
    ///
    /// Critical 존은 메인스레드 동기 로드, High/Normal 존은 백그라운드 스레드 + 큐로 처리한다.
    /// 취소 없음. DrainUploadQueue()로 완성된 타일을 매 프레임 메인스레드에서 GPU에 올린다.
    /// </summary>
    public partial class ZoneStreamer : IDisposable
    {
        // ── 반경 상수 ─────────────────────────────────────────────────
        public const int RADIUS_CRITICAL = 1;                                           // 최우선존 반경
        public const int RADIUS_HIGH = 2;                                               // 우선존   반경
        public const int RADIUS_NORMAL = 3;                                             // 일반존   반경
        public bool IsRenderNormalZone = true;                                          // 일반존 렌더링 여부
        public bool IsRenderHighZone = true;                                            // 우선존 렌더링 여부
        public bool IsRenderCriticalZone = true;                                        // 최우선존 렌더링 여부

        private const int COUNT_CRITICAL = (2 * RADIUS_CRITICAL + 1) * (2 * RADIUS_CRITICAL + 1);   //  9
        private const int COUNT_HIGH = (2 * RADIUS_HIGH + 1) * (2 * RADIUS_HIGH + 1);               // 25
        private const int COUNT_NORMAL = (2 * RADIUS_NORMAL + 1) * (2 * RADIUS_NORMAL + 1);         // 81
        private const int ACTIVE_COUNT = COUNT_NORMAL;                                              // 81

        // ── 텍스처 풀 ─────────────────────────────────────────────────
        private const int TEX_POOL_SIZE = ACTIVE_COUNT + COUNT_HIGH;        // 106
        private const int MAX_RETIRED = TEX_POOL_SIZE - ACTIVE_COUNT;       // 25

        private readonly Queue<uint> _elevTexPool = new Queue<uint>(TEX_POOL_SIZE);
        private readonly Queue<uint> _normalTexPool = new Queue<uint>(TEX_POOL_SIZE);
        private readonly Queue<uint> _featureTexPool = new Queue<uint>(TEX_POOL_SIZE);
        private readonly Queue<uint> _curvatureTexPool = new Queue<uint>(TEX_POOL_SIZE);
        private readonly Queue<uint> _metaTexPool = new Queue<uint>(TEX_POOL_SIZE);

        // ── 포맷 ──────────────────────────────────────────────────────
        private static readonly ZoneFormat _elevFormat = ZoneFormat.HeightmapZoneFloat();
        private static readonly ZoneFormat _normalFormat = ZoneFormat.NormalMapZone();
        private static readonly ZoneFormat _featureFormat = ZoneFormat.FeatureMapZone();
        private static readonly ZoneFormat _curvatureFormat = ZoneFormat.CurvatureMapZone2();
        private static readonly ZoneFormat _metaFormat = ZoneFormat.FeatureMapZone();

        // ── 경로 / pack 리더 ──────────────────────────────────────────
        private readonly string _basePath;
        private readonly TilePackReader _elevPackReader;
        private readonly TilePackReader _normalPackReader;
        private readonly TilePackReader _featurePackReader;
        private readonly TilePackReader _curvaturePackReader;
        private readonly TilePackReader _metaPackReader;
        private readonly int _worldZoneSize;

        // ── Zone 캐시 ─────────────────────────────────────────────────
        private readonly Dictionary<(int, int), ZoneCachedTile> _cache = new Dictionary<(int, int), ZoneCachedTile>();
        private readonly Dictionary<(int, int), ZoneRetiredEntry> _retiring = new Dictionary<(int, int), ZoneRetiredEntry>();

        // ── GC 절약용 임시 리스트 ─────────────────────────────────────
        private readonly List<(int, int)> _tmpKeys = new List<(int, int)>(32);

        // ── 현재 Zone 좌표 ────────────────────────────────────────────
        private int _currentZoneX = int.MinValue;
        private int _currentZoneY = int.MinValue;
        private bool _isReady;

        // ── 타이밍 상수 ───────────────────────────────────────────────
        private const float RETIRE_TTL = 3.0f;                  // 은퇴 Zone 자동 GPU 해제까지 대기 시간(초)
        private const float WINDOW_FADE_TIME = 0.5f;            // Zone 이동 시 윈도우 블렌드 전환 시간(초)
        private const float RETIRE_MIN_AGE = 0.5f;              // 페이드 중 조기 해제 방지 최소 나이 (≥ WINDOW_FADE_TIME)

        private int _prevZoneX = int.MinValue;
        private int _prevZoneY = int.MinValue;
        private float _windowLerp = 1.0f;

        // ── GPU Ready 추적 ────────────────────────────────────────────
        private bool _isGpuReady = false;
        private int _gpuReadyTarget = 0;   // 파일이 존재하는 존 개수 (존 이동 시 1회 계산)
        private int _gpuReadyCount = 0;    // 그 중 실제 GPU에 올라간 개수

        public bool IsGpuReady => _isGpuReady;

        // ── 속성 ──────────────────────────────────────────────────────
        public int CurrentZoneX => _currentZoneX;
        public int CurrentZoneY => _currentZoneY;
        public int PrevZoneX => _prevZoneX;
        public int PrevZoneY => _prevZoneY;
        public float WindowLerp => _windowLerp;
        public bool IsReady => _isReady;
        public int CacheCount => _cache.Count;
        public int RetiringCount => _retiring.Count;
        public int PendingLoadsCount => _pendingLoads.Count;
        /// <summary>지형 편집(곡괭이, 터 닦기)을 저장하는 폴더</summary>
        public string EditFolder { get; }
        public bool IsPending(int zx, int zy) => _pendingLoads.Contains((zx, zy));

        // ── 생성자 ────────────────────────────────────────────────────
        public ZoneStreamer(
            string basePath,
            string editFolder,
            int worldZoneSize,
            TilePackReader elevPackReader = null,
            TilePackReader normalPackReader = null,
            TilePackReader featurePackReader = null,
            TilePackReader curvaturePackReader = null,
            TilePackReader metaPackReader = null)
        {
            _basePath = basePath;
            EditFolder = editFolder;
            _worldZoneSize = worldZoneSize;

            _elevPackReader = elevPackReader;
            _normalPackReader = normalPackReader;
            _featurePackReader = featurePackReader;
            _curvaturePackReader = curvaturePackReader;
            _metaPackReader = metaPackReader;

            for (int i = 0; i < TEX_POOL_SIZE; i++)
            {
                _elevTexPool.Enqueue(CreateTexture(_elevFormat));
                _normalTexPool.Enqueue(CreateTexture(_normalFormat));
                _featureTexPool.Enqueue(CreateTexture(_featureFormat));
                _curvatureTexPool.Enqueue(CreateTexture(_curvatureFormat));
            }

            // 오차 맵 컴퓨트 셰이더 초기화 및 풀 생성
            InitErrorMap();

            // 지형 편집 저장소 (백그라운드 스레드가 쓰기 전에 만든다)
            InitEditStore();

            // 법선 패치 컴퓨트 셰이더 (지형 편집 후 법선 갱신)
            InitNormalPatch();

            // 백그라운드 IO 타일 로드 스레드 시작
            StartBackgroundThread();

            // 디버깅용
            //_queueBarShader = new ZoneQueueBarShader(StrRes.PROJECT_PATH);
        }

        // ── 매 프레임 ─────────────────────────────────────────────────
        public void Update(float currentTime, float deltaTime, float worldX, float worldY)
        {
            // 백그라운드 스레드에서 로드 완료된 타일을 GPU에 올린다
            DrainUploadQueue();

            // 오차맵 굽기 큐 처리 (GPU 업로드 직후)
            DrainErrorMapQueue();

            // ── 페이드인 (_cache) — 기존 그대로 ──────────────────────
            foreach (var tile in _cache.Values)
            {
                if (tile.BlendFactor >= 1.0f) continue;
                tile.BlendFactor = Math.Min(tile.BlendFactor + tile.FadeSpeed * deltaTime, 1.0f);
            }

            // ── 윈도우 전환 진행 ─────────────────────────────────────
            if (_windowLerp < 1.0f)
                _windowLerp = Math.Min(_windowLerp + deltaTime / WINDOW_FADE_TIME, 1.0f);

            ReleaseExpiredRetired(currentTime);

            GetZoneCoord(worldX, worldY, out int zx, out int zy);

            // 존 좌표가 바뀌지 않았다면 아무것도 하지 않는다.
            if (zx == _currentZoneX && zy == _currentZoneY) return;

            // ── 윈도우 전환 시작 ─────────────────────────────────────
            bool isFirst = _currentZoneX == int.MinValue;
            bool isTeleport = !isFirst
                && Math.Max(Math.Abs(zx - _currentZoneX), Math.Abs(zy - _currentZoneY)) > RADIUS_NORMAL;

            if (isFirst || isTeleport)
            {
                // 겹치는 영역이 없으면 보간 의미 없음 → 즉시 전환
                _prevZoneX = zx;
                _prevZoneY = zy;
                _windowLerp = 1.0f;
            }
            else
            {
                _prevZoneX = _currentZoneX;
                _prevZoneY = _currentZoneY;
                _windowLerp = 0.0f;
            }

            _currentZoneX = zx;
            _currentZoneY = zy;
            _isReady = false;

            RetireOutOfRange(currentTime);
            TrimRetired(currentTime);
            RecalcGpuReadyTarget();
            RefreshVisibleZones();

            _isReady = true;

            /*
            Console.WriteLine(
                $"[ZoneStreamer] zone=({zx},{zy})" +
                $"  cache={_cache.Count}  retiring={_retiring.Count}" +
                $"  pool(e/n/f)={_elevTexPool.Count}/{_normalTexPool.Count}/{_featureTexPool.Count}");
            */
        }

        private void RecalcGpuReadyTarget()
        {
            _gpuReadyTarget = 0;
            _gpuReadyCount = 0;
            _isGpuReady = false;

            for (int dy = -RADIUS_NORMAL; dy <= RADIUS_NORMAL; dy++)
                for (int dx = -RADIUS_NORMAL; dx <= RADIUS_NORMAL; dx++)
                {
                    int gx = _currentZoneX + dx;
                    int gy = _currentZoneY + dy;
                    var key = (gx, gy);

                    if (_elevPackReader == null || !_elevPackReader.HasTile(gx, gy)) continue;

                    _gpuReadyTarget++;

                    // 이미 캐시에 있는 존(이전 존과 겹치는 영역) 반영
                    if (_cache.TryGetValue(key, out var t) && t.ElevHandle != 0)
                        _gpuReadyCount++;
                }

            if (_gpuReadyTarget == 0 || _gpuReadyCount >= _gpuReadyTarget)
                _isGpuReady = true;
        }

        /// <summary>
        /// 존의 BlendFactor를 반환한다. _cache + _retiring 모두 확인. 없으면 0f.
        /// </summary>
        public float GetBlendFactor(int zx, int zy) => TryGetZone((zx, zy), out var t) ? t.BlendFactor : 0f;

        // ── 내부: 우선순위 판정 ───────────────────────────────────────

        /// <summary>
        /// 해당 키의 Zone 우선순위를 반환한다.
        /// </summary>
        private ZonePriority GetZonePriority((int x, int y) key)
        {
            int maxDist = Math.Max(
                Math.Abs(key.x - _currentZoneX),
                Math.Abs(key.y - _currentZoneY));

            if (maxDist <= RADIUS_CRITICAL) return ZonePriority.Critical;
            if (maxDist <= RADIUS_HIGH) return ZonePriority.High;
            if (maxDist <= RADIUS_NORMAL) return ZonePriority.Normal;
            return ZonePriority.OutOfRange;
        }

        private bool IsInRange((int x, int y) key)
            => GetZonePriority(key) != ZonePriority.OutOfRange;

        // ── 내부: 범위 밖 → 은퇴 ─────────────────────────────────────
        private void RetireOutOfRange(float currentTime)
        {
            _tmpKeys.Clear();
            foreach (var key in _cache.Keys)
                if (!IsInRange(key)) _tmpKeys.Add(key);

            foreach (var key in _tmpKeys)
            {
                _retiring[key] = new ZoneRetiredEntry { Tile = _cache[key], RetiredAt = currentTime };
                _cache.Remove(key);
            }
        }

        // ── 내부: 은퇴 상한 초과 시 오래된 것 1개 해제 ───────────────
        private void TrimRetired(float currentTime)
        {
            if (_retiring.Count <= MAX_RETIRED) return;

            (int, int) oldest = default;
            float oldestTime = float.MaxValue;
            bool found = false;

            foreach (var kv in _retiring)
            {
                if (IsInRange(kv.Key)) continue;
                if (currentTime - kv.Value.RetiredAt < RETIRE_MIN_AGE) continue;
                if (kv.Value.RetiredAt < oldestTime)
                {
                    oldestTime = kv.Value.RetiredAt;
                    oldest = kv.Key;
                    found = true;
                }
            }

            if (!found) return;
            ReleaseGpu(_retiring[oldest].Tile);
            _retiring.Remove(oldest);
        }

        // ── 내부: TTL 만료 은퇴 Zone 해제 ────────────────────────────
        private void ReleaseExpiredRetired(float currentTime)
        {
            if (_retiring.Count == 0) return;

            _tmpKeys.Clear();
            foreach (var kv in _retiring)
            {
                if (IsInRange(kv.Key)) continue;
                if (currentTime - kv.Value.RetiredAt >= RETIRE_TTL)
                    _tmpKeys.Add(kv.Key);
            }

            foreach (var key in _tmpKeys)
            {
                ReleaseGpu(_retiring[key].Tile);
                _retiring.Remove(key);
            }
        }

        private void RefreshVisibleZones()
        {
            for (int dy = -RADIUS_NORMAL; dy <= RADIUS_NORMAL; dy++)
            {
                for (int dx = -RADIUS_NORMAL; dx <= RADIUS_NORMAL; dx++)
                {
                    var key = (_currentZoneX + dx, _currentZoneY + dy);
                    var priority = GetZonePriority(key);

                    // ── 기존 캐시 확인 ─────────────────────────────
                    if (_cache.TryGetValue(key, out var cached))
                    {
                        if (cached.ElevHandle != 0)
                        {
                            if (priority == ZonePriority.Critical && cached.ElevCpuData == null)
                                FillCpuData(key.Item1, key.Item2, cached);
                            continue;
                        }
                        Console.WriteLine($"[ZoneStreamer] 불량 엔트리 재로드: zone={key}");
                        ReleaseGpu(cached);
                        _cache.Remove(key);
                    }

                    // ── 은퇴 복귀 확인 ─────────────────────────────
                    if (_retiring.TryGetValue(key, out var revived))
                    {
                        _retiring.Remove(key);
                        if (revived.Tile.ElevHandle != 0)
                        {
                            _cache[key] = revived.Tile;
                            if (priority == ZonePriority.Critical && revived.Tile.ElevCpuData == null)
                                FillCpuData(key.Item1, key.Item2, revived.Tile);
                            continue;
                        }
                        Console.WriteLine($"[ZoneStreamer] 불량 은퇴 엔트리 폐기 후 재로드: zone={key}");
                        ReleaseGpu(revived.Tile);
                    }

                    // ── 이미 요청 중 ───────────────────────────────
                    if (_pendingLoads.Contains(key)) continue;

                    // ── 새로 로드 ──────────────────────────────────
                    switch (priority)
                    {
                        case ZonePriority.Critical:
                            // 최우선존 — 동기 즉시 로드
                            LoadZoneSync(key.Item1, key.Item2, priority);
                            break;

                        case ZonePriority.High:
                            // 우선존 — 백그라운드 요청
                            _requestQueueHigh.Enqueue((key.Item1, key.Item2));
                            _pendingLoads.Add(key);
                            break;

                        case ZonePriority.Normal:
                            // 일반존 — 백그라운드 요청
                            _requestQueueNormal.Enqueue((key.Item1, key.Item2));
                            _pendingLoads.Add(key);
                            break;
                    }
                }
            }
        }

        // ── 동기 로드 ─────────────────────────────────────────────────

        /// <summary>
        /// Zone 데이터를 동기로 로드한다.
        /// Critical : GPU + CPU 고도 데이터 모두 적재.
        /// High / Normal : GPU 텍스처만 적재.
        /// </summary>
        private void LoadZoneSync(int zx, int zy, ZonePriority priority)
        {
            if (_elevPackReader == null || !_elevPackReader.HasTile(zx, zy)) return;

            int elevSize = _elevFormat.GetExpectedFileSize();
            byte[] elevBuf = _elevPackReader.RentAndRead(zx, zy);
            if (elevBuf == null)
            {
                Console.WriteLine($"[ZoneStreamer] elev 읽기 실패: zone=({zx},{zy})");
                return;
            }

            // 강의 수면과 일군 땅에 맞춰 닦는다 (ZoneStreamer.Land.cs)
            float[] shaped = new float[elevSize / 4];
            System.Buffer.BlockCopy(elevBuf, 0, shaped, 0, elevSize);
            TexelRect landRect = ShapeGround(zx, zy, shaped, out int landVersion);
            if (!landRect.IsEmpty) System.Buffer.BlockCopy(shaped, 0, elevBuf, 0, elevSize);

            uint elevTexId = _elevTexPool.Count > 0 ? _elevTexPool.Dequeue() : CreateTexture(_elevFormat);
            UploadToGpu(elevTexId, elevBuf, _elevFormat);

            // Critical 만 CPU 고도 데이터를 메모리에 유지한다
            float[] elevCpuData = priority == ZonePriority.Critical ? shaped : null;
            AABB3f aabb = MakeAABB(zx, zy, elevBuf, elevSize);   // 버퍼를 돌려주기 전에 높이 범위를 구한다
            ArrayPool<byte>.Shared.Return(elevBuf);

            ulong elevHandle = MakeResident(elevTexId);
            if (elevHandle == 0)
            {
                Console.WriteLine($"[ZoneStreamer] elev 핸들 생성 실패: zone=({zx},{zy})");
                _elevTexPool.Enqueue(elevTexId);
                return;
            }

            uint normalTexId = LoadOptionalTex(zx, zy, _normalPackReader, _normalFormat, _normalTexPool);
            ulong normalHandle = normalTexId != 0 ? MakeResident(normalTexId) : 0UL;

            uint featureTexId = LoadOptionalTex(zx, zy, _featurePackReader, _featureFormat, _featureTexPool);
            ulong featureHandle = featureTexId != 0 ? MakeResident(featureTexId) : 0UL;

            uint curvatureTexId = LoadOptionalTex(zx, zy, _curvaturePackReader, _curvatureFormat, _curvatureTexPool);
            ulong curvatureHandle = curvatureTexId != 0 ? MakeResident(curvatureTexId) : 0UL;

            uint metaTexId = LoadOptionalTex(zx, zy, _metaPackReader, _featureFormat, _featureTexPool);
            ulong metaHandle = metaTexId != 0 ? MakeResident(metaTexId) : 0UL;

            _cache[(zx, zy)] = new ZoneCachedTile
            {
                ElevTexId = elevTexId,
                ElevHandle = elevHandle,
                NormalTexId = normalTexId,
                NormalHandle = normalHandle,
                FeatureTexId = featureTexId,
                FeatureHandle = featureHandle,
                CurvatureTexId = curvatureTexId,
                CurvatureHandle = curvatureHandle,
                ElevCpuData = elevCpuData,
                AABB = aabb,
                BlendFactor = 1.0f,
                FadeSpeed = 0f,
            };

            RegisterGround(zx, zy, _cache[(zx, zy)], landVersion, landRect);   // 닦은 땅의 법선 (ZoneStreamer.Land.cs)
            ApplyEditsOnLoad(zx, zy, _cache[(zx, zy)], null);   // 저장된 지형 편집 반영 (ZoneStreamer.Edit.cs)
            PatchSharedEdgesOnLoad(zx, zy, _cache[(zx, zy)]);   // 이웃 편집이 닿은 가장자리 법선 (ZoneStreamer.NormalPatch.cs)
            ApplyRoadOnLoad(zx, zy, _cache[(zx, zy)]);          // 놓은 길 (ZoneStreamer.Road.cs)

            OnTileGpuUploaded((zx, zy));

            EnqueueErrorMap((zx, zy));

        }

        /// <summary>
        /// 이미 GPU에 올라간 타일에 CPU 고도 데이터만 추가로 적재한다.
        /// High/Normal → Critical 격상 시 호출.
        /// </summary>
        private void FillCpuData(int zx, int zy, ZoneCachedTile tile)
        {
            if (_elevPackReader == null || !_elevPackReader.HasTile(zx, zy)) return;

            int size = _elevFormat.GetExpectedFileSize();
            byte[] buf = _elevPackReader.RentAndRead(zx, zy);
            if (buf == null) return;

            tile.ElevCpuData = new float[size / 4];
            System.Buffer.BlockCopy(buf, 0, tile.ElevCpuData, 0, size);
            ArrayPool<byte>.Shared.Return(buf);
            ShapeGround(zx, zy, tile.ElevCpuData, out _);   // GPU 의 땅과 같게 (ZoneStreamer.Land.cs)
        }

        private uint LoadOptionalTex(int zx, int zy, TilePackReader packReader, ZoneFormat fmt, Queue<uint> pool)
        {
            if (packReader == null || !packReader.HasTile(zx, zy)) return 0;
            byte[] buf = packReader.RentAndRead(zx, zy);
            if (buf == null) return 0;
            uint texId = pool.Count > 0 ? pool.Dequeue() : CreateTexture(fmt);
            UploadToGpu(texId, buf, fmt);
            ArrayPool<byte>.Shared.Return(buf);
            return texId;
        }

        // ── GPU 헬퍼 ──────────────────────────────────────────────────
        private uint CreateTexture(ZoneFormat fmt)
        {
            uint texId = Gl.GenTexture();
            int tileSize = (int)fmt.TileSize;
            bool isInt = fmt.InternalFormat == InternalFormat.R8ui;
            int filter = isInt ? Gl.NEAREST : Gl.LINEAR;

            Gl.BindTexture(TextureTarget.Texture2d, texId);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, filter);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, filter);
            Gl.TexStorage2D(TextureTarget.Texture2d, 1, fmt.InternalFormat, tileSize, tileSize);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            return texId;
        }

        private void UploadToGpu(uint texId, byte[] buf, ZoneFormat fmt)
        {
            int tileSize = (int)fmt.TileSize;

            Gl.BindBuffer(BufferTarget.PixelUnpackBuffer, 0);
            Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_ROW_LENGTH, 0);
            Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_SKIP_ROWS, 0);
            Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_SKIP_PIXELS, 0);
            Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_ALIGNMENT, 1);

            PixelType type = fmt.InternalFormat == InternalFormat.R32f
                ? PixelType.Float
                : PixelType.UnsignedByte;

            Gl.BindTexture(TextureTarget.Texture2d, texId);
            var h = GCHandle.Alloc(buf, GCHandleType.Pinned);
            try
            {
                Gl.TexSubImage2D(TextureTarget.Texture2d, 0,
                    0, 0, tileSize, tileSize,
                    fmt.PixelFormat, type,
                    h.AddrOfPinnedObject());
            }
            finally { h.Free(); }
            Gl.BindTexture(TextureTarget.Texture2d, 0);

            Gl.PixelStore((PixelStoreParameter)Gl.UNPACK_ALIGNMENT, 4);

            ErrorCode err = Gl.GetError();
            if (err != ErrorCode.NoError)
                Console.WriteLine($"[ZoneStreamer] 업로드 실패: {fmt.InternalFormat}/{fmt.PixelFormat} → {err}");
        }

        private static ulong MakeResident(uint texId)
        {
            ulong handle = Gl.GetTextureHandleARB(texId);
            Gl.MakeTextureHandleResidentARB(handle);
            return handle;
        }

        private void ReleaseGpu(ZoneCachedTile tile)
        {
            ReleaseErrorMap(tile);
            ReleaseEditMask(tile);
            ReleaseYardMask(tile);
            ReleaseLand(tile);
            ReleaseRoad(tile);

            if (tile.ElevHandle != 0) Gl.MakeTextureHandleNonResidentARB(tile.ElevHandle);
            if (tile.NormalHandle != 0) Gl.MakeTextureHandleNonResidentARB(tile.NormalHandle);
            if (tile.FeatureHandle != 0) Gl.MakeTextureHandleNonResidentARB(tile.FeatureHandle);
            if (tile.CurvatureHandle != 0) Gl.MakeTextureHandleNonResidentARB(tile.CurvatureHandle);

            ReturnOrDelete(_elevTexPool, tile.ElevTexId);
            ReturnOrDelete(_normalTexPool, tile.NormalTexId);
            ReturnOrDelete(_featureTexPool, tile.FeatureTexId);
            ReturnOrDelete(_curvatureTexPool, tile.CurvatureTexId);

            tile.ElevTexId = tile.NormalTexId = tile.FeatureTexId = tile.CurvatureTexId = 0;
            tile.ElevHandle = tile.NormalHandle = tile.FeatureHandle = tile.CurvatureHandle = 0UL;
            tile.ElevCpuData = null;
        }

        private static void ReturnOrDelete(Queue<uint> pool, uint texId)
        {
            if (texId == 0) return;
            if (pool.Count < TEX_POOL_SIZE) pool.Enqueue(texId);
            else Gl.DeleteTextures(texId);
        }

        // ── AABB ──────────────────────────────────────────────────────
        /// <summary>
        /// 존의 월드 범위. 높이 범위는 pack 에서 읽은 고도에서 직접 구한다.
        /// ! HiZ 패스가 이 범위로 화면 밖 패치를 버린다. 높이가 틀리면 보이는 지형이 HiZ 에서 빠진다
        /// </summary>
        /// <param name="elevBuf">고도 (R32f). 빌린 버퍼라 뒤에 남는 부분이 있을 수 있다</param>
        /// <param name="byteCount">고도의 바이트 수</param>
        private unsafe AABB3f MakeAABB(int zx, int zy, byte[] elevBuf, int byteCount)
        {
            float minH = float.MaxValue, maxH = float.MinValue;
            fixed (byte* bytes = elevBuf)
            {
                float* heights = (float*)bytes;
                int count = byteCount / sizeof(float);
                for (int i = 0; i < count; i++)
                {
                    float h = heights[i];
                    if (h < minH) minH = h;
                    if (h > maxH) maxH = h;
                }
            }

            float wx = zx * _worldZoneSize;
            float wy = zy * _worldZoneSize;
            return new AABB3f(
                new Vertex3f(wx, wy, minH),
                new Vertex3f(wx + _worldZoneSize, wy + _worldZoneSize, maxH));
        }

        /// <summary>지형을 편집해 높이가 범위를 벗어나면 존의 높이 범위를 넓힌다. 줄이지는 않는다.</summary>
        private static void ExpandHeightRange(ZoneCachedTile tile, float height)
        {
            if (height < tile.AABB.Min.z) tile.AABB.Min.z = height;
            if (height > tile.AABB.Max.z) tile.AABB.Max.z = height;
        }

        // ── 공개 API ──────────────────────────────────────────────────
        private bool TryGetZone((int, int) key, out ZoneCachedTile tile)
        {
            if (_cache.TryGetValue(key, out tile)) return true;
            if (_retiring.TryGetValue(key, out var r) && r.Tile != null)
            {
                tile = r.Tile;
                return true;
            }
            tile = null;
            return false;
        }

        public uint GetElevTexture(int zx, int zy) => TryGetZone((zx, zy), out var t) ? t.ElevTexId : 0;
        public ulong GetElevHandle(int zx, int zy) => TryGetZone((zx, zy), out var t) ? t.ElevHandle : 0UL;
        public uint GetNormalTexture(int zx, int zy) => TryGetZone((zx, zy), out var t) ? t.NormalTexId : 0;
        public ulong GetNormalHandle(int zx, int zy) => TryGetZone((zx, zy), out var t) ? t.NormalHandle : 0UL;
        public uint GetFeatureTexture(int zx, int zy) => TryGetZone((zx, zy), out var t) ? t.FeatureTexId : 0;
        public ulong GetFeatureHandle(int zx, int zy) => TryGetZone((zx, zy), out var t) ? t.FeatureHandle : 0UL;
        public uint GetCurvatureTexture(int zx, int zy) => TryGetZone((zx, zy), out var t) ? t.CurvatureTexId : 0;
        public ulong GetCurvatureHandle(int zx, int zy) => TryGetZone((zx, zy), out var t) ? t.CurvatureHandle : 0UL;
        public AABB3f GetZoneAABB(int zx, int zy) => TryGetZone((zx, zy), out var t) ? t.AABB
            : new AABB3f(new Vertex3f(0, 0, 0), new Vertex3f(1, 1, 1));

        /// <summary>
        /// 월드 좌표의 지형 높이를 바이리니어 샘플링으로 반환한다.
        /// - 존이 올라와 있고 CPU 고도가 있을 때만 유효하다 (활성 범위 7×7). 없으면 null
        /// - 코너 정렬: 텍셀 i 의 월드 위치 = 존 원점 + i × (존 크기 / 256)
        /// ! 셰이더 `SampleElev`(inc_heightmap.glsl), 지형 편집 `ApplyBrushToZone` 과 같은 규칙이어야 한다
        /// </summary>
        public float? SampleHeight(float worldX, float worldY)
        {
            GetZoneCoord(worldX, worldY, out int zx, out int zy);
            if (!TryGetZone((zx, zy), out var tile) || tile.ElevCpuData == null) return null;

            int size = (int)_elevFormat.TileSize;
            if (size < 2) return null;

            // 코너 정렬: 존 한 변 [0, 존 크기] 가 텍셀 [0, size - 1] 에 대응한다. (끝 텍셀은 이웃 존의 첫 텍셀과 같은 점)
            float texelX = ClampSampleTexel((worldX - zx * _worldZoneSize) / _worldZoneSize * (size - 1), 0f, size - 1);
            float texelY = ClampSampleTexel((worldY - zy * _worldZoneSize) / _worldZoneSize * (size - 1), 0f, size - 1);

            int ix = Math.Min((int)Math.Floor(texelX), size - 2);   // 오른쪽/아래 끝은 마지막 칸의 s=1
            int iy = Math.Min((int)Math.Floor(texelY), size - 2);
            float s = texelX - ix;
            float t = texelY - iy;

            float h00 = tile.ElevCpuData[iy * size + ix];
            float h10 = tile.ElevCpuData[iy * size + ix + 1];
            float h01 = tile.ElevCpuData[(iy + 1) * size + ix];
            float h11 = tile.ElevCpuData[(iy + 1) * size + ix + 1];

            return (h00 * (1 - s) + h10 * s) * (1 - t)
                 + (h01 * (1 - s) + h11 * s) * t;
        }

        /// <summary>
        /// 1 m 간격의 높이를 네모나게 베낀다. 높이가 없는 존의 자리는 `NaN` 이다. 한 점씩 묻는 것보다 빠르다.
        /// </summary>
        /// <param name="worldX">첫 값의 월드 X (m)</param>
        /// <param name="worldY">첫 값의 월드 Y (m)</param>
        /// <param name="side">한 변의 수</param>
        /// <param name="output">side × side 칸</param>
        public void CopyHeights(int worldX, int worldY, int side, float[] output)
        {
            int zoneSize = (int)_worldZoneSize, tileSize = (int)_elevFormat.TileSize;
            if (tileSize != zoneSize + 1) throw new InvalidOperationException("고도의 간격이 1 m 가 아닙니다.");

            for (int y = 0; y < side; y++)
            {
                int zy = (int)Math.Floor((worldY + y) / (double)zoneSize), row = worldY + y - zy * zoneSize;
                for (int x = 0; x < side;)
                {
                    int zx = (int)Math.Floor((worldX + x) / (double)zoneSize), column = worldX + x - zx * zoneSize;
                    int count = Math.Min(side - x, zoneSize - column);
                    if (TryGetZone((zx, zy), out ZoneCachedTile tile) && tile.ElevCpuData != null)
                        Array.Copy(tile.ElevCpuData, row * tileSize + column, output, y * side + x, count);
                    else
                        for (int i = 0; i < count; i++) output[y * side + x + i] = float.NaN;
                    x += count;
                }
            }
        }

        private static float ClampSampleTexel(float v, float lo, float hi)
            => v < lo ? lo : (v > hi ? hi : v);

        /// <summary>월드 좌표를 Zone 좌표로 변환한다.</summary>
        public void GetZoneCoord(float worldX, float worldY, out int zoneX, out int zoneY)
        {
            zoneX = (int)Math.Floor(worldX / _worldZoneSize);
            zoneY = (int)Math.Floor(worldY / _worldZoneSize);
        }

        // ── Dispose ───────────────────────────────────────────────────
        public void Dispose()
        {
            DisposeLand();       // 백그라운드에서 땅을 닦는 일이 끝나기를 기다린다 (ZoneStreamer.Land.cs)
            DisposeRoad();       // 길 그림 (ZoneStreamer.Road.cs)
            DisposeEditSaver();   // 저장하지 않은 지형 편집을 먼저 파일에 쓴다 (ZoneStreamer.Edit.cs)

            foreach (var tile in _cache.Values) ReleaseGpu(tile);
            foreach (var entry in _retiring.Values) ReleaseGpu(entry.Tile);
            _cache.Clear();
            _retiring.Clear();

            while (_elevTexPool.Count > 0) Gl.DeleteTextures(_elevTexPool.Dequeue());
            while (_normalTexPool.Count > 0) Gl.DeleteTextures(_normalTexPool.Dequeue());
            while (_featureTexPool.Count > 0) Gl.DeleteTextures(_featureTexPool.Dequeue());
            while (_curvatureTexPool.Count > 0) Gl.DeleteTextures(_curvatureTexPool.Dequeue());
            while (_metaTexPool.Count > 0) Gl.DeleteTextures(_metaTexPool.Dequeue());

            DisposeErrorMap();
            DisposeEditMask();
            DisposeYardMask();
            DisposeNormalPatch();
        }
    }
}