using Camera3d;
using Common;
using OpenGL;
using System;
using System.IO;
using System.Text;
using Terrain.Loader2;
using Terrain.Streamer;
using UiText2;
using static Terrain.Streamer.RegionFeatureStreamer;

namespace Terrain
{
    partial class TerrainRenderer3
    {
        // ── 디버그 UI 상태 ────────────────────────────────────────────

        private Panel _debugPanel;
        private TileGridControl _zoneGrid;          // 15×15 존 로드 맵
        private TileGridControl _regionGrid;        //  9×9  리전 피처 맵
        private TileGridControl _tileMidGrid;       //  9×9  중거리 타일 그리드
        private TileGridControl _featureGrid;       // 7×7 피처 스트리머 그리드
        private TileGridControl _waterGrid;         // 7×7 물 타일 그리드

        private int _dbgLastPending = -1;
        private int _dbgLastUpload = -1;
        private int _dbgLastRetiring = -1;

        // ── GPU readback 캐시 ─────────────────────────────────────────

        private int _debugReadbackFrame = 0;
        private uint[] _cachedVisibleIndices;
        private int _cachedVisibleCount = 0;

        // ── 디버그 오버레이 on/off (B/V 토글) ──────────────────────────
        // RenderDebugOverlay 자체는 TerrainRenderer3.cs 에서 _debugOverlayEnabled 로 가드한다.
        // 여기 _debugReadbackEnabled 는 그중에서도 GPU→CPU 동기 리드백(MapBufferRange)만 따로 끈다 —
        // 프레임 총 GPU 작업량에 비례해 CPU 가 멈추는 원인이라 기본값은 꺼짐이다.
        private bool _debugOverlayEnabled = false;    // B: 디버그 패널(존·타일·피처·물 그리드 + 진행바) 전체 표시 여부
        private bool _debugReadbackEnabled = false;   // V: 중거리 가시 인덱스 GPU→CPU 동기 리드백 여부

        // ── 중거리 진단 (PageUp) ──────────────────────────────────────────
        private Action<string> _midReportCallback;    // 결론을 받을 곳. null 이 아니면 이번 프레임에 진단한다
        private bool _isMidReportDrawn;               // 이번 진단에서 중거리를 그렸는가
        private MidDrawStat _midFreeStat;             // 깊이와 스텐실 검사 없이 그린 결과
        private MidDrawStat _midDepthStat;            // 깊이 검사만 하고 그린 결과
        private MidDrawStat _midStencilStat;          // 스텐실 검사만 하고 그린 결과
        private MidDrawStat _midFinalStat;            // 실제로 그린 결과

        // ── 상수 ─────────────────────────────────────────────────────
        private const string MID_REPORT_FILE = "mid_terrain_report.txt";   // 진단 결과 파일 (실행 폴더)
        private const int FEATURE_GRID_DIVISION = 11;
        private const int FEATURE_GRID_HALF = FEATURE_GRID_DIVISION / 2;

        private const int DEBUG_READBACK_INTERVAL = 10;
        private const int TILE_RADIUS = Constants.TILE_RADIUS;

        private const int ZONE_GRID_DIVISION = 15; // 9x9와 retire zone까지 포함하려면 15x15 필요
        private const int ZONE_GRID_HALF = ZONE_GRID_DIVISION / 2;

        private const int MID_GRID_DIVISION = 7;
        private const int MID_GRID_HALF = MID_GRID_DIVISION / 2;

        private const int REGION_GRID_DIVISION = 9;
        private const int REGION_GRID_HALF = REGION_GRID_DIVISION / 2;

        private const float BAR_W = 0.2f;
        private const float BAR_H = 0.025f;
        private const float BAR_GAP = 0.032f;
        private const float BAR_X = 0.003f;
        private const float BAR_Y0 = 0.965f;

        // ── 공개 속성/토글 (B/V 키) ─────────────────────────────────

        public bool DebugOverlayEnabled
        {
            get => _debugOverlayEnabled;
            set => _debugOverlayEnabled = value;
        }

