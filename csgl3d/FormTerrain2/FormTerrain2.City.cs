using Common.Abstractions;
using KoreaVillage;
using Landscape;
using OpenGL;
using Structures;
using System;
using System.Collections.Generic;
using Terrain.Edit;

namespace csgl3d
{
    // 도성 한 번에 만들기의 폼 쪽 연결. 자리 찾기와 배치는 KoreaVillage/City 의 CityMaker 가 한다
    // 메뉴의 "도성 만들기"를 누르면 둘레에서 좋은 자리를 찾아 성벽과 성문 셋, 궁, 길, 마을을 차례로 짓는다. 하는 중에 누르면 멈춘다
    //   둘레에 자리가 없으면 6 km 안을 훑어 갈 곳을 알려 준다. 그곳에 가면 저절로 이어서 한다
    // 메뉴의 "도성 지우기" = 캐릭터가 안에 있거나 가까이 있는 성벽과 그 안의 궁, 마을 지우기. 고른 땅과 벤 나무는 돌아오지 않는다
    public partial class FormTerrain2
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const double CITY_STEP_MS = 8.0;            // 자리를 찾는 데 프레임마다 쓰는 시간 (ms)
        private const int CITY_WAIT_MS = 6000;              // 둘레의 땅이 올라오기를 기다리는 시간 (ms). 월드의 끝에서는 올라오지 않는 곳이 있다
        private const float CITY_ARRIVE = 200.0f;           // 먼 자리에 이만큼 다가가면 이어서 한다 (m)
        private const float CITY_MARGIN = 45.0f;            // 성벽의 줄 밖으로 쓰는 땅의 폭 (m). 성문 밖의 길과 터의 비탈까지이다
        private const float CITY_REMOVE_REACH = 150.0f;     // 밖에서 지울 수 있는, 성벽까지의 거리 (m)
        private const float CITY_BEACON = 300.0f;           // 먼 자리를 알리는 줄의 높이 (m)

        /// <summary>도성을 만드는 차례</summary>
        private enum CityStage
        {
            None,           // 하지 않음
            Reading,        // 길과 물, 땅을 읽는 중
            Searching,      // 둘레에서 자리를 찾는 중
            Scouting,       // 먼 곳을 훑는 중
            Traveling,      // 캐릭터가 먼 자리로 가기를 기다리는 중
            Wall,           // 성벽과 성문
            Clearing,       // 나무와 바위 치우기
            Palace,         // 궁과 길
            Village         // 마을
        }

        // ── 멤버변수 ─────────────────────────────────────────────────
        private CityMaker _cityMaker;                                       // 도성 계획
        private CityScout _cityScout;                                       // 먼 자리 찾기
        private CityStage _cityStage;                                       // 지금 하는 일
        private bool _cityToggleRequested;                                  // 만들기나 멈추기 요청 (캐릭터 자리가 필요하므로 Update 에서 처리)
        private bool _cityRemoveRequested;                                  // 지우기 요청
        private bool _isCityFar;                                            // 먼 자리를 이미 찾아보았는가
        private double _cityX, _cityY;                                      // 찾기 시작한 자리, 또는 갈 자리 (월드)
        private int _cityTick;                                              // 읽기 시작한 때 (Environment.TickCount)
        private string _cityResult;                                         // 지은 것을 알리는 글
        private readonly List<Piece> _cityPieces = new List<Piece>();       // 짠 조각 (재사용)
        private readonly List<RampartDraft> _cityDrafts = new List<RampartDraft>();     // 이은 성벽 (재사용)
        private readonly Queue<GroundRect> _cityClearings = new Queue<GroundRect>();    // 나무와 바위를 치울 자리

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>도성 도구를 준비한다. 궁과 성벽의 도구를 만든 뒤에 부른다.</summary>
        private void InitCity()
        {
            _cityMaker = new CityMaker(_structures, _palaceGround, _palaceSiteFinder, site =>
            {
                string problem = _palaceMaker.Build(site, _cityPieces) ?? _palaceYardPlanner.FindConflict(_cityPieces);
                _cityPieces.Clear();
                return problem;
            }, _rampartPlanner, GetRampartBlock, _buildingPlacer, _piecePlacer);
            _cityScout = new CityScout(_terrainStreamer);
        }

