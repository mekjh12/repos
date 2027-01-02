using Common;
using Common.Abstractions;
using Landscape;
using OpenGL;
using Structures;
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;
using Terrain.Streamer;
using ZetaExt;

namespace csgl3d
{
    // 길 긋기의 폼 쪽 연결. 길의 저장과 땅에 적기는 Landscape/Road 가, 바닥은 inc_road.glsl 이 그린다
    // 핫바 2 바닥과 다리에서 한길, 마을 길, 산길, 돌길을 고른다
    //   클릭할 때마다 점이 놓이고 그 사이에 길이 난다. 마지막 점을 클릭하면 그만 긋는다
    //   다른 길에 겨누면 그 길에 붙고 거기서 끝난다. 길의 끝을 클릭하면 이어 긋는다
    //   Ctrl + 휠 = 폭, Shift + 클릭 = 겨눈 구간(점과 점 사이) 지우기
    //   하늘색 줄 = 놓일 길의 두 가장자리. 노랑 = 지울 것. 빨강 = 너무 가팔라 놓을 수 없음
    // 놓은 길은 땅을 눕힌다 (RoadShaper). 산길이 가파르면 돌계단이 놓인다 (RoadSteps)
    // 길 지우기, 길 바꾸기: 새 길과 원래 길에 모두 쓴다
    //   원래 길은 겨눈 자리에서 갈림목까지가 한 구간이다. Ctrl + Shift + 휠 = 구간을 짧게 자르기
    //   클릭 = 지우기, 또는 고른 종류로 바꾸기 (Ctrl + 휠 = 종류). Shift + 클릭 = 지운 원래 길 되돌리기 (빨간 줄)
    // 메뉴의 "원래 길을 옛길로" = 지도에서 온 넓은 길을 흙길로 좁혀 그린다
    public partial class FormTerrain2
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const string ROAD_SAVE_FOLDER = "roads";        // 길을 저장하는 폴더 (Saves/지형 이름 아래)
        private const string ROAD_SAVE_FILE = "roads.txt";      // 그 폴더의 파일
        private const float ROAD_SNAP_REACH = 2.5f;             // 겨눈 자리가 길가에서 이 안이면 그 길에 붙는다 (m)
        private const float ROAD_END_REACH = 2.5f;              // 겨눈 자리가 점에서 이 안이면 그 점을 고른 것으로 본다 (m)
        private const float ROAD_ERASE_REACH = 2.0f;            // 지울 길을 겨눌 때 길가에서 봐주는 거리 (m)
        private const float ROAD_WIDTH_STEP = 0.2f;             // 휠 한 칸에 바뀌는 폭 (m)
        private const float ROAD_LINE_LIFT = 0.15f;             // 미리보기 줄을 땅에서 띄우는 높이 (m)
        private const float ROAD_RESTORE_REACH = 6.0f;          // 되돌릴 지운 자리를 겨눌 때 봐주는 거리 (m)
        private const double ROAD_SIMPLIFY = 0.4;               // 원래 길을 새 길로 바꿀 때 벗어나도 되는 거리 (m)
        private static readonly double[] ROAD_SPANS = { double.MaxValue, 200.0, 100.0, 50.0, 20.0 };        // 한 번에 지우는 길이 (m). 처음은 갈림목까지
        private static readonly string[] ROAD_CHANNEL_NAMES = { "고속도로", "큰길", "작은 길" };                // 원래 길의 갈래 (OriginalRoads 의 번호)
        private static readonly string[] ROAD_NAMES = { "한길", "마을 길", "산길", "돌길", "대로", "고샅", "둑길" };     // RoadKind 의 순서
        private static readonly float[] ROAD_WIDTHS = { 5.0f, 3.4f, 1.0f, 3.0f, 17.0f, 2.0f, 1.2f };                // RoadKind 의 순서 → 처음 폭 (m)

