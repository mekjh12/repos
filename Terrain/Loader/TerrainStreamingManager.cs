using Common;
using OpenGL;
using System;
using System.Collections.Generic;
using System.IO;
using Terrain.Loader;
using ZetaExt;

namespace Terrain
{
    public class TerrainStreamingManager
    {
        // 8방향 오프셋을 static readonly로
        private static readonly int[] _adjDx = { 1, 1, 0, -1, -1, -1, 0, 1 };
        private static readonly int[] _adjDy = { 0, 1, 1, 1, 0, -1, -1, -1 };

        // 스트리머들이 사용할 폴더 경로
        private readonly string _terrainFolder;

        // --------------------------------------------------------
        // 지형 관련 변수들
        // --------------------------------------------------------
        private TerrainStreamer _terrainHighStreamer;           // 지형 고해상도 스트리머
        private TerrainStreamer _terrainLowStreamer;            // 지형 저해상도 스트리머
        private TerrainStreamer _terrainNormalMapStreamer;      // 지형 노말맵 스트리머
        private TerrainStreamer _terrainNormalLowMapStreamer;   // 지형 노말맵 저해상도 스트리머
        private TerrainStreamer _terrainFeatureStreamer;        // 지형 특성맵 스트리머 (강, 도로 등)
        private WaterMeshStreamer _waterMeshStreamer;           // 수면 메시 스트리머
        private TerrainStreamer _terrainCurvatureStreamer;      // 지형 곡률 스트리머 (추가)

        private Dictionary<(int, int), uint[]> _adjTilesTextures;   // 주변 인접 텍스처들
        //private Dictionary<(int, int), Vertex2f> _adjTileAABBs;   // 주변 타일들의 AABB 정보 (min, max)
        private int _lastTileX = 0;// int.MinValue;
        private int _lastTileY = 0;// int.MinValue;

        private CurvatureSSBO _curvatureSSBO;
        private bool _curvatureUploaded = false;

        // --------------------------------------------------------
        // 피라미드 빌더 관련 변수들
        // --------------------------------------------------------
        private HeightmapPyramidBuilder _pyramidBuilder;
        private bool _pyramidQueued = false;
        
        // --------------------------------------------------------
        // 먼 타일 로딩 안정성 체크 변수들
        // --------------------------------------------------------
        private readonly string _farTerrainTextureFileName = "";        // 먼 지형 텍스처 파일 이름
        private readonly string _farTerrainNormalTextureFileName = "";  // 먼 지형 노말맵 텍스처 파일 이름
        private readonly uint _farTerrainTexId = 0;                     // 먼 지형 텍스처 아이디
        private readonly uint _farTerrainNormalTexId = 0;               // 먼 지형 노말맵 텍스처 아이디

        private bool _pyramidVisualSaved = false;

        // --------------------------------------------------------
        // 타일 로딩 완료 여부 체크 변수들
        // --------------------------------------------------------
        private bool _isHighTilesReady = false;
        private bool _isLowTilesReady = false;
        private bool _isNormalTilesReady = false;
        private bool _isLowNormalTilesReady = false;
        private bool _isFeatureTilesReady = false;
        private bool _isCurvatureTilesReady = false;

        // --------------------------------------------------------
        // 속성
        // --------------------------------------------------------
        public string CurrentTileCoords => _terrainHighStreamer.CurrentTileCoords;
        public int HighTileRadius => _terrainHighStreamer.TileRadius;
        public int LowTileRadius => _terrainLowStreamer.TileRadius;
        public int CurrentTileX => _terrainLowStreamer.CurrentTileX;
        public int CurrentTileY => _terrainLowStreamer.CurrentTileY;
        public uint FarTerrainTextureId => _farTerrainTexId;
        public uint FarTerrainNormalTextureId => _farTerrainNormalTexId;
        public bool IsPyramidReady => _pyramidBuilder.IsGpuReady;
        public uint PyramidSsboId => _pyramidBuilder.IsGpuReady ? _pyramidBuilder.SsboId : 0;
        public bool IsAllTilesReady =>
            _isHighTilesReady &&
            _isLowTilesReady &&
            _isNormalTilesReady &&
            _isLowNormalTilesReady &&
            _isFeatureTilesReady &&
            _isCurvatureTilesReady;