        private bool IsCityRunning()
        {
            return _cityStage != CityStage.None;
        }

        /// <summary>도성을 만들도록 요청한다. 만드는 중이면 멈춘다. (메뉴)</summary>
        private void RequestCity()
        {
            _cityToggleRequested = _cityMaker != null;
        }

        /// <summary>캐릭터가 있는 도성을 지우도록 요청한다. (메뉴)</summary>
        private void RequestCityRemoval()
        {
            _cityRemoveRequested = _cityMaker != null;
        }

        /// <summary>그만둔다. 이미 지은 것은 남는다</summary>
        private void StopCity()
        {
            if (!IsCityRunning()) return;
            _cityStage = CityStage.None;
            _cityMaker.Stop();
            _cityScout.Stop();
            _cityDrafts.Clear();
            _cityClearings.Clear();
            _isPalaceToolUsed = true;       // 다음 프레임에 길과 물의 그림을 버린다 (ReleasePalaceTool)
        }

        /// <summary>까닭을 알리고 그만둔다.</summary>
        private void EndCity(string text)
        {
            StopCity();
            _hudGroup.SetText("culled", text);
        }

        /// <summary>요청을 처리하고, 만드는 중이면 이어서 한다. 매 프레임 부른다.</summary>
        private void UpdateCity(Camera camera)
        {
            Vertex3f pivot = camera.PivotPosition;
            if (_cityRemoveRequested)
            {
                _cityRemoveRequested = false;
                RemoveCity(pivot);
                return;
            }
            if (_cityToggleRequested)
            {
                _cityToggleRequested = false;
                if (IsCityRunning())
                {
                    EndCity("도성: 멈춤. 지은 것은 도성 지우기로 지운다");
                    return;
                }
                StopFarms();
                StopWorldBridges();
                StopWorldVillages();
                _villageMaker.Stop();
                _isCityFar = false;
                StartCityReading(pivot);
            }

            switch (_cityStage)
            {
                case CityStage.Reading:
                    UpdateCityReading();
                    break;
                case CityStage.Searching:
                    UpdateCitySearching(pivot);
                    break;
                case CityStage.Scouting:
                    UpdateCityScouting();
                    break;
                case CityStage.Traveling:
                    UpdateCityTraveling(pivot);
                    break;
                case CityStage.Wall:
                case CityStage.Clearing:
                case CityStage.Palace:
                case CityStage.Village:
                    UpdateCityBuilding(camera);
                    break;
            }
        }

        // ── 자리 찾기 ────────────────────────────────────────────────

        private void StartCityReading(Vertex3f pivot)
        {
            _cityX = pivot.x;
            _cityY = pivot.y;
            _cityTick = Environment.TickCount;
            _cityStage = CityStage.Reading;
        }

        /// <summary>길과 물, 둘레의 땅이 올라오기를 기다린다.</summary>
        private void UpdateCityReading()
        {
            _hudGroup.SetText("culled", "도성: 길과 물을 읽는 중");
            bool isReady = _palaceGround.Prepare(_cityX, _cityY, CityMaker.REACH);
            bool isLate = unchecked(Environment.TickCount - _cityTick) > CITY_WAIT_MS;
            if (!isReady || (!isLate && !IsCityGroundLoaded(_cityX, _cityY, CityMaker.REACH, CityMaker.REACH))) return;
            _cityMaker.Begin(_cityX, _cityY);
            _cityStage = CityStage.Searching;
        }

        private void UpdateCitySearching(Vertex3f pivot)
        {
            _cityMaker.Search(CITY_STEP_MS);
            _hudGroup.SetText("culled", $"도성: {_cityMaker.Progress}");
            if (_cityMaker.IsSearching) return;

            if (_cityMaker.Plan != null)
            {
                _cityStage = CityStage.Wall;
                return;
            }
            if (_isCityFar || !_cityScout.Start(pivot.x, pivot.y))
            {
                EndCity("도성: 여기에는 좋은 자리가 없음. 더 넓고 완만한 곳에서 다시 누른다");
                return;
            }
            _isCityFar = true;
            _cityStage = CityStage.Scouting;
        }