        public bool DebugReadbackEnabled
        {
            get => _debugReadbackEnabled;
            set => _debugReadbackEnabled = value;
        }

        /// <summary>디버그 패널(존·타일·피처·물 그리드 + 진행바) 표시 on/off.</summary>
        public string ToggleDebugOverlay()
        {
            _debugOverlayEnabled = !_debugOverlayEnabled;
            return $"디버그 오버레이 {(_debugOverlayEnabled ? "ON" : "OFF")}";
        }

        /// <summary>
        /// 중거리 가시 인덱스 GPU→CPU 동기 리드백(MapBufferRange) on/off.
        /// 켜져 있으면 10프레임마다 한 번 CPU 가 그 프레임 총 GPU 작업량에 비례해 멈춘다 (실측 원인).
        /// </summary>
        public string ToggleDebugReadback()
        {
            _debugReadbackEnabled = !_debugReadbackEnabled;
            return $"가시 인덱스 리드백 {(_debugReadbackEnabled ? "ON" : "OFF")}";
        }

        public void SetDebugMode(TerrainRenderShader.DebugMode mode)
        {
            _midRenderer.SetDebugMode(mode);
        }

        // ── 중거리 진단 ──────────────────────────────────────────────

        /// <summary>중거리를 한 번 그린 결과.</summary>
        private struct MidDrawStat
        {
            public ulong Primitives;    // 테셀레이션이 만든 삼각형 수
            public ulong Samples;       // 화면에 닿은 픽셀 수
            public ErrorCode Error;     // 그리는 동안 난 첫 GL 오류
        }

        /// <summary>
        /// 다음 프레임에 중거리 지형을 단계마다 재서 콘솔과 `mid_terrain_report.txt` 에 쓴다.
        /// ! GPU 를 기다리므로 그 프레임은 한 번 멈칫한다
        /// </summary>
        /// <param name="callback">한 줄 결론을 받을 함수</param>
        public void RequestMidReport(Action<string> callback)
        {
            _midReportCallback = callback;
            _isMidReportDrawn = false;
        }

        /// <summary>검사를 하나씩 바꿔 가며 중거리를 그려 어디에서 사라지는지 잰다. 마지막에 원래대로 그린다.</summary>
        private void RenderMidWithReport(CameraUBO cameraUBO)
        {
            bool isCullFace = Gl.IsEnabled(EnableCap.CullFace);

            // 재기만 하고 화면에는 남기지 않는다
            Gl.ColorMask(false, false, false, false);
            Gl.DepthMask(false);
            Gl.StencilMask(0x00);

            Gl.Disable(EnableCap.CullFace);
            Gl.Disable(EnableCap.DepthTest);
            Gl.Disable(EnableCap.StencilTest);
            _midFreeStat = MeasureMidDraw(cameraUBO);

            if (isCullFace) Gl.Enable(EnableCap.CullFace);
            Gl.Enable(EnableCap.DepthTest);
            _midDepthStat = MeasureMidDraw(cameraUBO);

            Gl.Disable(EnableCap.DepthTest);
            Gl.Enable(EnableCap.StencilTest);
            _midStencilStat = MeasureMidDraw(cameraUBO);

            Gl.Enable(EnableCap.DepthTest);
            Gl.ColorMask(true, true, true, true);
            Gl.DepthMask(true);
            Gl.StencilMask(STENCIL_LOW);
            _midFinalStat = MeasureMidDraw(cameraUBO);
            _isMidReportDrawn = true;
        }

        /// <summary>지금 상태 그대로 중거리를 한 번 그리고 삼각형 수, 픽셀 수, GL 오류를 잰다.</summary>
        private MidDrawStat MeasureMidDraw(CameraUBO cameraUBO)
        {
            for (int i = 0; i < 16 && Gl.GetError() != ErrorCode.NoError; i++) { }   // 앞에서 남은 오류를 비운다

            uint[] queries = new uint[2];
            Gl.GenQueries(queries);
            Gl.BeginQuery(QueryTarget.PrimitivesGenerated, queries[0]);
            Gl.BeginQuery(QueryTarget.SamplesPassed, queries[1]);
            _midRenderer.Render(cameraUBO);
            Gl.EndQuery(QueryTarget.SamplesPassed);
            Gl.EndQuery(QueryTarget.PrimitivesGenerated);

            MidDrawStat stat = new MidDrawStat { Error = Gl.GetError() };
            Gl.GetQueryObject(queries[0], QueryObjectParameterName.QueryResult, out stat.Primitives);
            Gl.GetQueryObject(queries[1], QueryObjectParameterName.QueryResult, out stat.Samples);
            Gl.DeleteQueries(queries);
            return stat;
        }