        public bool IsLowTilesReady => _isLowTilesReady;
        public bool IsHighTilesReady => _isHighTilesReady;
        public bool IsNormalTilesReady => _isNormalTilesReady;
        public bool IsLowNormalTilesReady => _isLowNormalTilesReady;
        public bool IsFeatureTilesReady => _isFeatureTilesReady;
        public bool IsPyramidVisualSaved => _pyramidVisualSaved;
        public uint CurvatureSsboId => _curvatureSSBO.SsboId;
        public bool IsCurvatureSSBOReady => _curvatureUploaded;
        public bool IsCurvatureTilesReady => _isCurvatureTilesReady;
        public bool IsLowTileReady(int tileX, int tileY) => _terrainLowStreamer.IsTileReady(tileX, tileY);

        // --------------------------------------------------------
        // 생성자
        // --------------------------------------------------------

        public TerrainStreamingManager(string folder, string mapName)
        {
            // 폴더 경로는 스트리머들이 사용할 것이므로 멤버 변수로 저장한다.
            _terrainFolder = folder + mapName + @"\Tiles";

            _terrainHighStreamer = new TerrainStreamer(
                _terrainFolder, tileRadius: 1, InterpolateMethod.Linear, maxUploadsPerFrame: 1, 
                tileFileSuffix: "_r32f_elev", TileFormat.HeightmapHighFloat(), keepCpuData: true);

            _terrainLowStreamer = new TerrainStreamer(
                _terrainFolder, tileRadius: 3, InterpolateMethod.Linear, maxUploadsPerFrame: 1, 
                tileFileSuffix: "_rgb3u8_elev_low", TileFormat.HeightmapLowFloat(), keepCpuData: true);

            _terrainNormalMapStreamer = new TerrainStreamer(
                _terrainFolder, tileRadius: 3, InterpolateMethod.Linear, maxUploadsPerFrame: 1, 
                tileFileSuffix: "_rgb3u8_normal", TileFormat.NormalMapRGB8(), keepCpuData: false);

            _terrainNormalLowMapStreamer = new TerrainStreamer(
                _terrainFolder, tileRadius: 3, InterpolateMethod.Linear, maxUploadsPerFrame: 1, 
                tileFileSuffix: "_rgb3u8_normal_low", TileFormat.MapLowRGB8f(), keepCpuData: false);

            _terrainFeatureStreamer = new TerrainStreamer(
                _terrainFolder, tileRadius: 3, InterpolateMethod.Nearest, maxUploadsPerFrame: 1, 
                tileFileSuffix: "_u8_feature", TileFormat.FeatureMap(), keepCpuData: false);

            _terrainCurvatureStreamer = new TerrainStreamer(
                _terrainFolder, tileRadius: 3, InterpolateMethod.Nearest, maxUploadsPerFrame: 1,
                tileFileSuffix: "_u8_curvature_16x16", TileFormat.CurvatureMap(), keepCpuData: true);

            _waterMeshStreamer = new WaterMeshStreamer(_terrainFolder, tileRadius: 3);

            _adjTilesTextures = new Dictionary<(int, int), uint[]>();

            //_adjTileAABBs = new Dictionary<(int, int), Vertex2f>(7 * 7);

            // 원거리 타일의 텍스처 파일 이름을 초기화한다.
            // 이 값들은 먼 지형이 안정적으로 로드된 후에 한 번만 설정되어야 한다.
            _farTerrainTextureFileName = _terrainFolder + "\\overview_rgb3u8_elev.png";
            _farTerrainNormalTextureFileName = _terrainFolder + "\\overview_rgb3u8_normal.png";

            // 먼 지형 텍스처를 로드하여 스트리머에 설정한다.
            if (File.Exists(_farTerrainTextureFileName) && File.Exists(_farTerrainNormalTextureFileName))
            {
                _farTerrainTexId = FarTerrainLoader.LoadFarTerrainPNG(_farTerrainTextureFileName,
                    out float minHeight, out float maxHeight);
                _farTerrainNormalTexId = FarTerrainLoader.LoadFarTerrainNormalPNG(_farTerrainNormalTextureFileName);
            }
            else
            {
                Console.WriteLine("먼 지형 높이맵 텍스처 파일이 존재하지 않습니다: " + _farTerrainTextureFileName);
                Console.WriteLine("먼 지형 법선맵 텍스처 파일이 존재하지 않습니다: " + _farTerrainNormalTextureFileName);
            }

            // 피라미드 빌더 초기화
            _pyramidBuilder = new HeightmapPyramidBuilder();

            // 커브처 SSBO 초기화
            _curvatureSSBO = new CurvatureSSBO();
            _curvatureSSBO.Initialize();
        }