        private void UpdateCityScouting()
        {
            _hudGroup.SetText("culled", "도성: 둘레에 자리가 없어 먼 곳을 훑는 중");
            if (_cityScout.IsRunning) return;
            if (!_cityScout.TryGetResult(out _cityX, out _cityY))
            {
                EndCity("도성: 6 km 안에 좋은 자리가 없음");
                return;
            }
            _cityStage = CityStage.Traveling;
        }

        /// <summary>갈 곳의 방위와 거리를 알린다. 다가가면 그 둘레에서 다시 찾는다</summary>
        private void UpdateCityTraveling(Vertex3f pivot)
        {
            double dx = _cityX - pivot.x, dy = _cityY - pivot.y, distance = Math.Sqrt(dx * dx + dy * dy);
            if (distance < CITY_ARRIVE)
            {
                StartCityReading(pivot);
                return;
            }
            float x = (float)_cityX, y = (float)_cityY, z = _terrainStreamer.SampleTileHeight(x, y) ?? pivot.z;
            _padLines.Add(new MarkerLine { From = new Vertex3f(x, y, z), To = new Vertex3f(x, y, z + CITY_BEACON), Color = PAD_COLOR_RESTORE });
            _hudGroup.SetText("culled", $"도성: {GetCompassName(Math.Atan2(dy, dx) * 180.0 / Math.PI)}쪽 {distance / 1000.0:F1} km 에 좋은 땅이 있음 (노란 줄). 그리로 가면 저절로 짓는다 (= 키로 빨라짐, 메뉴의 도성 만들기 = 그만두기)");
        }

        // ── 짓기 ─────────────────────────────────────────────────────

        /// <summary>성벽, 치우기, 궁, 마을의 차례로 짓는다. 땅이 올라와 있지 않으면 기다린다</summary>
        private void UpdateCityBuilding(Camera camera)
        {
            CityPlan plan = _cityMaker.Plan;
            if (!IsCityGroundLoaded(plan.Area.CenterX, plan.Area.CenterY, plan.Area.ReachX + CITY_MARGIN, plan.Area.ReachY + CITY_MARGIN))
            {
                _hudGroup.SetText("culled", $"{plan.Size.Name}: {DescribeCityWay(plan, camera.PivotPosition)}. 땅을 불러오는 중. 멀어졌으면 가까이 간다");
                return;
            }

            if (_cityStage == CityStage.Wall)
            {
                _hudGroup.SetText("culled", $"{plan.Size.Name}: {DescribeCityWay(plan, camera.PivotPosition)}에 성벽 {plan.WallLength:F0} m 쌓는 중");
                string problem = BuildCityWall(plan);
                if (problem != null) EndCity($"도성: 성벽을 쌓을 수 없음. {problem}");
                else _cityStage = CityStage.Clearing;
                return;
            }
            if (_cityStage == CityStage.Clearing)
            {
                // 한 번에 다 베면 화면이 멈칫하므로 프레임마다 한 자리씩 한다
                _hudGroup.SetText("culled", $"{plan.Size.Name}: 나무와 바위를 치우는 중 (남은 자리 {_cityClearings.Count})");
                if (_cityClearings.Count > 0) _terrainStreamer.NearTreeStreamer?.FellInside(_cityClearings.Dequeue());
                else _cityStage = CityStage.Palace;
                return;
            }
            if (_cityStage == CityStage.Palace)
            {
                string problem = TryBuildPalace(plan.Palace, out string result);
                if (problem != null)
                {
                    EndCity($"도성: 궁을 지을 수 없음. {problem}. 성벽은 남는다 (도성 지우기)");
                    return;
                }
                List<Road> streets = new List<Road>();
                _cityMaker.PlanStreets(streets);
                string unsaved = _roads.Replace(null, streets.ToArray());
                if (unsaved != null) Console.WriteLine($"[City] 길을 저장하지 못함: {unsaved}");
                _cityResult = $"{plan.Size.Name} 완성. 성벽 {plan.WallLength:F0} m, 성문 3곳, {result}";
                if (_cityMaker.StartVillage(_blueprints.All, Environment.TickCount)) _cityStage = CityStage.Village;
                else EndCity($"{_cityResult}. 살림집 도면이 없어 마을은 짓지 않음");
                return;
            }

            VillageMaker village = _cityMaker.Village;
            village.Step(VILLAGE_STEP_MS);
            if (village.IsRunning)
            {
                _hudGroup.SetText("culled", $"{plan.Size.Name}: 마을을 짓는 중 {village.PlacedCount} / {village.TargetCount}");
                return;
            }
            int planted = _terrainStreamer.NearTreeStreamer?.PlantGenerated(village.Trees) ?? 0;
            string where = DescribeCityWay(plan, camera.PivotPosition);
            EndCity($"{_cityResult}, 살림집 {village.PlacedCount}채, 마을 나무 {planted}그루. {where}에 있음");
            StartFarms(camera);     // 성 안팎의 빈 땅에 논밭 (FormTerrain2.Farm.cs)
        }