        /// <summary>진단 글을 만들어 콘솔과 파일에 쓰고 결론을 넘긴다.</summary>
        private void FinishMidReport()
        {
            Action<string> callback = _midReportCallback;
            _midReportCallback = null;

            StringBuilder report = new StringBuilder();
            report.AppendLine("[중거리 지형 진단]");
            report.AppendLine($"GPU: {Gl.GetString(StringName.Renderer)}, {Gl.GetString(StringName.Version)}");
            report.AppendLine($"켜짐: 근거리 {IsRenderNearTerrain}, 중거리 {IsRenderMidTerrain}, 원거리 {IsRenderFarTerrain}, 타일 올림 {_aabbUploaded}");

            int elevCount = CountMidTiles(out int normalCount, out int sdfCount, out string elevMap);
            AABB3f center = _streamingManager.GetTileAABB(CurrentTileX, CurrentTileY);
            report.AppendLine($"가운데 타일 ({CurrentTileX}, {CurrentTileY}), 높이 {center.Min.z:F1} ~ {center.Max.z:F1} m");
            report.AppendLine($"읽은 타일 (49개 중): 높이 {elevCount}, 법선 {normalCount}, 피처 {sdfCount}");
            report.Append(elevMap);

            bool isRenderLinked = IsProgramLinked(_midRenderer.RenderShader.ProgramID, "그리기 셰이더", report);
            bool isCullLinked = IsProgramLinked(_midRenderer.ComputeShader.ProgramID, "컬링 셰이더", report);
            uint visibleCount = _gpuCuller.AppendReport(report);

            if (_isMidReportDrawn)
            {
                AppendMidStat(report, "검사 없이", _midFreeStat);
                AppendMidStat(report, "깊이 검사만", _midDepthStat);
                AppendMidStat(report, "스텐실 검사만", _midStencilStat);
                AppendMidStat(report, "실제", _midFinalStat);
            }

            string verdict = JudgeMidReport(elevCount, isRenderLinked, isCullLinked, visibleCount);
            report.AppendLine("결론: " + verdict);

            Console.WriteLine(report);
            try { File.WriteAllText(MID_REPORT_FILE, report.ToString(), Encoding.UTF8); }
            catch (Exception ex) { Console.WriteLine($"[중거리 진단] 파일에 쓰지 못함: {ex.Message}"); }

            callback("중거리: " + verdict);
        }

        /// <summary>앞 단계부터 살펴 처음으로 끊긴 곳을 말한다.</summary>
        private string JudgeMidReport(int elevCount, bool isRenderLinked, bool isCullLinked, uint visibleCount)
        {
            if (!IsRenderMidTerrain) return "꺼져 있다 (F10)";
            if (elevCount == 0) return "높이 타일이 없다 (mid_elev_low.pack)";
            if (!isRenderLinked) return "그리기 셰이더가 만들어지지 않았다";
            if (!isCullLinked) return "컬링 셰이더가 만들어지지 않았다";
            if (!_isMidReportDrawn) return "타일을 아직 올리지 않았다";
            if (visibleCount == 0) return "컬링이 모든 타일을 버린다";
            if (_midFreeStat.Error != ErrorCode.NoError) return $"그릴 때 GL 오류 {_midFreeStat.Error}";
            if (_midFreeStat.Primitives == 0) return "테셀레이션이 삼각형을 만들지 않는다";
            if (_midFreeStat.Samples == 0) return "삼각형이 화면 밖에 있다";
            if (_midStencilStat.Samples == 0) return "스텐실에 모두 막힌다 (근거리가 덮음)";
            if (_midDepthStat.Samples == 0) return "깊이 검사에 모두 막힌다";
            if (_midFinalStat.Samples == 0) return "깊이와 스텐실에 나뉘어 막힌다";
            return $"그려지고 있다 (픽셀 {_midFinalStat.Samples:N0}개)";
        }