        public void Update(float duration, float x, float y)
        {
            int currentTileX = _terrainLowStreamer.CurrentTileX;
            int currentTileY = _terrainLowStreamer.CurrentTileY;

            // 현재 타일 좌표가 변경되었는지 확인하고, 변경되었다면 상태를 초기화한다.
            if (currentTileX != _lastTileX || currentTileY != _lastTileY)
            {
                _lastTileX = currentTileX;
                _lastTileY = currentTileY;

                _isFeatureTilesReady = false;
                _isHighTilesReady = false;
                _isLowTilesReady = false;
                _isNormalTilesReady = false;
                _isLowNormalTilesReady = false;
                _isCurvatureTilesReady = false;  // ← 추가
                _curvatureUploaded = false;  // ← 추가

                // 피라미드 빌더 상태 초기화
                _pyramidQueued = false;
                _pyramidVisualSaved = false;
                _pyramidBuilder.Reset();
            }

            _terrainHighStreamer.UpdateStreaming(duration, x, y);
            _terrainLowStreamer.UpdateStreaming(duration, x, y);
            _terrainNormalMapStreamer.UpdateStreaming(duration, x, y);
            _terrainNormalLowMapStreamer.UpdateStreaming(duration, x, y);
            _terrainFeatureStreamer.UpdateStreaming(duration, x, y);
            _terrainCurvatureStreamer.UpdateStreaming(duration, x, y);  // ← 추가
            _waterMeshStreamer.UpdateStreaming(x, y);

            // 이벤트 소비 (단락평가 방지: 모두 개별 변수로)
            bool high = _terrainHighStreamer.ConsumeLoadCompleteEvent();
            bool low = _terrainLowStreamer.ConsumeLoadCompleteEvent();
            bool normal = _terrainNormalMapStreamer.ConsumeLoadCompleteEvent();
            bool normalLow = _terrainNormalLowMapStreamer.ConsumeLoadCompleteEvent();
            bool feature = _terrainFeatureStreamer.ConsumeLoadCompleteEvent();
            bool curvature = _terrainCurvatureStreamer.ConsumeLoadCompleteEvent();  // ← 추가

            if (high) _isHighTilesReady = true;
            if (low) _isLowTilesReady = true;
            if (normal) _isNormalTilesReady = true;
            if (normalLow) _isLowNormalTilesReady = true;
            if (feature) _isFeatureTilesReady = true;
            if (curvature) _isCurvatureTilesReady = true;  // ← 추가

            bool anyEvent = high || low || normal || normalLow || feature || curvature;  // ← curvature 추가

            // 순간 이벤트가 아니라 "누적 플래그"로 판정한다.
            if (IsAllTilesReady)
            {
                if (!_pyramidQueued)
                {
                    Console.WriteLine($"*** 로딩완료 {currentTileX},{currentTileY}");
                    _pyramidBuilder.EnqueueAll(currentTileX, currentTileY);
                    _pyramidQueued = true;
                }

                // ← 추가
                if (!_curvatureUploaded || anyEvent)
                {
                    _curvatureSSBO.Upload(
                        currentTileX, currentTileY,
                        (tx, ty) => _terrainCurvatureStreamer.GetCpuDataBytes(tx, ty));
                    _curvatureUploaded = true;

                    //DebugCurvature();
                }

                // 텍스처 ID는 새 업로드가 있었던 프레임에만 갱신 (매 프레임 49×8 루프 방지)
                if (anyEvent || _adjTilesTextures.Count == 0)
                    UpdateAdjTilesTextureIds();
            }

            // 피라미드 빌더를 매 프레임 업데이트하여 GPU에 준비되도록 한다.
            _pyramidBuilder.Update(_terrainLowStreamer.GetLoader());

            // 피라미드 빌더가 GPU 준비 완료 상태가 되면 _pyramidVisualSaved를 true로 설정하여 이후에는 다시 설정하지 않도록 한다.
            if (_pyramidBuilder.IsGpuReady && !_pyramidVisualSaved)
                _pyramidVisualSaved = true;
        }