        /// <summary>성문의 터를 고르고, 고른 땅에 맞춰 성벽을 이은 뒤 성벽과 성문을 놓는다. 놓지 못했으면 그 까닭</summary>
        private string BuildCityWall(CityPlan plan)
        {
            List<PalaceYardPlan> gates = plan.CreateGatePlans();
            List<TerrainPad> pads = new List<TerrainPad>();
            List<float> grounds = new List<float>();
            foreach (PalaceYardPlan gate in gates)
            {
                string blocked = MeasureGatePad(gate, out TerrainPad pad);
                if (blocked != null) return blocked;
                pads.Add(pad);
                grounds.Add(pad.Height);
            }
            foreach (TerrainPad pad in pads) if (!TryApplyPad(pad)) return "지형을 읽는 중";

            string problem = _cityMaker.WallBuilder.Build(plan, grounds, _cityDrafts, out _);
            if (problem != null) return problem;

            List<Piece> pieces = new List<Piece>();
            for (int i = 0; i < gates.Count; i++)
            {
                problem = _palaceYardPlanner.Build(gates[i], grounds[i], _cityPieces) ?? _palaceYardPlanner.FindConflict(_cityPieces);
                if (problem != null) return problem;
                pieces.AddRange(_cityPieces);
            }
            foreach (Piece piece in pieces) _structures.Add(piece);
            _cityPieces.Clear();

            // 성벽과 성문의 자리, 앞마을의 나무와 바위를 치운다
            _cityClearings.Clear();
            foreach (RampartDraft draft in _cityDrafts)
            {
                _rampartPlanner.CollectCover(draft, _rampartCover);
                foreach (GroundRect rect in _rampartCover) _cityClearings.Enqueue(rect);
            }
            for (int i = 0; i < gates.Count; i++)
                _cityClearings.Enqueue(new GroundRect { X = pads[i].X, Y = pads[i].Y, Cos = (float)Math.Cos(gates[i].Yaw), Sin = (float)Math.Sin(gates[i].Yaw), HalfX = pads[i].HalfX, HalfY = pads[i].HalfY });
            _rampartPlanner.CollectWildRocks(new List<GroundRect>(_cityClearings), _rampartPieces);
            foreach (Piece rock in _rampartPieces) _structures.RemoveWild(rock);
            _rampartPieces.Clear();
            _cityClearings.Enqueue(plan.GetTownRect());

            _ramparts.Store.Replace(null, _cityDrafts[_cityDrafts.Count - 1].Result);
            string failure = CommitRamparts();
            if (failure != null) Console.WriteLine($"[City] 성벽을 저장하지 못함: {failure}");
            _cityDrafts.Clear();
            return null;
        }

        /// <summary>가운데에서 reachX, reachY 까지의 정밀한 땅과 구조물이 모두 올라와 있는가</summary>
        private bool IsCityGroundLoaded(double centerX, double centerY, float reachX, float reachY)
        {
            _terrainStreamer.GetZoneCoord((float)centerX - reachX, (float)centerY - reachY, out int x0, out int y0);
            _terrainStreamer.GetZoneCoord((float)centerX + reachX, (float)centerY + reachY, out int x1, out int y1);
            float size = _structures.ZoneSize;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                    if (!_structureStreamer.IsLoaded(x, y) || !_terrainStreamer.SampleZoneHeight((x + 0.5f) * size, (y + 0.5f) * size).HasValue) return false;
            return true;
        }

