using Common.Abstractions;
using Landscape;
using OpenGL;
using Structures;
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace csgl3d
{
    // 길 긋기의 폼 쪽 연결. 길의 저장과 땅에 적기는 Landscape/Road 가, 바닥은 inc_road.glsl 이 그린다
    // 핫바 2 바닥과 다리에서 한길, 마을 길, 산길, 돌길을 고른다
    //   클릭할 때마다 점이 놓이고 그 사이에 길이 난다. 마지막 점을 클릭하면 그만 긋는다
    //   다른 길에 겨누면 그 길에 붙고 거기서 끝난다. 길의 끝을 클릭하면 이어 긋는다
    //   Ctrl + 휠 = 폭, Shift + 클릭 = 겨눈 구간(점과 점 사이) 지우기
    //   하늘색 줄 = 놓일 길의 두 가장자리. 노랑 = 지울 것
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
        private static readonly string[] ROAD_NAMES = { "한길", "마을 길", "산길", "돌길" };     // RoadKind 의 순서
        private static readonly float[] ROAD_WIDTHS = { 5.0f, 3.4f, 1.0f, 3.0f };                // RoadKind 의 순서 → 처음 폭 (m)

        // ── 멤버변수 ─────────────────────────────────────────────────
        private RoadStore _roads;                       // 놓은 길
        private IReservedLand _reservedLands;           // 숲, 바위, 절벽이 비울 땅 (논밭 + 길)
        private Road _roadDrawing;                      // 긋고 있는 길 (null = 없음)
        private RoadPoint? _roadStart;                  // 둘째 점을 기다리는 첫 점 (null = 없음)
        private RoadKind _roadDrawingKind;              // 긋고 있는 것의 종류
        private readonly float[] _roadWidths = (float[])ROAD_WIDTHS.Clone();    // 종류마다 놓을 폭
        private readonly List<GroundRect> _roadBases = new List<GroundRect>();  // 길에 닿는 구조물 (재사용)

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>길을 읽고 땅에 잇는다. 논밭을 만든 뒤, 숲과 바위를 만들기 전에 부른다.</summary>
        private void InitRoads()
        {
            _roads = new RoadStore(Path.Combine(GetSaveFolder(ROAD_SAVE_FOLDER), ROAD_SAVE_FILE));
            _terrainStreamer.NearZoneStreamer.Road = new RoadLayer(_roads);     // 첫 존을 읽기 전에 넣는다
            _reservedLands = new ReservedLands(_farms, _roads);
        }

        /// <summary>핫바에서 고른 길의 종류. 길을 고르지 않았으면 null</summary>
        private RoadKind? GetSelectedRoadKind()
        {
            int item = GetSelectedItem();
            return item >= ITEM_ROAD && item < ITEM_ROAD + ROAD_NAMES.Length ? (RoadKind?)(item - ITEM_ROAD) : null;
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
                    _roadDrawing = new Road(road.Kind, road.Width, points);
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
            AddRoadLines(made, leg - 1, leg, PREVIEW_COLOR_SNAP);     // 새 점에 따라 앞 구간의 휘는 모양도 바뀐다

            double length = Math.Sqrt((at.X - last.X) * (at.X - last.X) + (at.Y - last.Y) * (at.Y - last.Y));
            string warning = IsRoadOverStructure(made, leg) ? ". 구조물 위를 지남" : "";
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
                _hudGroup.SetText("culled", "길: 지울 길을 겨눈다 (원래 있던 길은 아직 지울 수 없음)");
                return;
            }

            AddRoadLines(road, segment.Leg, segment.Leg, PAD_COLOR_RESTORE);
            if (!isRequested)
            {
                _hudGroup.SetText("culled", $"{ROAD_NAMES[(int)road.Kind]}: 클릭 = 노란 줄의 구간 지우기");
                return;
            }
            string failure = _roads.RemoveLeg(road, segment.Leg);
            _hudGroup.SetText("culled", "길 한 구간 지움" + (failure == null ? "" : $". 저장하지 못함: {failure}"));
        }

        /// <summary>겨눈 자리. 다른 길의 가까이면 그 길의 가운데로 옮기고 true</summary>
        private bool SnapToRoad(Vertex3f aim, Road skip, out RoadPoint at)
        {
            bool isFound = _roads.FindNearest(aim.x, aim.y, ROAD_SNAP_REACH, skip, out _, out _, out double x, out double y);
            at = new RoadPoint(x, y);
            return isFound;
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

        private static bool IsNearRoadPoint(RoadPoint point, Vertex3f aim)
        {
            double dx = point.X - aim.x, dy = point.Y - aim.y;
            return dx * dx + dy * dy < ROAD_END_REACH * ROAD_END_REACH;
        }
    }
}
