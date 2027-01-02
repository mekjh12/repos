using Common;
using Common.Abstractions;
using KoreaVillage;
using Landscape;
using OpenGL;
using Structures;
using System;
using System.Collections.Generic;

namespace csgl3d
{
    // 다리 놓기의 폼 쪽 연결. 물가를 찾고 조각을 정하는 일은 KoreaVillage/Bridge 의 BridgePlanner 가 한다
    // 핫바 2 바닥과 다리에서 징검다리나 섶다리를 고르고, 강가에 서서 건널 쪽을 보고 왼쪽 클릭. 보는 쪽의 저쪽 물가까지 맞춰 놓인다
    //   나루터는 같은 방법으로 놓는다. 배를 댈 수 있는 곳까지 널판길이 나가고, 끝에 나룻배를 함께 댄다
    //   Shift + 클릭 = 겨눈 다리 지우기. Delete 로 다리의 조각을 겨눠도 이어진 다리를 통째로 지운다
    //   하늘색 줄 = 놓일 다리, 빨강 = 놓을 수 없음, 노랑 = 지울 다리
    // 메뉴의 "다리 놓기" = 월드에서 길이 강을 건너는 곳마다 저절로 놓는다 (WorldBridgeMaker). "다리 지우기" 는 저절로 놓은 것만 지운다
    //   다리를 놓을 수 없는 곳과 강가 마을에는 나루터와 나룻배를 놓는다
    public partial class FormTerrain2
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const float BRIDGE_PROBLEM_LENGTH = 12.0f;      // 놓을 수 없을 때 건널 쪽을 보이는 줄의 길이 (m)

        // ── 멤버변수 ─────────────────────────────────────────────────
        private BridgePlanner _bridgePlanner;                               // 다리 짜기
        private WorldBridgeMaker _worldBridges;                             // 월드의 길에 다리 놓기
        private bool _worldBridgeToggleRequested;                           // 메뉴에서 놓기나 멈추기를 눌렀는가
        private readonly List<Piece> _bridgePieces = new List<Piece>();     // 겨눈 다리의 조각 (재사용)

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>월드의 길에 다리를 놓도록 요청한다. 놓거나 지우는 중이면 멈춘다. (메뉴)</summary>
        private void RequestWorldBridges()
        {
            _worldBridgeToggleRequested = _worldBridges != null;
        }

        /// <summary>월드의 길에 저절로 놓은 다리를 모두 지우기 시작한다. 손으로 놓은 다리는 남는다. (메뉴)</summary>
        private void StartWorldBridgeRemoval()
        {
            if (_worldBridges == null || IsWorldBusy()) return;
            if (_rowedBoat != null) ReleaseOar();
            _worldBridges.StartRemoval(_boats.Store);
        }

        /// <summary>다리 놓기 요청을 처리하고, 하는 중이면 이어서 한다. 진행은 HUD 의 "village" 줄에 보인다.</summary>
        private void UpdateWorldBridges(Camera camera)
        {
            bool isRequested = _worldBridgeToggleRequested;
            _worldBridgeToggleRequested = false;
            if (isRequested && _worldBridges.IsRunning) _worldBridges.Stop();
            else if (isRequested)
            {
                if (IsWorldBusy()) return;
                if (_river?.Map == null)
                {
                    _hudGroup.SetText("culled", _river != null && _river.IsLoading ? "길의 다리: 강의 지도를 만드는 중. 잠시 뒤에 다시 누른다" : "길의 다리: 강의 지도가 없음");
                    return;
                }
                if (!_worldBridges.Start(_river.Map, _boats.Store, _ramparts, camera.PivotPosition.x, camera.PivotPosition.y))
                {
                    _hudGroup.SetText("culled", "길의 다리: near_elev.pack 이나 mid_feature.pack 이 없음");
                    return;
                }
            }
            else if (!_worldBridges.IsRunning) return;

            _worldBridges.Update();
            string title = _worldBridges.IsRemoving ? "다리와 나루터 지우기" : "다리와 나루터 놓기";
            string state = $"{_worldBridges.DoneCount} / {_worldBridges.TotalCount}, " + (_worldBridges.IsRemoving ? $"조각 {_worldBridges.RemovedCount}개, 배 {_worldBridges.BoatCount}척"
                : $"징검다리 {_worldBridges.StoneCount}, 섶다리 {_worldBridges.BrushCount}, 나루터 {_worldBridges.LandingCount}, 배 {_worldBridges.BoatCount}, 이미 있음 {_worldBridges.KnownCount}, 놓지 못함 {_worldBridges.FailedCount}");
            if (_worldBridges.IsRunning)
            {
                _hudGroup.SetText("village", $"{title} {state}  (메뉴의 다리 놓기 = 멈추기)");
                return;
            }
            _hudGroup.SetText("village", "");
            string result = $"{title}: {(_worldBridges.DoneCount < _worldBridges.TotalCount ? "멈춤" : "다 함")}. {state}";
            _hudGroup.SetText("culled", result);
            Console.WriteLine($"[Bridge] {result}");
        }