        /// <summary>7×7 창에서 읽어 온 타일을 세고, 높이 타일의 배치를 글로 만든다 (위가 북쪽).</summary>
        private int CountMidTiles(out int normalCount, out int sdfCount, out string elevMap)
        {
            int elevCount = 0;
            normalCount = 0;
            sdfCount = 0;

            StringBuilder map = new StringBuilder();
            for (int dy = MID_GRID_HALF; dy >= -MID_GRID_HALF; dy--)
            {
                map.Append("   ");
                for (int dx = -MID_GRID_HALF; dx <= MID_GRID_HALF; dx++)
                {
                    int tx = CurrentTileX + dx;
                    int ty = CurrentTileY + dy;
                    bool hasElev = _streamingManager.GetElevHandle(tx, ty) != 0;
                    if (hasElev) elevCount++;
                    if (_streamingManager.GetNormalHandle(tx, ty) != 0) normalCount++;
                    if (_streamingManager.GetSdfHandle(tx, ty) != 0) sdfCount++;
                    map.Append(hasElev ? " O" : " .");
                }
                map.AppendLine();
            }

            elevMap = map.ToString();
            return elevCount;
        }

        private static void AppendMidStat(StringBuilder report, string name, MidDrawStat stat)
            => report.AppendLine($"그리기 ({name}): 삼각형 {stat.Primitives:N0}, 픽셀 {stat.Samples:N0}, 오류 {stat.Error}");

        private static bool IsProgramLinked(uint program, string name, StringBuilder report)
        {
            int status = 0;
            if (program != 0) Gl.GetProgram(program, ProgramProperty.LinkStatus, out status);

            StringBuilder log = new StringBuilder(1024);
            if (program != 0 && status == 0) Gl.GetProgramInfoLog(program, 1024, out _, log);
            report.AppendLine($"{name}: 번호 {program}, 링크 {(status != 0 ? "성공" : "실패")} {log}");
            return status != 0;
        }

        // ─────────────────────────────────────────────────────────────
        //  호출부: 기존 세 줄을 이 한 줄로 교체
        //
        //  zDEBUG_DrawAll(halfWidth, camera.Width, camera.Height,
        //                 camera.PivotPosition.x, camera.PivotPosition.y);
        // ─────────────────────────────────────────────────────────────

        private void zDEBUG_DrawAll(
            int halfWidth, int screenW, int screenH,
            float pivotX, float pivotY)
        {
            if (_streamingManager == null) return;

            if (_debugPanel == null)
                zDEBUG_Init(halfWidth, screenW, screenH);

            zDEBUG_UpdateBars();
            zDEBUG_UpdateZoneGrid();
            zDEBUG_UpdateTileMidGrid();
            zDEBUG_UpdateFeatureGrid();
            zDEBUG_UpdateWaterGrid();

            _debugPanel.Render(Rect.Full);
        }

        // ── 초기화 (최초 1회) ────────────────────────────────────────

        private void zDEBUG_Init(int halfWidth, int screenW, int screenH)
        {
            _debugPanel = new Panel("debug_panel");

            zDEBUG_InitBars();
            zDEBUG_InitGrids(halfWidth, screenW, screenH);
        }

