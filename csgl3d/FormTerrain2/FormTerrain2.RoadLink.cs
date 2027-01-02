using Common.Abstractions;
using KoreaVillage;
using Landscape;
using OpenGL;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace csgl3d
{
    // 길 잇기의 폼 쪽 연결. 길 찾기는 Landscape/Road 의 RoadPathFinder 가 백그라운드에서 한다
    // 핫바 2 바닥과 다리의 "길 잇기"
    //   클릭 = 시작, 클릭 = 끝 -> 길을 찾아 보여 준다. 다시 클릭 = 놓기. Shift + 클릭 = 그만두기
    //   시작한 자리를 다시 클릭하면 가장 가까운 길까지 찾는다. Ctrl + 휠 = 종류
    //   하늘색 줄 = 놓일 길. 빨강 = 그 종류의 기울기보다 가파른 곳. 이미 길이 있는 곳에는 새로 놓지 않는다
    // 메뉴의 "길 이어 주기" = 둘레의 성문과 마을을 가장 가까운 길에 잇는다. 하는 중에 누르면 멈춘다
    //   논밭은 지나지 않는다. "이은 길 지우기" = 이렇게 놓은 길만 모두 지우기
    public partial class FormTerrain2
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const double ROAD_LINK_MAX = 800.0;             // 두 곳의 가장 먼 거리 (m). 둘레의 집과 담은 이쯤까지 올라와 있다
        private const double ROAD_LINK_MIN = 8.0;               // 시작에서 이 안을 클릭하면 가까운 길까지 찾는다 (m)
        private const float ROAD_LINK_REACH = 600.0f;           // 메뉴에서 이어 줄 성문과 마을을 살피는 거리 (m)
        private const float ROAD_JOIN_REACH = 9.0f;             // 찾은 길의 끝을 이미 있는 길의 가운데로 옮길 때 살피는 거리 (m)

        // ── 멤버변수 ─────────────────────────────────────────────────
        private RoadPathFinder _roadPathFinder;                 // 길 찾기
        private Task<RoadPath> _roadPathTask;                   // 찾는 중인 일 (null = 없음)
        private RoadPoint? _roadLinkStart;                      // 시작 (null = 아직 없음)
        private RoadPathRequest _roadLinkRequest;               // 부탁한 것 (null = 없음)
        private RoadPath _roadLinkPath;                         // 찾은 길 (null = 없음)
        private readonly List<Road> _roadLinkRoads = new List<Road>();      // 놓을 길
        private RoadKind _roadLinkKind = RoadKind.Village;      // 놓을 종류
        private Queue<RoadLinkTarget> _roadLinkTargets;         // 메뉴에서 이어 줄 것 (null = 하지 않음)
        private RoadLinkTarget _roadLinkTarget;                 // 지금 잇는 것
        private bool _roadLinkToggleRequested;                  // 메뉴의 요청 (캐릭터 자리가 필요하므로 Update 에서 처리)
        private int _roadLinkMade;                              // 이은 곳의 수
        private int _roadLinkKnown;                             // 이미 길가인 곳의 수
        private int _roadLinkFailed;                            // 잇지 못한 곳의 수
        private int _roadLinkTotal;                             // 모든 곳의 수

        // ── 비공개함수 ───────────────────────────────────────────────

        private bool IsRoadLinkSelected()
        {
            return GetSelectedItem() == ITEM_ROAD_LINK;
        }

        /// <summary>놓을 종류를 바꾼다. 찾은 길이 있으면 그 종류로 다시 찾는다</summary>
        private void ChangeRoadLinkKind(int notches)
        {
            if (_roadLinkTargets != null) return;
            int count = ROAD_NAMES.Length;
            _roadLinkKind = (RoadKind)((((int)_roadLinkKind + notches) % count + count) % count);
            if (_roadLinkRequest == null) return;

            RoadPathRequest old = _roadLinkRequest;
            StopRoadSearch();
            StartRoadSearch(old.Start, old.End, _roadLinkKind, null);
        }

        /// <summary>성문과 마을을 길에 잇도록 요청한다. 하는 중이면 멈춘다. (메뉴)</summary>
        private void RequestRoadLinks()
        {
            _roadLinkToggleRequested = _roadPathFinder != null;
        }

        /// <summary>저절로 이은 길을 모두 지운다. (메뉴)</summary>
        private void RemoveRoadLinks()
        {
            if (_roads == null) return;
            EndRoadLinks();
            EndRoad();
            int count = _roads.RemoveWhere(road => road.Origin == RoadOrigin.Link, out string failure);
            _hudGroup.SetText("culled", $"저절로 이은 길 {count}개 지움" + (failure == null ? "" : $". 저장하지 못함: {failure}"));
        }

        /// <summary>메뉴의 요청을 처리하고, 잇는 중이면 이어서 한다. 도구를 내려놓았으면 찾은 길을 버린다. 매 프레임 부른다.</summary>
        private void UpdateRoadLinks(Camera camera)
        {
            if (_roadPathFinder == null) return;

            if (_roadLinkToggleRequested)
            {
                _roadLinkToggleRequested = false;
                if (_roadLinkTargets != null)
                {
                    EndRoadLinks();
                    _hudGroup.SetText("culled", $"길 이어 주기: 멈춤. {_roadLinkMade}곳 이음");
                    return;
                }
                StopRoadSearch();
                _roadLinkStart = null;
                _roadLinkTargets = new Queue<RoadLinkTarget>(RoadLinkTarget.Collect(_structures, _ramparts.Store, camera.PivotPosition.x, camera.PivotPosition.y, ROAD_LINK_REACH));
                _roadLinkTotal = _roadLinkTargets.Count;
                _roadLinkMade = _roadLinkKnown = _roadLinkFailed = 0;
            }
            if (_roadLinkTargets == null)
            {
                if (!IsRoadLinkSelected() && (_roadLinkStart.HasValue || _roadLinkRequest != null))
                {
                    StopRoadSearch();
                    _roadLinkStart = null;
                }
                return;
            }

            if (_roadLinkRequest != null)
            {
                _hudGroup.SetText("culled", $"길 이어 주기: {(_roadLinkTarget.IsGate ? "성문" : "마을")}에서 길을 찾는 중 ({_roadLinkTotal - _roadLinkTargets.Count} / {_roadLinkTotal})");
                if (!FinishRoadSearch(true)) return;
                if (_roadLinkPath.IsConnected) _roadLinkKnown++;
                else if (_roadLinkRoads.Count == 0) _roadLinkFailed++;
                else
                {
                    _roads.Replace(null, _roadLinkRoads.ToArray());     // 다음 것은 방금 놓은 길에도 이어진다
                    _roadLinkMade++;
                }
                StopRoadSearch();
                return;
            }
            if (_roadLinkTargets.Count == 0)
            {
                EndRoadLinks();
                _hudGroup.SetText("culled", _roadLinkTotal == 0 ? $"길 이어 주기: {ROAD_LINK_REACH:F0} m 안에 성문도 마을도 없음"
                    : $"길 이어 주기: {_roadLinkMade}곳 이음, {_roadLinkKnown}곳은 이미 길가, {_roadLinkFailed}곳은 둘레에 이을 길이 없음");
                return;
            }
            _roadLinkTarget = _roadLinkTargets.Dequeue();
            StartRoadSearch(new RoadPoint(_roadLinkTarget.X, _roadLinkTarget.Y), null, _roadLinkTarget.IsGate ? RoadKind.Highway : RoadKind.Village, _roadLinkTarget);
        }

        /// <summary>핫바의 길 잇기: 시작과 끝을 받고, 찾은 길을 보여 주고, 놓는다.</summary>
        private void UpdateRoadLinking(Camera camera, bool isRequested)
        {
            string name = ROAD_NAMES[(int)_roadLinkKind];
            if (_roadLinkTargets != null) return;       // 메뉴의 일을 하는 중이다

            if (_roadLinkRequest != null)
            {
                if (!FinishRoadSearch(false))
                {
                    _hudGroup.SetText("culled", $"길 잇기: {name}을 낼 곳을 찾는 중");
                    return;
                }
                ShowRoadLink(name, isRequested);
                return;
            }

            if (!PickRampartGround(GetAimOrigin(camera), camera.Forward, out Vertex3f aim))
            {
                _hudGroup.SetText("culled", "길 잇기: 땅을 겨눈다");
                return;
            }
            bool isSnapped = SnapToRoad(aim, null, out RoadPoint at);
            AddRoadPost(at, PREVIEW_COLOR_SNAP);
            string help = $"Ctrl + 휠 = 종류 ({name})";
            if (!_roadLinkStart.HasValue)
            {
                _hudGroup.SetText("culled", $"길 잇기: 시작할 곳{(isSnapped ? " (길에 붙임)" : "")}. 클릭 = 정하기, {help}");
                if (isRequested) _roadLinkStart = at;
                return;
            }

            RoadPoint start = _roadLinkStart.Value;
            AddRoadPost(start, PAD_COLOR_RESTORE);
            double length = Math.Sqrt((at.X - start.X) * (at.X - start.X) + (at.Y - start.Y) * (at.Y - start.Y));
            if (length > ROAD_LINK_MAX)
            {
                _hudGroup.SetText("culled", $"길 잇기: 너무 멂 ({length:F0} m). {ROAD_LINK_MAX:F0} m 까지. 나누어 잇는다");
                return;
            }
            bool isNearest = length < ROAD_LINK_MIN;
            _hudGroup.SetText("culled", isNearest ? $"길 잇기: 클릭 = 가장 가까운 길까지 찾기, {help}" : $"길 잇기: 곧게 {length:F0} m{(isSnapped ? ", 길에 붙임" : "")}. 클릭 = 길 찾기, {help}, Shift + 클릭 = 그만두기");
            if (isRequested) StartRoadSearch(start, isNearest ? (RoadPoint?)null : at, _roadLinkKind, null);
        }

        /// <summary>Shift 를 누르고 있을 때: 찾은 길이나 시작한 곳을 버린다.</summary>
        private void UpdateRoadLinkCanceling(bool isRequested)
        {
            bool hasWork = _roadLinkStart.HasValue || _roadLinkRequest != null;
            _hudGroup.SetText("culled", hasWork ? "길 잇기: 클릭 = 그만두고 처음부터" : "길 잇기: 놓은 길은 \"길 지우기\"로 지운다");
            if (!isRequested || _roadLinkTargets != null) return;
            StopRoadSearch();
            _roadLinkStart = null;
        }

        /// <summary>찾은 길을 보여 주고, 요청이 있으면 놓는다. 놓은 뒤에는 그 끝에서 이어서 한다</summary>
        private void ShowRoadLink(string name, bool isRequested)
        {
            if (_roadLinkPath.IsConnected || _roadLinkPath.Problem != null || _roadLinkRoads.Count == 0)
            {
                string reason = _roadLinkPath.Problem ?? (_roadLinkPath.IsConnected ? "시작한 곳이 이미 길 위이다" : "이미 길로 이어져 있다");
                _hudGroup.SetText("culled", $"길 잇기: {reason}. 클릭 = 처음부터");
                if (!isRequested) return;
                StopRoadSearch();
                _roadLinkStart = null;
                return;
            }

            bool isSteep = false;
            double length = 0.0;
            foreach (Road road in _roadLinkRoads)
            {
                for (int leg = 0; leg < road.PointCount - 1; leg++)
                {
                    RoadPoint a = road.GetPoint(leg), b = road.GetPoint(leg + 1);
                    length += Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
                    isSteep |= road.IsLegSteep(leg);
                }
                AddRoadLinkLines(road);
            }
            int farms = CollectRoadFarms().Count;
            string notes = (_roadLinkPath.RoadLength > 1.0 ? $", 있는 길로 {_roadLinkPath.RoadLength:F0} m" : "") + (_roadLinkPath.HasWater ? ". 물을 건넘 (메뉴의 다리 놓기)" : "")
                + (farms > 0 ? $". 논밭 {farms}배미를 지움" : "") + (isSteep ? ". 빨간 곳은 가파름" : "");
            if (!isRequested)
            {
                _hudGroup.SetText("culled", $"길 잇기: {name} {length:F0} m{notes}. 클릭 = 놓기, Ctrl + 휠 = 종류, Shift + 클릭 = 그만두기");
                return;
            }

            foreach (FarmPlot plot in CollectRoadFarms()) _farms.RemovePlot(plot);
            string failure = _roads.Replace(null, _roadLinkRoads.ToArray());
            _hudGroup.SetText("culled", $"길 잇기: {name} {length:F0} m 놓음{notes}" + (failure == null ? "" : $". 저장하지 못함: {failure}"));
            RoadPoint? end = _roadLinkRequest.End;
            StopRoadSearch();
            _roadLinkStart = end;
        }

        /// <summary>둘레의 집과 담, 성벽, 다리를 베껴 길 찾기를 백그라운드에 맡긴다.</summary>
        /// <param name="target">성문이나 마을. 손으로 정한 곳이면 null</param>
        private void StartRoadSearch(RoadPoint start, RoadPoint? end, RoadKind kind, RoadLinkTarget target)
        {
            RoadPathRequest request = new RoadPathRequest
            {
                Start = start,
                End = end,
                Kind = kind,
                Width = _roadWidths[(int)kind],
                Farms = _farms,
                CanCrossFarm = target == null
            };
            if (target != null)
            {
                request.DirX = target.DirX;
                request.DirY = target.DirY;
                if (target.IsGate)
                {
                    // 도성의 길은 성문 밖까지 나와 있다. 그 길에 닿은 것만으로는 바깥과 이어진 것이 아니다
                    foreach (Road road in _roads.Roads)
                        if (road.Origin == RoadOrigin.City) request.Inner.AddRange(road.Segments);
                }
                else request.Houses = target.Houses.ConvertAll(house => new RoadPoint(house.x, house.y));
            }
            RoadPathFinder.GetArea(request, out double left, out double bottom, out double right, out double top);
            _structureGroundCover.CollectObstacles((left + right) * 0.5, (bottom + top) * 0.5, (float)(right - left) * 0.5f, (float)(top - bottom) * 0.5f,
                request.Obstacles, request.Openings, request.Bridges);
            _ramparts.CollectObstacles(request.Obstacles);

            _roadLinkRequest = request;
            _roadPathTask = Task.Run(() => _roadPathFinder.Find(request));
        }

        /// <summary>찾기가 끝났으면 놓을 길을 만든다. 아직 찾는 중이면 false</summary>
        private bool FinishRoadSearch(bool isGenerated)
        {
            if (_roadPathTask == null) return true;
            if (!_roadPathTask.IsCompleted) return false;

            _roadLinkRoads.Clear();
            if (_roadPathTask.IsFaulted)
            {
                Console.WriteLine($"[Road] 길을 찾지 못함: {_roadPathTask.Exception.InnerException}");
                _roadLinkPath = new RoadPath { Problem = "길을 찾다가 오류가 남" };
            }
            else _roadLinkPath = _roadPathTask.Result;
            _roadPathTask = null;

            for (int i = 0; i < _roadLinkPath.Pieces.Count; i++)
            {
                List<RoadPoint> points = _roadLinkPath.Pieces[i];
                bool isStart = i == 0 && GetRoadGap(points[0], _roadLinkRequest.Start) < 0.01;
                bool isEnd = _roadLinkRequest.End.HasValue && GetRoadGap(points[points.Count - 1], _roadLinkRequest.End.Value) < 0.01;
                if (!isStart) JoinRoad(points, 0);
                if (!isEnd) JoinRoad(points, points.Count - 1);
                if (points.Count < 2 || GetRoadGap(points[0], points[points.Count - 1]) < 1.0) continue;

                Road road = new Road(_roadLinkRequest.Kind, _roadLinkRequest.Width, points, isGenerated ? RoadOrigin.Link : RoadOrigin.Hand);
                _roads.Profile(road);
                _roadLinkRoads.Add(road);
            }
            return true;
        }

        /// <summary>이미 있는 길에 닿은 끝을 그 길의 가운데로 옮긴다.</summary>
        private void JoinRoad(List<RoadPoint> points, int index)
        {
            RoadPoint inner = points[index == 0 ? 1 : index - 1];
            Vertex3f from = new Vertex3f((float)points[index].X, (float)points[index].Y, 0.0f);
            bool isMade = _roads.FindNearest(from.x, from.y, ROAD_JOIN_REACH, null, out _, out RoadSegment segment, out double x, out double y);
            bool isOriginal = _roadLayer.FindOriginal(from.x, from.y, ROAD_JOIN_REACH, out double originalX, out double originalY, out double distance);
            if (!isMade && !isOriginal) return;

            points[index] = isOriginal && (!isMade || distance < segment.GetDistance(from.x, from.y) - segment.Half) ? new RoadPoint(originalX, originalY) : new RoadPoint(x, y);
            if (points.Count > 2 && GetRoadGap(points[index], inner) < 3.0) points.RemoveAt(index == 0 ? 1 : index - 1);       // 너무 가까운 점은 선을 꺾는다
        }

        /// <summary>놓을 길이 지나는 배미</summary>
        private HashSet<FarmPlot> CollectRoadFarms()
        {
            HashSet<FarmPlot> plots = new HashSet<FarmPlot>();
            foreach (Road road in _roadLinkRoads)
                foreach (RoadSegment segment in road.Segments)
                {
                    FarmPlot plot = _farms.FindPlot(segment.X1, segment.Y1, Math.Min(segment.Half + 0.5f, FarmGround.SHAPE_REACH - 0.1f));
                    if (plot != null) plots.Add(plot);
                }
            return plots;
        }

        private void AddRoadLinkLines(Road road)
        {
            for (int leg = 0; leg < road.PointCount - 1; leg++) AddRoadLines(road, leg, leg, road.IsLegSteep(leg) ? ERASE_COLOR : PREVIEW_COLOR_SNAP);
        }

        /// <summary>찾는 일과 찾은 길을 버린다.</summary>
        private void StopRoadSearch()
        {
            if (_roadPathTask != null)
            {
                _roadPathFinder.Stop();
                try { _roadPathTask.Wait(); }
                catch (AggregateException ex) { Console.WriteLine($"[Road] 길을 찾지 못함: {ex.InnerException}"); }
                _roadPathTask = null;
            }
            _roadLinkRequest = null;
            _roadLinkPath = null;
            _roadLinkRoads.Clear();
        }

        /// <summary>메뉴에서 시킨 잇기를 그만둔다. 이미 놓은 길은 남는다</summary>
        private void EndRoadLinks()
        {
            StopRoadSearch();
            _roadLinkTargets = null;
            _roadLinkTarget = null;
            _roadLinkStart = null;
        }

        /// <summary>백그라운드의 일을 멈춘다. 지형의 파일을 닫기 전에 부른다</summary>
        private void DisposeRoadLinks()
        {
            if (_roadPathFinder == null) return;
            EndRoadLinks();
            _roadPathFinder = null;
        }

        // ── 정적함수 ─────────────────────────────────────────────────
        private static double GetRoadGap(RoadPoint a, RoadPoint b)
        {
            return Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
        }
    }
}