        /// <summary>
        /// 인접 타일들의 텍스처 ID를 업데이트한다. (고해상도 우선, 없으면 저해상도 폴백)
        /// </summary>
        private void UpdateAdjTilesTextureIds()
        {
            int _tileRadius = _terrainLowStreamer.TileRadius;
            int _currentTileX = _terrainLowStreamer.CurrentTileX;
            int _currentTileY = _terrainLowStreamer.CurrentTileY;
            int highRadius = _terrainHighStreamer.TileRadius; // 1

            _adjTilesTextures.Clear();

            for (int dy = -_tileRadius; dy <= _tileRadius; dy++)
            {
                for (int dx = -_tileRadius; dx <= _tileRadius; dx++)
                {
                    int tx = _currentTileX + dx;
                    int ty = _currentTileY + dy;

                    uint[] textures = new uint[8];

                    for (int i = 0; i < 8; i++)
                    {
                        int nx = tx + _adjDx[i];
                        int ny = ty + _adjDy[i];

                        // 인접 타일이 고해상도 범위 내인지 판별
                        int relX = nx - _currentTileX;
                        int relY = ny - _currentTileY;

                        if (Math.Abs(relX) <= highRadius && Math.Abs(relY) <= highRadius)
                        {
                            // 고해상도 우선, 없으면 저해상도 폴백
                            uint tex = _terrainHighStreamer.GetTileTexture(nx, ny);
                            textures[i] = tex != 0 ? tex : _terrainLowStreamer.GetTileTexture(nx, ny);
                        }
                        else
                        {
                            textures[i] = _terrainLowStreamer.GetTileTexture(nx, ny);
                        }
                    }

                    _adjTilesTextures.Add((tx, ty), textures);
                }
            }
        }

        public bool IsTileReady(int tileX, int tileY)
        {
            bool isHigh = Math.Abs(tileX - CurrentTileX) <= HighTileRadius && Math.Abs(tileY - CurrentTileY) <= HighTileRadius;
            return isHigh ? _terrainHighStreamer.IsTileReady(tileX, tileY) :
                _terrainLowStreamer.IsTileReady(tileX, tileY);
        }

        public AABB3f GetTileAABB(int tileX, int tileY)
        {
            return _terrainLowStreamer.GetTileAABB(tileX, tileY);
        }

        public void SetTileAABBColor(int tileX, int tileY, Vertex4f color)
        {
            _terrainLowStreamer.SetTileAABBColor(tileX, tileY, color);
        }

        public float? SampleHeightWorld(float worldX, float worldY, float verticalScale, float baseHeight)
        {
            _terrainHighStreamer.GetTileCoord(worldX, worldY, out int rx, out int ry);

            int tileSize = Constants.TERRAIN_TILE_SIZE;
            float u = ((worldX - rx * tileSize) / tileSize).Clamp(0f, 1f);
            float v = ((worldY - ry * tileSize) / tileSize).Clamp(0f, 1f);

            float? h = _terrainHighStreamer.SampleHeightByUV(rx, ry, u, v);

            if (h == null)
                h = _terrainLowStreamer.SampleHeightByUV(rx, ry, u, v);

            if (h == null)
                return null;

            // High는 이미 실제 미터값, Low는 여전히 0~1 정규화값
            if (_terrainHighStreamer.HasCachedTile(rx, ry))
                return h.Value + baseHeight;              // ← verticalScale 제거
            else
                return h.Value * verticalScale + baseHeight;  // ← Low는 기존 유지
        }

        public uint GetRiverRoadTexture(int px, int py)
        {
            return _terrainFeatureStreamer.GetTileTexture(px, py);
        }

        public uint GetTileTexture(int tileX, int tileY)
        {
            if (_terrainHighStreamer.IsTileReady(tileX, tileY))
            {
                // 중심 타일과 인접 타일은 고해상도 텍스처를 우선 가져온다.
                uint tex = _terrainHighStreamer.GetTileTexture(tileX, tileY);
                return tex != 0 ? tex : _terrainLowStreamer.GetTileTexture(tileX, tileY);
            }
            else
            {
                // 그 외 타일은 저해상도 텍스처만 가져온다.
                return _terrainLowStreamer.GetTileTexture(tileX, tileY);
            }
        }

        public uint GetTileFeatureTexture(int tileX, int tileY)
        {
            return _terrainFeatureStreamer.GetTileTexture(tileX, tileY);
        }

        public bool TryGetWaterMesh(int tileX, int tileY, out uint vao, out uint indexCount)
        {
            return _waterMeshStreamer.TryGetMesh(tileX, tileY, out vao, out indexCount);
        }

