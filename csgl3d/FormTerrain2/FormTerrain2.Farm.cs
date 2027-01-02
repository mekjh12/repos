using Common;
using Common.Abstractions;
using KoreaVillage;
using OpenGL;
using System;
using System.IO;
using Structures;
using Terrain.Edit;

namespace csgl3d
{
    // 논밭. 배미의 모양은 Terrain/Farm 이 저장하고, 땅은 ZoneStreamer 가 닦는다. 여기는 메뉴와 잇는 곳이다
    // 마을의 논밭: 메뉴(Tab)의 단추. 월드의 마을을 모두 찾아 논밭이 없는 곳에 만든다. 만드는 중에 누르면 멈춘다. 마을을 새로 놓은 뒤에는 저절로 한다
    //   메뉴의 단추로 모두 지운다. 마을을 지울 때 그 마을의 것도 함께 지운다. 손으로 놓은 것은 남는다
    // 손으로 놓기: 핫바 1 도구에서 논이나 밭을 고르고 왼쪽 클릭. 캐릭터 앞의 네모가 배미 하나가 된다
    //   이웃한 배미, 집, 길, 물에 걸리면 걸린 곳을 뺀 모양이 된다. 겹치게 겨누면 이웃한 배미에 바짝 붙는다
    //   Ctrl + 휠 = 크기, Ctrl + Shift + 휠 = 방향, Shift + 클릭 = 겨눈 배미 지우기 (마을의 배미도 하나씩 지울 수 있다)
    //   하늘색 줄 = 놓일 모양 (아랫줄 = 지금 땅, 윗줄 = 배미의 높이), 노랑 = 지울 배미, 빨강 = 놓을 수 없음
    public partial class FormTerrain2
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const string FARM_SAVE_FOLDER = "farms";         // 논밭을 저장하는 폴더 (Saves/지형 이름 아래)
        private const int FARM_LENGTH_MIN = 10;                  // 손으로 놓는 배미의 긴 변의 최소 (m)
        private const int FARM_LENGTH_MAX = 40;                  // 손으로 놓는 배미의 긴 변의 최대 (m)
        private const int FARM_LENGTH_STEP = 2;                  // 휠 한 칸에 바꾸는 긴 변의 길이 (m)
        private const float FARM_WIDTH_RATIO = 0.6f;             // 긴 변에 대한 짧은 변의 비율
        private const float FARM_FEET_INSIDE = 1.0f;             // 캐릭터의 발이 네모의 변에서 안으로 들어와 있는 거리 (m)
        private const float FARM_REMOVE_REACH = 60.0f;           // 지울 배미를 겨눌 수 있는 거리 (m)
        private const float FARM_PREVIEW_MOVE = 0.15f;           // 이보다 적게 움직이면 놓일 모양을 다시 구하지 않는다 (m)
        private const int FARM_PREVIEW_MS = 300;                 // 가만히 있어도 이 시간마다 다시 구한다 (ms). 그사이 집이나 논밭이 바뀔 수 있다

        // ── 구조체 ───────────────────────────────────────────────────

        /// <summary>배미를 놓으려고 겨눈 곳</summary>
        private struct FarmAim
        {
            public FarmKind Kind;       // 논인가 밭인가
            public float X;             // 가운데 (월드)
            public float Y;             // 가운데 (월드)
            public float Yaw;           // 긴 변의 방향 (라디안)
            public int Length;          // 긴 변 (m)

            public bool IsSame(FarmAim other)
            {
                return Kind == other.Kind && Yaw == other.Yaw && Length == other.Length
                    && Math.Abs(X - other.X) < FARM_PREVIEW_MOVE && Math.Abs(Y - other.Y) < FARM_PREVIEW_MOVE;
            }
        }

        // ── 멤버변수 ─────────────────────────────────────────────────
        private FarmStore _farms;                                // 월드의 논밭
        private FarmSoilTexture _farmSoil;                       // 논밭의 흙 무늬. 지형이 핸들로 읽는다
        private FarmMaker _farmMaker;                            // 논밭 만들기
        private bool _farmToggleRequested;                       // 논밭 만들기나 멈추기 요청 (캐릭터 자리가 필요하므로 Update 에서 처리)
        private FarmPlotMaker _farmPlotMaker;                    // 손으로 놓는 배미 만들기
        private int _farmLength = 20;                            // 손으로 놓는 배미의 긴 변 (m)
        private FarmPlot _farmPreview;                           // 놓일 배미 (null = 놓을 수 없음)
        private string _farmProblem;                             // 놓을 수 없는 까닭 (null = 놓을 수 있음)
        private FarmAim _farmAim;                                // 놓일 배미를 구할 때 겨눈 곳
        private bool _isFarmToolUsed;                            // 논밭 도구를 쓰면서 길과 물의 그림을 읽어 두었는가
        private int _farmPreviewTick;                            // 놓일 배미를 구한 때 (Environment.TickCount)