        // ── 멤버변수 ─────────────────────────────────────────────────
        private RoadStore _roads;                       // 놓은 길
        private RoadLayer _roadLayer;                   // 길을 땅에 적는 것
        private RoadFarLayer _roadFarLayer;             // 길을 먼 땅의 그림에 적는 것 (null = 그림 없음)
        private RoadTracer _roadTracer;                 // 원래 길의 구간 찾기
        private int _roadSpan;                          // 한 번에 지우는 길이 (ROAD_SPANS 의 번호)
        private RoadKind _roadChangeKind;               // 바꿀 종류
        private IReservedLand _reservedLands;           // 숲, 바위, 절벽이 비울 땅 (논밭 + 길)
        private Road _roadDrawing;                      // 긋고 있는 길 (null = 없음)
        private RoadPoint? _roadStart;                  // 둘째 점을 기다리는 첫 점 (null = 없음)
        private RoadKind _roadDrawingKind;              // 긋고 있는 것의 종류
        private readonly float[] _roadWidths = (float[])ROAD_WIDTHS.Clone();    // 종류마다 놓을 폭
        private readonly List<GroundRect> _roadBases = new List<GroundRect>();  // 길에 닿는 구조물 (재사용)

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>놓은 길을 읽고, 강과 길에 맞춰 땅을 다듬게 한다. 논밭을 만들기 전에 부른다 (월드 마을과 논밭이 다듬은 땅을 본다).</summary>
        private void InitRoadGround(RiverBed river)
        {
            _roads = new RoadStore(Path.Combine(GetSaveFolder(ROAD_SAVE_FOLDER), ROAD_SAVE_FILE),
                new RoadProfiler(_terrainStreamer.NearElevationPack, river));
            _terrainStreamer.NearZoneStreamer.Shaper = new ShaperChain(river, new RoadShaper(_roads, river));
            _roadPathFinder = new RoadPathFinder(new RoadProfiler(_terrainStreamer.NearElevationPack, river), _terrainStreamer.MidFeaturePack);      // FormTerrain2.RoadLink.cs
        }

        /// <summary>길을 땅에 잇는다. 논밭을 만든 뒤, 숲과 바위를 만들기 전에 부른다.</summary>
        private void InitRoads()
        {
            OriginalRoads original = new OriginalRoads(_terrainStreamer.MidFeaturePack);
            _roadLayer = new RoadLayer(_roads, original);
            _roadTracer = new RoadTracer(original);
            SetOldRoads(IniFile.GetPrivateProfileString("road", "OldStyle", "True") == "True");
            _terrainStreamer.NearZoneStreamer.Road = _roadLayer;                // 첫 존과 타일을 읽기 전에 넣는다
            if (_terrainStreamer.MidFeaturePack != null) _terrainStreamer.MidFeaturePack.Overlay = new RoadTileLayer(_roads, original);
            _reservedLands = new ReservedLands(_farms, _roads);
            if (_terrainStreamer.FarFeaturePath != null && _terrainStreamer.MidFeaturePack != null)
                _roadFarLayer = new RoadFarLayer(_terrainStreamer.FarFeaturePath, _roads, original, _roadLayer,
                    _terrainStreamer.UploadFarFeature, _terrainStreamer.RefreshFarFeature);
        }

        /// <summary>원래 길을 옛길로 볼지 정한다. 가까운 땅은 가까운 존부터 바뀐다</summary>
        private void SetOldRoads(bool isOld)
        {
            _roadLayer.IsOldStyle = isOld;
            if (isOld)
            {
                Vertex3f half = new Vertex3f(_roadLayer.GetHalf(0), _roadLayer.GetHalf(1), _roadLayer.GetHalf(2));
                _terrainRenderer.SetRoadWidths(half, half, 0.35f);
                FeatureDistances.SetHalfWidths(half.x, half.y, half.z);
            }
            else
            {
                _terrainRenderer.SetRoadWidths(new Vertex3f(14.6f, 14.9f, 4.0f), new Vertex3f(20.0f, 10.3f, 6.5f), 1.0f);
                FeatureDistances.SetHalfWidths(20.0f, 10.0f, 4.0f);
            }
        }