        /// <summary>마을이나 논밭을 만드는 중인가. 함께 하면 서로의 존 파일을 덮어쓸 수 있다. 그렇다면 안내한다.</summary>
        private bool IsWorldBusy()
        {
            if (!_worldVillages.IsRunning && !_villageMaker.IsRunning && !_farmMaker.IsRunning && !_innPlacer.IsRunning && !IsCityRunning()) return false;
            _hudGroup.SetText("culled", "길의 다리: 마을과 논밭을 다 만든 뒤에 할 수 있다");
            return true;
        }

        /// <summary>다리 놓기를 멈춘다. 마을을 놓거나 지우기 전에 부른다.</summary>
        private void StopWorldBridges()
        {
            if (_worldBridges == null || !_worldBridges.IsRunning) return;
            _worldBridges.Stop();
            _hudGroup.SetText("village", "");
        }

        /// <summary>핫바에서 고른 다리의 종류. 다리가 아니면 null.</summary>
        private BridgeKind? GetSelectedBridgeKind()
        {
            int itemId = GetSelectedItem();
            if (itemId == ITEM_LANDING) return BridgeKind.Landing;
            return itemId >= ITEM_BRIDGE && itemId < ITEM_BRIDGE + BRIDGE_LABELS.Length ? (BridgeKind)(itemId - ITEM_BRIDGE) : (BridgeKind?)null;
        }

        /// <summary>놓일 다리를 보여 주고 놓기 요청을 처리한다.</summary>
        private void UpdateBridgePlacing(Camera camera, BridgeKind kind, bool isRequested)
        {
            Vertex3f pivot = GetAimOrigin(camera);
            GetHorizontalForward(camera, out float dirX, out float dirY);
            _bridgePlanner.Map = _river?.Map;
            bool isReady = _bridgePlanner.TryPlan(kind, pivot.x, pivot.y, dirX, dirY, out BridgePlan plan, out string problem);
            if (isReady && !IsBridgeLoaded(plan))
            {
                isReady = false;
                problem = "건너편을 불러오는 중";
            }

            if (plan != null)
            {
                Vertex3f color = isReady ? PREVIEW_COLOR_SNAP : ERASE_COLOR;
                AddBridgeLines(plan.Pieces, color);
                if (plan.HasDock) AddBoatLines(new Boat(BoatKind.Ferry, plan.DockX, plan.DockY, _river?.GetLevel(plan.DockX, plan.DockY) ?? pivot.z, plan.DockYaw), color);
            }
            else AddBridgeProblemLine(pivot, dirX, dirY);
            if (!isRequested) return;

            if (!isReady)
            {
                _hudGroup.SetText("culled", $"{BridgePlan.GetName(kind)}: 놓을 수 없음. {problem}");
                return;
            }
            foreach (Piece piece in plan.Pieces) _structures.Add(piece);
            string boat = kind == BridgeKind.Landing ? ", " + DockBoat(plan) : "";
            _hudGroup.SetText("culled", $"{BridgePlan.GetName(kind)} 놓음. 길이 {plan.Length:F0} m, 조각 {plan.Pieces.Count}개{boat} (Shift + 클릭 = 지우기)");
        }

        /// <summary>나루터의 끝에 배를 댄다. 놓은 나루터 뒤에 부른다</summary>
        /// <returns>HUD 에 덧붙일 말</returns>
        private string DockBoat(BridgePlan plan)
        {
            if (!plan.HasDock) return "물이 얕아 배는 대지 않음";

            Boat boat = _boats.Plan(BoatKind.Ferry, plan.DockX, plan.DockY, plan.DockYaw, out string problem);
            if (problem != null) return $"배는 대지 않음 ({problem})";

            _boats.Store.Add(boat);
            string failure = _boats.Store.Save();
            return failure == null ? "배를 댐" : $"배를 댐. 저장하지 못함: {failure}";
        }