        /// <summary>저장한 논밭을 읽고 지형에 잇는다. 구조물 스트리머를 만든 뒤, 월드 마을을 만들기 전에 부른다.</summary>
        private void InitFarms()
        {
            _farms = new FarmStore(GetSaveFolder(FARM_SAVE_FOLDER));
            _farmSoil = new FarmSoilTexture();
            _terrainRenderer.FarmSoilHandle = _farmSoil.Handle;  // 논밭을 그리기 전에 넣는다
            _terrainRenderer.LandUse.Land = _farms;              // 먼 땅에도 논밭의 색을 칠한다
            _terrainStreamer.NearZoneStreamer.Land = _farms;     // 첫 존을 읽기 전에 넣어야 닦은 땅이 바로 올라온다
            _farmMaker = new FarmMaker(_structureStreamer, _terrainStreamer, _farms);
            _farmPlotMaker = new FarmPlotMaker(new VillageGround(_terrainStreamer, _structureStreamer.IsLoaded, IsAwayFromRampart), _structureGroundCover, _farms);
        }

        /// <summary>월드의 마을에 논밭을 만들도록 요청한다. 만드는 중이면 멈춘다. (메뉴)</summary>
        private void RequestFarms()
        {
            _farmToggleRequested = _farmMaker != null;
        }

        /// <summary>마을의 논밭을 모두 지운다. 손으로 놓은 배미는 남는다. (메뉴)</summary>
        private void RemoveFarms()
        {
            if (_farmMaker == null) return;

            StopFarms();
            _hudGroup.SetText("culled", $"논밭: 마을 {_farms.Remove(null)}곳의 논밭을 지움. 땅은 원래대로 돌아간다");
        }

        /// <summary>논밭 만들기 요청을 처리하고, 하는 중이면 이어서 한다. 진행은 HUD 의 "village" 줄에 보인다.</summary>
        private void UpdateFarms(Camera camera)
        {
            if (_isFarmToolUsed && !IsFarmSelected())
            {
                _isFarmToolUsed = false;
                _farmPreview = null;
                _farmPreviewTick -= FARM_PREVIEW_MS + 1;    // 곧바로 다시 고르면 새로 구한다
                _farmPlotMaker.Release();       // 길과 물의 그림(타일마다 2 MB)을 버린다
            }
            if (_farmToggleRequested)
            {
                _farmToggleRequested = false;
                if (_farmMaker.IsRunning)
                {
                    StopFarms();
                    ShowFarmResult("멈춤");
                    return;
                }
                if (_worldVillages.IsRunning || _villageMaker.IsRunning || _innPlacer.IsRunning || IsCityRunning())
                {
                    _hudGroup.SetText("culled", _innPlacer.IsRunning ? "논밭: 주막을 다 놓은 뒤에 할 수 있다" : "논밭: 마을을 다 놓으면 저절로 만든다");
                    return;
                }
                StartFarms(camera);
            }
            if (!_farmMaker.IsRunning) return;

            _farmMaker.Update();
            if (_farmMaker.IsRunning)
            {
                _hudGroup.SetText("village", _farmMaker.TotalCount == 0 ? "논밭: 마을을 찾는 중"
                    : $"논밭 만들기: 마을 {_farmMaker.DoneCount} / {_farmMaker.TotalCount}, 배미 {_farmMaker.PlotCount}개  (메뉴의 논밭 만들기 = 멈추기)");
                return;
            }
            _hudGroup.SetText("village", "");
            ShowFarmResult("다 함");
        }

        /// <summary>논밭을 만들기 시작한다. 마을을 새로 놓은 뒤에도 부른다.</summary>
        private void StartFarms(Camera camera)
        {
            StopWorldBridges();     // 함께 하면 서로 옛 땅과 옛 구조물을 볼 수 있다
            Vertex3f pivot = camera.PivotPosition;
            if (!_farmMaker.Start(pivot.x, pivot.y)) _hudGroup.SetText("culled", "논밭: near_elev.pack 이 없음");
        }

        /// <summary>논밭 만들기를 멈추고 진행 줄을 지운다.</summary>
        private void StopFarms()
        {
            if (_farmMaker == null || !_farmMaker.IsRunning) return;

            _farmMaker.Stop();
            _hudGroup.SetText("village", "");
        }

        private void ShowFarmResult(string state)
        {
            _hudGroup.SetText("culled", _farmMaker.TotalCount == 0 ? "논밭: 새로 만들 마을이 없음"
                : $"논밭: {state}. 마을 {_farmMaker.FarmCount} / {_farmMaker.TotalCount}곳, 배미 {_farmMaker.PlotCount}개");
        }