        private void ToggleOldRoads()
        {
            if (_roadLayer == null) return;

            SetOldRoads(!_roadLayer.IsOldStyle);
            _hudGroup.SetText("culled", _roadLayer.IsOldStyle ? "원래 길을 옛길로 보임 (큰길 5 m, 작은 길 3.4 m)" : "원래 길을 구운 그대로 보임");
        }

        /// <summary>핫바에서 길 지우기나 길 바꾸기를 골랐는가</summary>
        private bool IsRoadEditSelected()
        {
            int item = GetSelectedItem();
            return item == ITEM_ROAD_ERASE || item == ITEM_ROAD_CHANGE;
        }

        /// <summary>한 번에 지우는 길이나 바꿀 종류를 바꾼다.</summary>
        private void ChangeRoadEdit(int notches, bool isSpan)
        {
            if (isSpan)
            {
                _roadSpan = Math.Max(0, Math.Min(ROAD_SPANS.Length - 1, _roadSpan - notches));
                return;
            }
            if (GetSelectedItem() != ITEM_ROAD_CHANGE) return;
            int count = ROAD_NAMES.Length;
            _roadChangeKind = (RoadKind)((((int)_roadChangeKind + notches) % count + count) % count);
        }

        /// <summary>핫바에서 고른 길의 종류. 길을 고르지 않았으면 null</summary>
        private RoadKind? GetSelectedRoadKind()
        {
            return GetRoadKind(GetSelectedItem());
        }

        /// <summary>놓을 길의 폭을 휠 칸 수만큼 바꾼다.</summary>
        private void ChangeRoadWidth(int notches)
        {
            RoadKind? kind = GetSelectedRoadKind();
            if (!kind.HasValue) return;

            int i = (int)kind.Value;
            _roadWidths[i] = Math.Max(Road.WIDTH_MIN, Math.Min(Road.WIDTH_MAX, _roadWidths[i] + notches * ROAD_WIDTH_STEP));
            _hudGroup.SetText("culled", $"{ROAD_NAMES[i]}의 폭 {_roadWidths[i]:F1} m");
        }

        /// <summary>길 도구를 내려놓았거나 다른 종류를 골랐으면 긋던 것을 끝낸다. 매 프레임 부른다.</summary>
        private void ReleaseRoadTool()
        {
            if (GetSelectedRoadKind() != _roadDrawingKind) EndRoad();
        }

        /// <summary>그만 긋는다. 놓은 길은 남는다</summary>
        private void EndRoad()
        {
            _roadDrawing = null;
            _roadStart = null;
        }

        /// <summary>다음 점을 보여 주고 놓기 요청을 처리한다.</summary>
        private void UpdateRoadPlacing(Camera camera, RoadKind kind, bool isRequested)
        {
            _roadDrawingKind = kind;
            if (!PickRampartGround(GetAimOrigin(camera), camera.Forward, out Vertex3f aim))
            {
                _hudGroup.SetText("culled", "길: 땅을 겨눈다");
                return;
            }
            if (_roadDrawing == null && !_roadStart.HasValue) StartRoad(aim, kind, isRequested);
            else ContinueRoad(aim, kind, isRequested);
        }

        /// <summary>첫 점을 놓거나, 길의 끝에서 이어 긋기 시작한다.</summary>
        private void StartRoad(Vertex3f aim, RoadKind kind, bool isRequested)
        {
            string name = ROAD_NAMES[(int)kind];
            foreach (Road road in _roads.Roads)
            {
                if (road.Kind != kind) continue;
                bool isFirst = IsNearRoadPoint(road.GetPoint(0), aim);
                if (!isFirst && !IsNearRoadPoint(road.GetPoint(road.PointCount - 1), aim)) continue;

                RoadPoint end = road.GetPoint(isFirst ? 0 : road.PointCount - 1);
                AddRoadPost(end, PREVIEW_COLOR_SNAP);
                _hudGroup.SetText("culled", $"{name}: 클릭 = 이 끝에서 이어 긋기");
                if (!isRequested) return;

                _roadWidths[(int)kind] = road.Width;       // 이어 그을 때는 그 길의 폭을 따른다
                _roadDrawing = road;
                if (isFirst)        // 끝에 점을 더하므로 뒤집어 둔다
                {
                    List<RoadPoint> points = road.CopyPoints();
                    points.Reverse();
                    _roadDrawing = new Road(road.Kind, road.Width, points, road.Origin);
                    _roads.Replace(road, _roadDrawing);
                }
                return;
            }

            bool isSnapped = SnapToRoad(aim, null, out RoadPoint at);
            AddRoadPost(at, PREVIEW_COLOR_SNAP);
            _hudGroup.SetText("culled", $"{name}: 첫 점{(isSnapped ? " (길에 붙임)" : "")}. 클릭 = 놓기, Ctrl + 휠 = 폭 {_roadWidths[(int)kind]:F1} m");
            if (isRequested) _roadStart = at;
        }