        private static string DescribeCityWay(CityPlan plan, Vertex3f pivot)
        {
            double dx = plan.Area.CenterX - pivot.x, dy = plan.Area.CenterY - pivot.y;
            return plan.Area.Contains(pivot.x, pivot.y) ? "이곳" : $"{GetCompassName(Math.Atan2(dy, dx) * 180.0 / Math.PI)}쪽 {Math.Sqrt(dx * dx + dy * dy):F0} m";
        }

        // ── 지우기 ───────────────────────────────────────────────────

        /// <summary>캐릭터가 안에 있거나 가장 가까운 닫힌 성벽과, 그 안의 궁과 마을을 지운다.</summary>
        private void RemoveCity(Vertex3f pivot)
        {
            Rampart target = null;
            float nearest = CITY_REMOVE_REACH;
            foreach (Rampart rampart in _ramparts.Store.Ramparts)
            {
                if (!rampart.IsClosed || rampart.Profile.Grade != RampartProfile.CAPITAL_GRADE) continue;     // 마을의 성벽은 도성이 아니다
                CityArea candidate = CityArea.Of(rampart);
                float distance = candidate.Contains(pivot.x, pivot.y) ? -1.0f : candidate.GetWallDistance(pivot.x, pivot.y);
                if (distance >= nearest) continue;
                nearest = distance;
                target = rampart;
            }
            if (target == null)
            {
                _hudGroup.SetText("culled", "도성: 지울 도성이 없음. 도성 안에서 누른다 (한 바퀴 닫힌 성벽만 지운다)");
                return;
            }
            CityArea area = CityArea.Of(target);
            if (!IsCityGroundLoaded(area.CenterX, area.CenterY, area.ReachX + CITY_MARGIN, area.ReachY + CITY_MARGIN))
            {
                _hudGroup.SetText("culled", "도성: 아직 다 불러오지 않음. 도성의 가운데로 가서 다시 누른다");
                return;
            }

            StopCity();
            StopFarms();
            StopWorldBridges();
            StopWorldVillages();
            _villageMaker.Stop();
            EndRampart();
            List<Building> buildings = new List<Building>();
            area.Collect(_structures, _cityPieces, buildings);
            foreach (Piece piece in _cityPieces) _structures.Remove(piece);
            foreach (Building building in buildings) _structures.RemoveBuilding(building);
            string text = $"도성 지움. 조각 {_cityPieces.Count}개, 집 {buildings.Count}채. 고른 땅은 남는다";
            _cityPieces.Clear();

            _ramparts.Store.Remove(target);
            string failure = CommitRamparts();
            Func<int, int, bool> isInside = (x, y) =>
            {
                double size = _structures.ZoneSize, centerX = (x + 0.5) * size, centerY = (y + 0.5) * size;
                return area.Contains(centerX, centerY) || area.GetWallDistance(centerX, centerY) < size * 0.5;
            };
            _terrainStreamer.NearTreeStreamer?.RemoveGenerated(isInside);
            _farms.Remove(isInside);
            _roads.RemoveWhere(road => road.Origin == RoadOrigin.City && IsCityRoad(road, area), out string roadFailure);
            failure = failure ?? roadFailure;
            _hudGroup.SetText("culled", failure == null ? text : $"{text}. 저장하지 못함: {failure}");
        }

        /// <summary>그 도성의 길인가. 가운데가 성벽 안이거나 성문 밖 가까이에 있다</summary>
        private static bool IsCityRoad(Road road, CityArea area)
        {
            RoadSegment middle = road.Segments[road.Segments.Count / 2];
            return area.Contains(middle.X0, middle.Y0) || area.GetWallDistance(middle.X0, middle.Y0) < CITY_MARGIN;
        }

        /// <summary>백그라운드의 일을 멈춘다. 지형의 파일을 닫기 전에 부른다</summary>
        private void DisposeCity()
        {
            _cityScout?.Stop();
            _cityScout = null;
            _cityMaker = null;
            _cityStage = CityStage.None;
        }
    }
}