        public uint GetTileNormalTexture(int tileX, int tileY, out bool isHighRes)
        {
            // 고해상도 법선맵 우선
            if (_terrainNormalMapStreamer.IsTileReady(tileX, tileY))
            {
                uint tex = _terrainNormalMapStreamer.GetTileTexture(tileX, tileY);
                if (tex != 0)
                {
                    isHighRes = true;
                    return tex;
                }
            }

            // 저해상도 법선맵 폴백
            uint lowTex = _terrainNormalLowMapStreamer.GetTileTexture(tileX, tileY);
            if (lowTex != 0)
            {
                isHighRes = false;
                return lowTex;
            }

            // ── 둘 다 없으면 0 반환하지 말고 명시적으로 로그 ──
            //Console.WriteLine($"[NormalMap 없음] ({tileX},{tileY}) → 법선맵 미준비");
            isHighRes = false;
            return 0;
        }

        public uint GetTileNormalLowTexture(int tileX, int tileY)
        {
            return _terrainNormalLowMapStreamer.GetTileTexture(tileX, tileY);
        }

        public uint[] GetAdjTileTextures(int tileX, int tileY)
        {
            _adjTilesTextures.TryGetValue((tileX, tileY), out uint[] result);
            return result;
        }

        public void Print()
        {
            _terrainLowStreamer.PrintTiles();
            _terrainHighStreamer.PrintTiles();
            _terrainNormalMapStreamer.PrintTiles();
            _terrainFeatureStreamer.PrintTiles();
            _terrainNormalLowMapStreamer.PrintTiles();

            foreach (var key in _adjTilesTextures)
            {
                string txt = $"{key.Key}=";
                foreach (var item in key.Value)
                {
                    txt += "," + item;
                }
                Console.WriteLine(txt);
            }
        }

        public void Cleanup()
        {
            _waterMeshStreamer.Cleanup();
            _curvatureSSBO.Dispose();
            _pyramidBuilder.Dispose();
        }