        private void zDEBUG_InitBars()
        {
            ProgressBar retiring = _debugPanel.AddProgressBar("Retiring",
                new Rect(BAR_X, BAR_Y0, BAR_W, BAR_H));
            retiring.Description = "범위 밖 잔류 존 (TTL 3초)";
            retiring.DescColor = new Vertex4f(1f, 0.8f, 0.4f, 1f);
            retiring.FillColor = new Vertex4f(1f, 0.4f, 0f, 1f);
            retiring.BackColor = new Vertex4f(0.1f, 0.1f, 0.1f, 0.9f);
            retiring.MaxValue = 128f;

            ProgressBar upload = _debugPanel.AddProgressBar("Upload",
                new Rect(BAR_X, BAR_Y0 - BAR_GAP, BAR_W, BAR_H));
            upload.Description = "GPU 업로드 대기 존";
            upload.DescColor = new Vertex4f(0.4f, 0.8f, 1f, 1f);
            upload.FillColor = new Vertex4f(0f, 0.6f, 1f, 1f);
            upload.BackColor = new Vertex4f(0.1f, 0.1f, 0.1f, 0.9f);
            upload.MaxValue = 36f;

            ProgressBar pending = _debugPanel.AddProgressBar("Pending",
                new Rect(BAR_X, BAR_Y0 - BAR_GAP * 2f, BAR_W, BAR_H));
            pending.Description = "파일 읽기 중 존";
            pending.DescColor = new Vertex4f(0.6f, 1f, 0.6f, 1f);
            pending.FillColor = new Vertex4f(0f, 1f, 0.2f, 1f);
            pending.BackColor = new Vertex4f(0.1f, 0.1f, 0.1f, 0.9f);
            pending.MaxValue = 36f;
        }

        private void zDEBUG_InitGrids(int halfWidth, int screenW, int screenH)
        {
            float gridWidth = 70f;
            float margin = 5f;
            float gridW = gridWidth / screenW;
            float gridH = gridWidth / screenH;
            float gridY = (margin + 35) / screenH;
            float baseX = 0.5f - gridW * 2;
            float stepX = gridW + margin / screenW;

            zDEBUG_InitZoneGrid(baseX, gridY, gridW, gridH);
            zDEBUG_InitTileMidGrid(baseX + stepX * 1, gridY, gridW, gridH);
            zDEBUG_InitFeatureGrid(baseX + stepX * 2, gridY, gridW, gridH);
            zDEBUG_InitWaterGrid(baseX + stepX * 3, gridY, gridW, gridH);
        }

        private void zDEBUG_InitWaterGrid(float x, float y, float w, float h)
        {
            _waterGrid = _debugPanel.AddTileGrid(
                "watergrid",
                new Rect(x, y, w, h),
                division: MID_GRID_DIVISION, fontSize: 60.0f,
                labelLines: 1, maxCharsPerLine: 24);
            _waterGrid.BackgroundColor = new Vertex4f(0f, 0f, 0f, 0.4f);
            _waterGrid.LabelLineHeight = 0.12f;
            _waterGrid.SetLabelColor(0, new Vertex4f(0.4f, 0.6f, 1f, 1f));
            _waterGrid.SetLabel(0, "물 타일");
        }

        private void zDEBUG_InitFeatureGrid(float x, float y, float w, float h)
        {
            _featureGrid = _debugPanel.AddTileGrid(
                "featuregrid",
                new Rect(x, y, w, h),
                division: FEATURE_GRID_DIVISION, fontSize: 90.0f,
                labelLines: 1, maxCharsPerLine: 24);
            _featureGrid.BackgroundColor = new Vertex4f(0f, 0f, 0f, 0.4f);
            _featureGrid.LabelLineHeight = 0.12f;
            _featureGrid.SetLabelColor(0, new Vertex4f(0.4f, 0.8f, 1f, 1f));
            _featureGrid.SetLabel(0, "중거리피처");
        }
        private int zDEBUG_GetFeatureCellColor(FeatureSdfStreamer streamer, int gx, int gy, int dx, int dy)
        {
            int dist = Math.Max(Math.Abs(dx), Math.Abs(dy));

            ulong handle = streamer.GetSdfHandle(gx, gy);
            if (handle == 0)
                return streamer.IsPending(gx, gy)
                    ? TileGridColor.Pending
                    : TileGridColor.Unloaded;

            float blend = streamer.GetBlendFactor(gx, gy);

            if (dist <= FeatureSdfStreamer.RADIUS_HIGH)
                return blend >= 1.0f ? TileGridColor.HighRes : TileGridColor.Cached;
            else
                return blend >= 1.0f ? TileGridColor.Cached : TileGridColor.Pending;
        }