        /// <summary>마지막 점에서 겨눈 자리까지 이어 보고, 요청이 있으면 놓는다.</summary>
        private void ContinueRoad(Vertex3f aim, RoadKind kind, bool isRequested)
        {
            string name = ROAD_NAMES[(int)kind];
            RoadPoint last = _roadDrawing != null ? _roadDrawing.GetPoint(_roadDrawing.PointCount - 1) : _roadStart.Value;
            if (IsNearRoadPoint(last, aim))
            {
                AddRoadPost(last, PAD_COLOR_RESTORE);
                _hudGroup.SetText("culled", $"{name}: 클릭 = 그만 긋기");
                if (isRequested) EndRoad();
                return;
            }

            bool isSnapped = SnapToRoad(aim, _roadDrawing, out RoadPoint at);
            List<RoadPoint> points = _roadDrawing != null ? _roadDrawing.CopyPoints() : new List<RoadPoint> { last };
            points.Add(at);
            Road made = new Road(kind, _roadWidths[(int)kind], points);
            int leg = points.Count - 2;
            _roads.Profile(made, _roadDrawing);
            bool isSteep = made.IsLegSteep(leg);
            AddRoadLines(made, leg - 1, leg, isSteep ? ERASE_COLOR : PREVIEW_COLOR_SNAP);     // 새 점에 따라 앞 구간의 휘는 모양도 바뀐다

            double length = Math.Sqrt((at.X - last.X) * (at.X - last.X) + (at.Y - last.Y) * (at.Y - last.Y));
            string warning = IsRoadOverStructure(made, leg) ? ". 구조물 위를 지남" : "";
            if (isSteep)
            {
                _hudGroup.SetText("culled", $"{name}: 너무 가파름 (깎고 돋우기 {RoadProfiler.MAX_CUT:F0} m 넘음). 비탈을 비스듬히 긋거나 산길로 긋는다");
                return;
            }
            if (!isRequested)
            {
                _hudGroup.SetText("culled", $"{name}: {length:F0} m{(isSnapped ? ", 길에 붙임" : "")}{warning}. 클릭 = 놓기, Ctrl + 휠 = 폭 {made.Width:F1} m, 마지막 점 클릭 = 그만");
                return;
            }

            string failure = _roads.Replace(_roadDrawing, made);
            _hudGroup.SetText("culled", $"{name} {length:F0} m 놓음{warning} (Shift + 클릭 = 지우기)" + (failure == null ? "" : $". 저장하지 못함: {failure}"));
            _roadDrawing = made;
            _roadStart = null;
            if (isSnapped) EndRoad();     // 다른 길에 닿으면 거기서 끝난다
        }