        /// <summary>핫바에서 논이나 밭을 골랐는가</summary>
        private bool IsFarmSelected()
        {
            int itemId = GetSelectedItem();
            return itemId == ITEM_PADDY || itemId == ITEM_FIELD;
        }

        /// <summary>손으로 놓는 배미의 크기를 휠 칸 수만큼 바꾼다.</summary>
        private void ChangeFarmSize(int notches)
        {
            _farmLength = Math.Max(FARM_LENGTH_MIN, Math.Min(FARM_LENGTH_MAX, _farmLength + notches * FARM_LENGTH_STEP));
            _hudGroup.SetText("culled", $"배미의 크기 {_farmLength} × {_farmLength * FARM_WIDTH_RATIO:F0} m");
        }

        /// <summary>놓일 배미를 보여 주고 놓기 요청을 처리한다. 핫바에서 논이나 밭을 골랐을 때만 부른다.</summary>
        private void UpdateFarmPlacing(Camera camera, bool isRequested)
        {
            Vertex3f pivot = GetAimOrigin(camera);
            GetHorizontalForward(camera, out float dirX, out float dirY);
            FarmAim aim = new FarmAim
            {
                Kind = GetSelectedItem() == ITEM_PADDY ? FarmKind.Paddy : FarmKind.Dry,
                Yaw = _structureYawDegree * (float)Math.PI / 180.0f,
                Length = _farmLength,
            };

            // 어느 방향이든 발이 네모의 가까운 변 바로 안에 오게 둔다
            float cos = (float)Math.Cos(aim.Yaw), sin = (float)Math.Sin(aim.Yaw), width = _farmLength * FARM_WIDTH_RATIO;
            float distance = Math.Min((_farmLength * 0.5f - FARM_FEET_INSIDE) / Math.Max(Math.Abs(dirX * cos + dirY * sin), 1.0e-3f),
                (width * 0.5f - FARM_FEET_INSIDE) / Math.Max(Math.Abs(-dirX * sin + dirY * cos), 1.0e-3f));
            aim.X = pivot.x + dirX * distance;
            aim.Y = pivot.y + dirY * distance;

            _isFarmToolUsed = true;
            if (isRequested || !aim.IsSame(_farmAim) || unchecked(Environment.TickCount - _farmPreviewTick) > FARM_PREVIEW_MS)
            {
                _farmAim = aim;
                _farmPreviewTick = Environment.TickCount;
                if (_farmMaker.IsRunning)
                {
                    _farmPreview = null;
                    _farmProblem = "마을의 논밭을 만드는 중";
                }
                else if (!IsFarmGroundLoaded(aim)) _farmProblem = "구조물을 읽는 중";
                else _farmPlotMaker.TryCreate(aim.Kind, aim.X, aim.Y, aim.Yaw, _farmLength, width, out _farmPreview, out _farmProblem);
            }

            string name = GetFarmName(aim.Kind);
            if (_farmProblem != null) AddPadLines(new TerrainPad(PadMode.Restore, aim.X, aim.Y, aim.Yaw, _farmLength * 0.5f, width * 0.5f, 0.0f), ERASE_COLOR);
            else AddFarmLines(_farmPreview, PREVIEW_COLOR_SNAP, true);
            if (!isRequested) return;

            if (_farmProblem != null)
            {
                _hudGroup.SetText("culled", $"{name}: 놓을 수 없음. {_farmProblem}");
                return;
            }

            // 곡괭이로 판 곳은 원래대로 돌려놓는다. 닦은 땅 위에 더해져 바닥이 울퉁불퉁해지기 때문이다
            TryApplyPad(new TerrainPad(PadMode.Restore, aim.X, aim.Y, aim.Yaw, _farmLength * 0.5f, width * 0.5f, 0.0f));
            _farms.Add(new Farmland(_farmPreview.X, _farmPreview.Y, new[] { _farmPreview }, true));
            _hudGroup.SetText("culled", $"{name} 놓음 {_farmPreview.GetArea():F0} m² (Ctrl + 휠 = 크기, Shift + 클릭 = 지우기)");
            _farmPreviewTick -= FARM_PREVIEW_MS + 1;    // 방금 놓은 배미를 피해 다시 구한다
        }