        private void zDEBUG_InitZoneGrid(float x, float y, float w, float h)
        {
            _zoneGrid = _debugPanel.AddTileGrid(
                "zonegrid",
                new Rect(x, y, w, h),
                labelLines: 1, fontSize: 100.0f, division: ZONE_GRID_DIVISION);
            _zoneGrid.BackgroundColor = new Vertex4f(0f, 0f, 0f, 0.4f);
            _zoneGrid.SetLabel(0, "존고해상도");
        }

        private void zDEBUG_InitTileMidGrid(float x, float y, float w, float h)
        {
            _tileMidGrid = _debugPanel.AddTileGrid(
                "tilemidgrid",
                new Rect(x, y, w, h),
                division: MID_GRID_DIVISION, fontSize: 60.0f,
                labelLines: 1, maxCharsPerLine: 24);
            _tileMidGrid.BackgroundColor = new Vertex4f(0f, 0f, 0f, 0.4f);
            _tileMidGrid.LabelLineHeight = 0.12f;
            _tileMidGrid.SetLabelColor(0, new Vertex4f(1f, 0.8f, 0.5f, 1f));
            _tileMidGrid.SetLabel(0, "중거리 타일");
        }

        // ── 바 갱신 ──────────────────────────────────────────────────

        private void zDEBUG_UpdateBars()
        {
            var zs = _streamingManager.NearZoneStreamer;
            if (zs == null) return;

            _debugPanel.Get<ProgressBar>("Retiring").SetValue(zs.RetiringCount);
            _debugPanel.Get<ProgressBar>("Upload").SetValue(zs.UploadQueueCount);
            _debugPanel.Get<ProgressBar>("Pending").SetValue(zs.PendingLoadsCount);
        }

        private void zDEBUG_UpdateWaterGrid()
        {
            var streamer = _streamingManager.MidWaterTileStreamer;
            if (streamer == null || _waterGrid == null) return;

            int cx = _streamingManager.CurrentTileX;
            int cy = _streamingManager.CurrentTileY;

            _waterGrid.Clear();

            for (int dy = -MID_GRID_HALF; dy <= MID_GRID_HALF; dy++)
                for (int dx = -MID_GRID_HALF; dx <= MID_GRID_HALF; dx++)
                {
                    ulong handle = streamer.GetWaterHandle(cx + dx, cy + dy);
                    int c = handle != 0 ? TileGridColor.Cached : TileGridColor.Unloaded;
                    _waterGrid.SetCellOffset(dx, dy, c);
                }
        }

        private void zDEBUG_UpdateFeatureGrid()
        {
            var streamer = _streamingManager.FeatureSdfStreamer;
            if (streamer == null) return;

            int cx = streamer.CurrentTileX;
            int cy = streamer.CurrentTileY;

            _featureGrid.Clear();

            for (int dy = -FEATURE_GRID_HALF; dy <= FEATURE_GRID_HALF; dy++)
                for (int dx = -FEATURE_GRID_HALF; dx <= FEATURE_GRID_HALF; dx++)
                    _featureGrid.SetCellOffset(dx, dy, zDEBUG_GetFeatureCellColor(streamer, cx + dx, cy + dy, dx, dy));
        }




        // ── 존 그리드 갱신 ───────────────────────────────────────────

        private void zDEBUG_UpdateZoneGrid()
        {
            var streamer = _streamingManager.NearZoneStreamer;
            if (streamer == null) return;

            int cx = _streamingManager.CurrentZoneX;
            int cy = _streamingManager.CurrentZoneY;

            _zoneGrid.Clear();

            for (int dy = -ZONE_GRID_HALF; dy <= ZONE_GRID_HALF; dy++)
                for (int dx = -ZONE_GRID_HALF; dx <= ZONE_GRID_HALF; dx++)
                    _zoneGrid.SetCellOffset(dx, dy, zDEBUG_GetZoneCellColor(streamer, cx + dx, cy + dy, dx, dy));

            string label = $"존좌표: ({cx}, {cy})";
            if (_zoneGrid.GetLabel(0).Value != label)
                _zoneGrid.SetLabel(0, $"존좌표: ({cx}, {cy})");
        }