        /// <summary>Shift 를 누르고 있을 때: 지울 구간을 보여 주고 지우기 요청을 처리한다.</summary>
        private void UpdateRoadRemoving(Camera camera, bool isRequested)
        {
            EndRoad();
            Road road = null;
            RoadSegment segment = default(RoadSegment);
            bool isFound = PickRampartGround(GetAimOrigin(camera), camera.Forward, out Vertex3f aim)
                && _roads.FindNearest(aim.x, aim.y, ROAD_ERASE_REACH, null, out road, out segment, out _, out _);
            if (!isFound)
            {
                _hudGroup.SetText("culled", "길: 지울 새 길을 겨눈다 (원래 있던 길은 \"길 지우기\"로 지운다)");
                return;
            }

            AddRoadLines(road, segment.Leg, segment.Leg, PAD_COLOR_RESTORE);
            if (!isRequested)
            {
                _hudGroup.SetText("culled", $"{ROAD_NAMES[(int)road.Kind]}: 클릭 = 노란 줄의 구간 지우기");
                return;
            }
            string failure = _roads.RemoveLegs(road, segment.Leg, segment.Leg);
            _hudGroup.SetText("culled", "길 한 구간 지움" + (failure == null ? "" : $". 저장하지 못함: {failure}"));
        }

        /// <summary>길 지우기와 길 바꾸기: 겨눈 구간을 보여 주고 요청을 처리한다.</summary>
        private void UpdateRoadEditing(Camera camera, bool isChanging, bool isRequested)
        {
            string name = isChanging ? "길 바꾸기" : "길 지우기";
            if (!PickRampartGround(GetAimOrigin(camera), camera.Forward, out Vertex3f aim))
            {
                _hudGroup.SetText("culled", $"{name}: 땅을 겨눈다");
                return;
            }

            bool isReady = _roadTracer.Prepare(aim.x, aim.y);
            string span = _roadSpan == 0 ? "갈림목까지" : $"{ROAD_SPANS[_roadSpan]:F0} m 까지";
            string help = $"Ctrl + Shift + 휠 = 길이 ({span}), Shift + 클릭 = 지운 길 되돌리기" + (isChanging ? $", Ctrl + 휠 = 종류 ({ROAD_NAMES[(int)_roadChangeKind]})" : "");

            // 새 길과 원래 길 가운데 가까운 것을 고른다
            bool isMade = _roads.FindNearest(aim.x, aim.y, ROAD_ERASE_REACH, null, out Road road, out RoadSegment segment, out _, out _);
            RoadTrace trace = isReady ? _roadTracer.Pick(aim.x, aim.y, ROAD_ERASE_REACH, ROAD_SPANS[_roadSpan], _roads.Erasers, _roadLayer.GetHalf) : null;
            if (isMade && trace != null) isMade = segment.GetDistance(aim.x, aim.y) <= trace.Distance;
            if (isMade)
            {
                EditMadeRoad(road, segment, aim, isChanging, isRequested, help);
                return;
            }
            if (trace == null)
            {
                _hudGroup.SetText("culled", isReady ? $"{name}: 길을 겨눈다. {help}" : $"{name}: 둘레의 길을 읽는 중");
                return;
            }

            AddRoadPath(trace.Points, _roadLayer.GetHalf(trace.Channel), isChanging ? PREVIEW_COLOR_SNAP : PAD_COLOR_RESTORE);
            string what = $"원래 {ROAD_CHANNEL_NAMES[trace.Channel]} {trace.Length:F0} m";
            if (!isRequested)
            {
                _hudGroup.SetText("culled", $"{what}. 클릭 = {(isChanging ? ROAD_NAMES[(int)_roadChangeKind] + "로 바꾸기" : "지우기")}, {help}");
                return;
            }
            Road made = isChanging ? new Road(_roadChangeKind, _roadWidths[(int)_roadChangeKind], RoadTracer.Simplify(trace.Points, ROAD_SIMPLIFY)) : null;
            string failure = _roads.Erase(new RoadEraser(trace.Channel, trace.Points), made);
            _hudGroup.SetText("culled", $"{what} {(isChanging ? "바꿈" : "지움")} (Shift + 클릭 = 되돌리기)" + (failure == null ? "" : $". 저장하지 못함: {failure}"));
        }