        /// <summary>Shift 를 누르고 있을 때: 지울 배미를 보여 주고 지우기 요청을 처리한다.</summary>
        private void UpdateFarmRemoving(Camera camera, bool isRequested)
        {
            FarmPlot plot = PickFarmPlot(camera);
            if (plot != null) AddFarmLines(plot, PAD_COLOR_RESTORE, false);
            if (!isRequested) return;

            if (plot == null) _hudGroup.SetText("culled", "논밭: 지울 배미가 없음. 배미를 화면 가운데로 겨눠야 한다");
            else if (_farmMaker.IsRunning) _hudGroup.SetText("culled", "논밭: 마을의 논밭을 만드는 중");
            else if (_farms.RemovePlot(plot)) _hudGroup.SetText("culled", $"{GetFarmName(plot.Kind)} 지움 {plot.GetArea():F0} m²");
            _farmPreviewTick -= FARM_PREVIEW_MS + 1;
        }

        /// <summary>시선이 땅에 닿는 곳의 배미. 땅에 닿지 않거나 배미가 없으면 null</summary>
        private FarmPlot PickFarmPlot(Camera camera)
        {
            const float STEP = 0.5f;        // 시선을 따라 살피는 간격 (m)
            Vertex3f from = GetAimOrigin(camera), forward = camera.Forward;
            for (float t = 0.0f; t < FARM_REMOVE_REACH; t += STEP)
            {
                float x = from.x + forward.x * t, y = from.y + forward.y * t;
                float? ground = _terrainStreamer.SampleZoneHeight(x, y);
                if (!ground.HasValue) return null;
                if (from.z + forward.z * t <= ground.Value) return _farms.FindPlot(x, y);
            }
            return null;
        }

        /// <summary>배미가 닿는 존의 구조물을 모두 읽었는가</summary>
        private bool IsFarmGroundLoaded(FarmAim aim)
        {
            return IsPadStructuresLoaded(new TerrainPad(PadMode.Restore, aim.X, aim.Y, aim.Yaw, aim.Length * 0.5f, aim.Length * 0.5f, 0.0f));
        }

        /// <summary>배미의 둘레를 줄로 보인다.</summary>
        /// <param name="hasLevel">배미의 높이도 줄과 말뚝으로 보이는가</param>
        private void AddFarmLines(FarmPlot plot, Vertex3f color, bool hasLevel)
        {
            short[] points = plot.Points;
            int last = points.Length - 2;
            Vertex3f previous = GetFarmLinePoint(plot, points[last] / FarmPlot.POINT_SCALE, points[last + 1] / FarmPlot.POINT_SCALE, out Vertex3f previousLevel);
            for (int i = 0; i < points.Length; i += 2)
            {
                float x0 = points[last] / FarmPlot.POINT_SCALE, y0 = points[last + 1] / FarmPlot.POINT_SCALE;
                float x1 = points[i] / FarmPlot.POINT_SCALE, y1 = points[i + 1] / FarmPlot.POINT_SCALE;
                int steps = Math.Max(1, (int)Math.Ceiling(Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0)) / 2.0));     // 줄이 땅에 묻히지 않게 2 m 마다 땅을 따라 꺾는다
                for (int k = 1; k <= steps; k++)
                {
                    float t = k / (float)steps;
                    Vertex3f point = GetFarmLinePoint(plot, x0 + (x1 - x0) * t, y0 + (y1 - y0) * t, out Vertex3f level);
                    _padLines.Add(new MarkerLine { From = previous, To = point, Color = color });
                    if (hasLevel)
                    {
                        _padLines.Add(new MarkerLine { From = previousLevel, To = level, Color = color });
                        if (k == steps) _padLines.Add(new MarkerLine { From = point, To = level, Color = color });
                    }
                    previous = point;
                    previousLevel = level;
                }
                last = i;
            }
        }

        /// <summary>둘레의 한 점의 땅 위 자리와, 배미의 높이에 있는 자리</summary>
        private Vertex3f GetFarmLinePoint(FarmPlot plot, float dx, float dy, out Vertex3f level)
        {
            float x = (float)(plot.X + dx), y = (float)(plot.Y + dy), height = plot.GetHeight(dx, dy);
            level = new Vertex3f(x, y, height + PAD_LINE_RAISE * 2.0f);
            return new Vertex3f(x, y, (_terrainStreamer.SampleZoneHeight(x, y) ?? height) + PAD_LINE_RAISE);
        }

        private void DisposeFarms()
        {
            _farmPlotMaker = null;
            _farmMaker?.Dispose();      // 백그라운드에서 존 파일과 지형 파일을 읽으므로 먼저 멈춘다
            _farmMaker = null;
            if (_terrainRenderer != null) _terrainRenderer.FarmSoilHandle = 0;      // 지운 무늬를 읽지 않게 먼저 뺀다
            _farmSoil?.Dispose();
            _farmSoil = null;
        }

        private static string GetFarmName(FarmKind kind) => kind == FarmKind.Paddy ? "논" : "밭";
    }
}