        private int zDEBUG_GetZoneCellColor(ZoneStreamer streamer, int zx, int zy, int dx, int dy)
        {
            ulong elevHandle = _streamingManager.GetZoneElevHandle(zx, zy);

            if (elevHandle == 0)
                return streamer.IsPending(zx, zy) ? TileGridColor.Pending : TileGridColor.Black;

            AABB3f aabb = _streamingManager.GetZoneAABB(zx, zy);
            bool inFrustum = aabb.IsVisibleInFrustum(_frustumPlanes);
            int maxDist = Math.Max(Math.Abs(dx), Math.Abs(dy));

            if (maxDist <= 1) return TileGridColor.HighRes;
            if (inFrustum) return TileGridColor.Yellow;
            return TileGridColor.HighResCulled;
        }

        // ── 중거리 타일 그리드 갱신 ──────────────────────────────────

        private void zDEBUG_UpdateTileMidGrid()
        {
            if (_gpuCuller == null) return;

            int originX = _streamingManager.CurrentTileX;
            int originY = _streamingManager.CurrentTileY;
            int n = _streamingManager.MidTileRadius * 2 + 1;

            _tileMidGrid.Division = Math.Min(n, TileGridControl.MaxDivision);
            _tileMidGrid.Clear();

            zDEBUG_FillTileMidGridLoaded(originX, originY);
            zDEBUG_FillTileMidGridVisible(n);

            string label = $"[Sync]타일:({originX},{originY})";
            if (_tileMidGrid.GetLabel(0).Value != label)
                _tileMidGrid.SetLabel(0, $"[Sync]타일:({originX},{originY})");

        }

        private void zDEBUG_FillTileMidGridLoaded(int originX, int originY)
        {
            for (int dy = -TILE_RADIUS; dy <= TILE_RADIUS; dy++)
                for (int dx = -TILE_RADIUS; dx <= TILE_RADIUS; dx++)
                {
                    ulong handle = _streamingManager.GetElevHandle(originX + dx, originY + dy);
                    int c = handle != 0 ? TileGridColor.HighResCulled : TileGridColor.Unloaded;
                    _tileMidGrid.SetCellOffset(dx, dy, c);
                }
        }

        private void zDEBUG_FillTileMidGridVisible(int n)
        {
            // V 토글: GPU→CPU 동기 리드백(MapBufferRange). 그 프레임 총 GPU 작업량에 비례해 CPU 가 멈추므로 기본 꺼짐.
            if (!_debugReadbackEnabled) return;

            if (++_debugReadbackFrame >= DEBUG_READBACK_INTERVAL)
            {
                _debugReadbackFrame = 0;
                _cachedVisibleCount = _gpuCuller._zDEBUG_ReadBackVisibleIndices(out _cachedVisibleIndices);
            }

            if (_cachedVisibleIndices == null) return;

            for (int vi = 0; vi < _cachedVisibleCount; vi++)
            {
                int gpuIdx = (int)_cachedVisibleIndices[vi];
                int dx = gpuIdx % n - TILE_RADIUS;
                int dy = gpuIdx / n - TILE_RADIUS;
                _tileMidGrid.SetCellOffset(dx, dy, TileGridColor.Cached);
            }
        }

        private int zDEBUG_GetRegionCellColor(RegionFeatureStreamer streamer, int rx, int ry, int dx, int dy)
        {
            if (dx == 0 && dy == 0) return TileGridColor.Center;

            switch (streamer.GetState(rx, ry))
            {
                case RegionLoadState.Cached: return TileGridColor.Cached;
                case RegionLoadState.Pending: return TileGridColor.Pending;
                case RegionLoadState.Retired: return TileGridColor.Retired;
                default: return TileGridColor.Unloaded;
            }
        }
    }
}