        /// <summary>새 길을 지우거나 종류를 바꾼다. 바꾸기는 길 전체, 지우기는 정한 길이에 걸친 구간들이다</summary>
        private void EditMadeRoad(Road road, RoadSegment aimed, Vertex3f aim, bool isChanging, bool isRequested, string help)
        {
            int from = 0, to = road.PointCount - 2;
            if (!isChanging && _roadSpan > 0) GetRoadLegs(road, aimed, ROAD_SPANS[_roadSpan], out from, out to);
            AddRoadLines(road, from, to, isChanging ? PREVIEW_COLOR_SNAP : PAD_COLOR_RESTORE);

            string name = ROAD_NAMES[(int)road.Kind];
            if (!isRequested)
            {
                _hudGroup.SetText("culled", $"놓은 {name}. 클릭 = {(isChanging ? ROAD_NAMES[(int)_roadChangeKind] + "로 바꾸기" : "지우기")}, {help}");
                return;
            }
            string failure = isChanging ? _roads.Replace(road, new Road(_roadChangeKind, _roadWidths[(int)_roadChangeKind], road.CopyPoints(), road.Origin)) : _roads.RemoveLegs(road, from, to);
            _hudGroup.SetText("culled", $"놓은 {name} {(isChanging ? "바꿈" : "지움")}" + (failure == null ? "" : $". 저장하지 못함: {failure}"));
        }

        /// <summary>Shift 를 누르고 있을 때: 지운 원래 길을 보여 주고 되돌린다.</summary>
        private void UpdateRoadRestoring(Camera camera, bool isRequested)
        {
            bool isAimed = PickRampartGround(GetAimOrigin(camera), camera.Forward, out Vertex3f aim);
            RoadEraser found = isAimed ? _roads.FindEraser(aim.x, aim.y, ROAD_RESTORE_REACH) : null;
            foreach (RoadEraser eraser in _roads.Erasers)
            {
                if (!isAimed || eraser.GetDistance(aim.x, aim.y) > RAMPART_REACH) continue;
                AddRoadPath(eraser.Points, 0.5f, eraser == found ? PREVIEW_COLOR_SNAP : ERASE_COLOR);
            }
            if (!isRequested || found == null)
            {
                _hudGroup.SetText("culled", found != null ? "지운 길: 클릭 = 하늘색 줄의 길 되돌리기" : "지운 길: 되돌릴 빨간 줄을 겨눈다");
                return;
            }
            string failure = _roads.Restore(found);
            _hudGroup.SetText("culled", "지운 길을 되돌림" + (failure == null ? "" : $". 저장하지 못함: {failure}"));
        }

        /// <summary>겨눈 자리. 다른 길(새 길과 원래 길)의 가까이면 그 길의 가운데로 옮기고 true</summary>
        private bool SnapToRoad(Vertex3f aim, Road skip, out RoadPoint at)
        {
            bool isMade = _roads.FindNearest(aim.x, aim.y, ROAD_SNAP_REACH, skip, out _, out RoadSegment segment, out double x, out double y);
            bool isOriginal = _roadLayer.FindOriginal(aim.x, aim.y, ROAD_SNAP_REACH, out double originalX, out double originalY, out double distance);
            at = isOriginal && (!isMade || distance < segment.GetDistance(aim.x, aim.y) - segment.Half) ? new RoadPoint(originalX, originalY) : new RoadPoint(x, y);
            return isMade || isOriginal;
        }

        /// <summary>그 구간이 구조물이 덮은 자리를 지나는가</summary>
        private bool IsRoadOverStructure(Road road, int leg)
        {
            foreach (RoadSegment segment in road.Segments)
            {
                if (segment.Leg != leg) continue;

                float x = (float)segment.X1, y = (float)segment.Y1;
                _roadBases.Clear();
                _structureGroundCover.CollectBases(x, y, segment.Half, _roadBases);
                foreach (GroundRect rect in _roadBases)
                    if (rect.Contains(x, y)) return true;
            }
            return false;
        }