        /// <summary>Shift 를 누르고 있을 때: 지울 다리를 보여 주고 지우기 요청을 처리한다.</summary>
        private void UpdateBridgeRemoving(Camera camera, bool isRequested)
        {
            Piece target = _piecePicker.Pick(GetAimOrigin(camera), camera.Forward, ERASE_DISTANCE, out _);
            _bridgePlanner.CollectBridge(target, _bridgePieces);
            if (!isRequested)
            {
                AddBridgeLines(_bridgePieces, PAD_COLOR_RESTORE);
                return;
            }
            if (_bridgePieces.Count == 0) _hudGroup.SetText("culled", "지울 다리가 없음. 다리를 화면 가운데로 겨눠야 한다");
            else RemoveBridge(target);
        }

        /// <summary>조각 하나에서 이어진 다리를 모두 지운다.</summary>
        private void RemoveBridge(Piece start)
        {
            _bridgePlanner.CollectBridge(start, _bridgePieces);
            foreach (Piece piece in _bridgePieces) _structures.Remove(piece);
            _hudGroup.SetText("culled", $"{BridgePlan.GetName(BridgePlan.GetKind(start.Kind))} 지움 (조각 {_bridgePieces.Count}개)");
            _bridgePieces.Clear();
        }

        /// <summary>다리가 걸치는 존을 모두 읽었는가. 읽지 않은 존에 놓으면 파일의 것을 덮어쓴다.</summary>
        private bool IsBridgeLoaded(BridgePlan plan)
        {
            foreach (Piece piece in plan.Pieces)
                if (!_structureStreamer.IsLoaded(piece.ZoneX, piece.ZoneY)) return false;
            return true;
        }

        /// <summary>디딤돌과 상판의 윗면을 네모 줄로 보인다. 섶다리의 다리는 세로줄로 보인다.</summary>
        private void AddBridgeLines(IReadOnlyList<Piece> pieces, Vertex3f color)
        {
            foreach (Piece piece in pieces)
            {
                float x = piece.ZoneX * (float)Constants.TERRAIN_ZONE_SIZE + piece.LocalX, y = piece.ZoneY * (float)Constants.TERRAIN_ZONE_SIZE + piece.LocalY;
                float cos = (float)Math.Cos(piece.Yaw), sin = (float)Math.Sin(piece.Yaw), halfX = piece.Width * 0.5f, halfY = piece.Depth * 0.5f;
                if (piece.Kind == KoreaPieces.BridgeLeg || piece.Kind == KoreaPieces.LandingPile)
                {
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float px = x - sin * halfY * side, py = y + cos * halfY * side;
                        _padLines.Add(new MarkerLine { From = new Vertex3f(px, py, piece.BottomZ), To = new Vertex3f(px, py, piece.TopZ), Color = color });
                    }
                    continue;
                }

                Vertex3f previous = new Vertex3f();
                for (int i = 0; i <= 4; i++)
                {
                    float u = i % 4 == 1 || i % 4 == 2 ? halfX : -halfX, v = i % 4 >= 2 ? halfY : -halfY;
                    Vertex3f point = new Vertex3f(x + cos * u - sin * v, y + sin * u + cos * v, piece.TopZ + PAD_LINE_RAISE);
                    if (i > 0) _padLines.Add(new MarkerLine { From = previous, To = point, Color = color });
                    previous = point;
                }
            }
        }

        /// <summary>놓을 수 없을 때, 건널 쪽을 땅 위의 빨간 줄로 보인다.</summary>
        private void AddBridgeProblemLine(Vertex3f pivot, float dirX, float dirY)
        {
            Vertex3f previous = new Vertex3f();
            for (float t = 1.0f; t <= BRIDGE_PROBLEM_LENGTH; t += 1.0f)
            {
                float x = pivot.x + dirX * t, y = pivot.y + dirY * t;
                Vertex3f point = new Vertex3f(x, y, (_terrainStreamer.SampleZoneHeight(x, y) ?? pivot.z - ACTOR_CAMERA_HEIGHT) + PAD_LINE_RAISE);
                if (t > 1.0f) _padLines.Add(new MarkerLine { From = previous, To = point, Color = ERASE_COLOR });
                previous = point;
            }
        }
    }
}