        public void DebugCurvature()
        {
            int cx = CurrentTileX;
            int cy = CurrentTileY;

            Console.WriteLine("══════════════════════════════════════════════════════");
            Console.WriteLine($"[Curvature] 중심 타일: ({cx}, {cy})");
            Console.WriteLine($"[Curvature] SSBO Ready: {_curvatureUploaded}");
            Console.WriteLine($"[Curvature] Streamer Ready: {_isCurvatureTilesReady}");
            Console.WriteLine();

            // ── 1. 중심 타일 파일 직접 읽기 ───────────────────────────────
            string testPath = Path.Combine(_terrainFolder,
                $"tile_{cx}_{cy}_u8_curvature_16x16.raw");

            Console.WriteLine($"[파일 직접 확인] {testPath}");

            if (!File.Exists(testPath))
            {
                Console.WriteLine("  ❌ 파일 없음 — JS buildTileZip() 재실행 필요");
            }
            else
            {
                byte[] raw = File.ReadAllBytes(testPath);
                int ones = 0;
                for (int i = 0; i < raw.Length; i++) if (raw[i] == 1) ones++;

                Console.WriteLine($"  파일 크기  : {raw.Length}B  (예상: 256B) {(raw.Length == 256 ? "✓" : "❌ 크기 불일치")}");
                Console.WriteLine($"  굴곡 셀    : {ones}/256 ({ones * 100f / Math.Max(1, raw.Length):F1}%)");
                int previewLen = Math.Min(16, raw.Length);
                var preview = new string[previewLen];
                for (int i = 0; i < previewLen; i++) preview[i] = raw[i].ToString();
                Console.WriteLine($"  첫 16바이트: [{string.Join(", ", preview)}]");
                
                if (ones == 0)
                    Console.WriteLine("  ⚠ 전부 0 → CURV_THRESHOLD 너무 높거나 JS 생성 오류");
                else
                    Console.WriteLine("  ✓ 파일 내용 정상");
            }

            Console.WriteLine();

            // ── 2. 스트리머 CpuBytes vs 파일 일치 확인 ────────────────────
            byte[] centerCpu = _terrainCurvatureStreamer.GetCpuDataBytes(cx, cy);
            Console.WriteLine($"[CpuBytes 확인] tile({cx},{cy})");

            if (centerCpu == null)
            {
                Console.WriteLine("  ❌ CpuBytes null — keepCpuData:true 확인 또는 else 분기 미진입");
            }
            else
            {
                int cpuOnes = 0;
                for (int i = 0; i < centerCpu.Length; i++) if (centerCpu[i] == 1) cpuOnes++;
                Console.WriteLine($"  크기: {centerCpu.Length}B  굴곡: {cpuOnes}/256");

                // 파일과 CpuBytes 내용 일치 여부
                if (File.Exists(testPath))
                {
                    byte[] fileRaw = File.ReadAllBytes(testPath);
                    bool match = fileRaw.Length == centerCpu.Length;
                    if (match)
                        for (int i = 0; i < fileRaw.Length; i++)
                            if (fileRaw[i] != centerCpu[i]) { match = false; break; }

                    Console.WriteLine($"  파일 vs CpuBytes 일치: {(match ? "✓" : "❌ 불일치")}");
                }
            }

            Console.WriteLine();

            // ── 3. 49 타일 전체 상태 ──────────────────────────────────────
            Console.WriteLine("[49타일 전체 상태]");
            int gpuOk = 0, gpuFail = 0, cpuOk = 0, cpuFail = 0, allZero = 0;

            for (int dy = -3; dy <= 3; dy++)
                for (int dx = -3; dx <= 3; dx++)
                {
                    int tx = cx + dx;
                    int ty = cy + dy;

                    bool isGpu = _terrainCurvatureStreamer.IsTileReady(tx, ty);
                    byte[] cpuData = _terrainCurvatureStreamer.GetCpuDataBytes(tx, ty);

                    if (isGpu) gpuOk++; else gpuFail++;
                    if (cpuData != null) cpuOk++; else cpuFail++;

                    int ones = 0;
                    if (cpuData != null)
                        for (int i = 0; i < cpuData.Length; i++) if (cpuData[i] == 1) ones++;

                    if (ones == 0) allZero++;

                    // 문제 있는 타일만 출력
                    bool hasProblem = !isGpu || cpuData == null || ones == 0;
                    string icon = hasProblem ? "⚠" : "✓";
                    string cpuInfo = cpuData == null ? "CpuBytes=null" : $"굴곡={ones}/256";
                    string gpuInfo = isGpu ? "GPU=✓" : "GPU=❌";

                    if (hasProblem)
                        Console.WriteLine($"  {icon} tile({tx,2},{ty,2})  {gpuInfo}  {cpuInfo}");
                }

            Console.WriteLine();
            Console.WriteLine($"  GPU 로드    : {gpuOk}/49  {(gpuFail > 0 ? $"❌ 누락 {gpuFail}개" : "✓")}");
            Console.WriteLine($"  CpuBytes    : {cpuOk}/49  {(cpuFail > 0 ? $"❌ null {cpuFail}개" : "✓")}");
            Console.WriteLine($"  전부 0 타일 : {allZero}/49  {(allZero == 49 ? "❌ 파일 내용 문제" : allZero > 0 ? "⚠ 일부 0" : "✓")}");

            Console.WriteLine();

            // ── 4. 중심 타일 16×16 시각화 ─────────────────────────────────
            if (centerCpu != null && centerCpu.Length == 256)
            {
                Console.WriteLine($"[중심 타일 16×16 시각화] tile({cx},{cy})");
                Console.WriteLine("     0123456789ABCDEF");
                for (int row = 0; row < 16; row++)
                {
                    string line = $"  {row:X}: ";
                    for (int col = 0; col < 16; col++)
                        line += centerCpu[row * 16 + col] == 1 ? "■" : "□";
                    Console.WriteLine(line);
                }
            }
            else
            {
                Console.WriteLine("[중심 타일 시각화] ❌ CpuBytes 없음 또는 크기 오류");
            }

            Console.WriteLine();

            // ── 5. 진단 요약 ──────────────────────────────────────────────
            Console.WriteLine("[진단 요약]");
            if (!File.Exists(testPath))
                Console.WriteLine("  → JS buildTileZip() 재실행 후 파일 생성 여부 확인");
            else if (allZero == 49)
                Console.WriteLine("  → JS의 CURV_THRESHOLD를 낮추세요 (현재값 → 0.3 시도)");
            else if (cpuFail > 0)
                Console.WriteLine("  → AsyncHeightmapLoader else 분기에서 CpuBufferBytes 할당 확인");
            else if (gpuFail > 0)
                Console.WriteLine("  → 파일 suffix '_u8_curvature_16x16' 또는 경로 확인");
            else if (!_curvatureUploaded)
                Console.WriteLine("  → CurvatureSSBO.Upload() 호출 타이밍 확인");
            else
                Console.WriteLine("  ✓ 정상");

            Console.WriteLine("══════════════════════════════════════════════════════");
        }
    }
}