        /// <summary>from 에서 to 까지 구간의 두 가장자리를 줄로 보인다.</summary>
        private void AddRoadLines(Road road, int from, int to, Vertex3f color)
        {
            foreach (RoadSegment segment in road.Segments)
            {
                if (segment.Leg < from || segment.Leg > to) continue;

                double dx = segment.X1 - segment.X0, dy = segment.Y1 - segment.Y0;
                double length = Math.Sqrt(dx * dx + dy * dy);
                if (length < 1.0e-6) continue;
                double sideX = -dy / length * segment.Half, sideY = dx / length * segment.Half;
                for (int side = -1; side <= 1; side += 2)
                    AddRoadLine(segment.X0 + sideX * side, segment.Y0 + sideY * side, segment.X1 + sideX * side, segment.Y1 + sideY * side, color);
            }
        }

        /// <summary>점을 이은 선의 두 가장자리를 줄로 보인다.</summary>
        private void AddRoadPath(IReadOnlyList<RoadPoint> points, float half, Vertex3f color)
        {
            for (int i = 1; i < points.Count; i++)
            {
                double dx = points[i].X - points[i - 1].X, dy = points[i].Y - points[i - 1].Y, length = Math.Sqrt(dx * dx + dy * dy);
                if (length < 1.0e-6) continue;
                double sideX = -dy / length * half, sideY = dx / length * half;
                for (int side = -1; side <= 1; side += 2)
                    AddRoadLine(points[i - 1].X + sideX * side, points[i - 1].Y + sideY * side, points[i].X + sideX * side, points[i].Y + sideY * side, color);
            }
        }

        /// <summary>땅을 따라 줄 하나를 긋는다. 땅의 높이를 모르면 긋지 않는다</summary>
        private void AddRoadLine(double x0, double y0, double x1, double y1, Vertex3f color)
        {
            float? z0 = _terrainStreamer.SampleZoneHeight((float)x0, (float)y0), z1 = _terrainStreamer.SampleZoneHeight((float)x1, (float)y1);
            if (!z0.HasValue || !z1.HasValue) return;

            _padLines.Add(new MarkerLine
            {
                From = new Vertex3f((float)x0, (float)y0, z0.Value + ROAD_LINE_LIFT),
                To = new Vertex3f((float)x1, (float)y1, z1.Value + ROAD_LINE_LIFT),
                Color = color
            });
        }

        /// <summary>점의 자리에 말뚝을 세워 보인다.</summary>
        private void AddRoadPost(RoadPoint point, Vertex3f color)
        {
            const float HEIGHT = 2.0f;      // 말뚝의 높이 (m)
            float? ground = _terrainStreamer.SampleZoneHeight((float)point.X, (float)point.Y);
            if (!ground.HasValue) return;

            Vertex3f foot = new Vertex3f((float)point.X, (float)point.Y, ground.Value);
            _padLines.Add(new MarkerLine { From = foot, To = new Vertex3f(foot.x, foot.y, foot.z + HEIGHT), Color = color });
        }

        // ── 정적함수 ─────────────────────────────────────────────────

        /// <summary>겨눈 토막에서 양쪽으로 span 의 반씩 간 곳까지 걸치는 구간</summary>
        private static void GetRoadLegs(Road road, RoadSegment aimed, double span, out int from, out int to)
        {
            int at = 0;
            for (int i = 0; i < road.Segments.Count; i++)
                if (road.Segments[i].X0 == aimed.X0 && road.Segments[i].Y0 == aimed.Y0 && road.Segments[i].Leg == aimed.Leg) at = i;
            from = to = aimed.Leg;
            for (int direction = -1; direction <= 1; direction += 2)
            {
                double length = 0.0;
                for (int i = at; i >= 0 && i < road.Segments.Count && length < span * 0.5; i += direction)
                {
                    RoadSegment piece = road.Segments[i];
                    length += Math.Sqrt((piece.X1 - piece.X0) * (piece.X1 - piece.X0) + (piece.Y1 - piece.Y0) * (piece.Y1 - piece.Y0));
                    if (direction < 0) from = piece.Leg;
                    else to = piece.Leg;
                }
            }
        }

        private static bool IsNearRoadPoint(RoadPoint point, Vertex3f aim)
        {
            double dx = point.X - aim.x, dy = point.Y - aim.y;
            return dx * dx + dy * dy < ROAD_END_REACH * ROAD_END_REACH;
        }
    }
}
