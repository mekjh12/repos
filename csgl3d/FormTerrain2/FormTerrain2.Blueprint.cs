using Common;
using Common.Abstractions;
using KoreaVillage;
using OpenGL;
using System;
using System.IO;
using System.Windows.Forms;
using Structures;

namespace csgl3d
{
    // 도면과 건물의 폼 쪽 연결. 모으기, 저장, 놓는 규칙은 Structures 프로젝트에 있다.
    // 저장: 부재로 지은 집을 화면 가운데로 겨누고 ` 키 (숫자 1 의 왼쪽, BLUEPRINT_SAVE_KEY). 맞닿은 부재를 따라가 한 채를 도면으로 저장하고, 지은 집은 그 자리에서 건물로 바꾼다 (담장과 대문은 뺀다)
    // 고르기: 핫바의 "집" 칸 (0 키). 위에 펼쳐지는 세부 칸에서 숫자로 고른다 (- = 다음 쪽)
    // 놓기: 왼쪽 클릭. Ctrl + 휠 = 방향 돌리기. 하늘색 = 놓을 수 있음, 빨강 = 놓을 수 없음 (비탈이 심하거나 겹침). Shift 를 누른 채 클릭 = 터를 닦고 놓기 (FormTerrain2.Pad.cs)
    // 마을: 메뉴(Tab)의 단추로 만들고 지운다. 만드는 중에 다시 누르면 멈춘다. 성격(반촌, 농촌 ...)도 메뉴에서 바꾼다
    // 월드 마을: 메뉴의 단추로 월드 곳곳에 놓는다. 놓는 중에 누르면 멈추고, 다시 누르면 이어서 놓는다
    // 건물의 저장, 지우기, 풀기는 낱개 조각과 함께 FormTerrain2.Structure.cs 가 맡는다
    public partial class FormTerrain2
    {
        private const Keys BLUEPRINT_SAVE_KEY = Keys.Oemtilde;   // 겨눈 집을 도면으로 저장하는 키. 바꾸면 아래 이름도 바꾼다
        private const string BLUEPRINT_SAVE_KEY_NAME = "` (1 왼쪽)";     // 안내 글에 쓰는 그 키의 이름
        private const float BLUEPRINT_PICK_DISTANCE = 20.0f;     // 도면으로 저장할 집을 찾는 거리 (캐릭터 머리에서, m)
        private const float BUILDING_PLACE_GAP = 2.0f;           // 캐릭터와 놓을 건물 사이의 거리 (m)

        private const double VILLAGE_STEP_MS = 4.0;              // 마을을 만드는 데 프레임마다 쓰는 시간 (ms)

        private BlueprintCatalog _blueprints;                    // 저장한 도면
        private BlueprintCollector _blueprintCollector;          // 놓인 조각에서 집 한 채 모으기
        private BuildingPlacer _buildingPlacer;                  // 건물의 높이와 놓을 수 있는지 정하기
        private int _blueprintIndex;                             // 고른 도면 (_blueprints.All 의 번호)
        private bool _blueprintSaveRequested;                    // 도면 저장 요청 (카메라가 필요하므로 Update 에서 처리)
        private Building _buildingPreview;                       // 놓일 건물 미리보기 (null = 도면을 고르지 않았거나 지형 높이가 없음)
        private bool _canPlaceBuilding;                          // 미리보기 자리에 놓을 수 있는가
        private VillageMaker _villageMaker;                      // 마을 만들기
        private int _villageCharacterIndex = -1;                 // 만들 마을의 성격 (VillageCharacter.All 의 번호. -1 = 땅을 보고 정한다)
        private WorldVillageMaker _worldVillages;                // 월드 곳곳에 마을 놓기
        private bool _worldVillageToggleRequested;               // 월드에 마을 놓기나 멈추기 요청 (캐릭터 자리가 필요하므로 Update 에서 처리)
        private bool _villageToggleRequested;                    // 마을 만들기나 멈추기 요청 (캐릭터 자리가 필요하므로 Update 에서 처리)
        private int _villageTreeCount;                           // 이번에 만든 마을에 심은 나무의 수

        /// <summary>도면을 읽는다. InitStructures 에서 저장소를 만든 뒤, 스트리머를 만들기 전에 부른다.</summary>
        private void InitBlueprints()
        {
            _blueprints = new BlueprintCatalog(Path.Combine(StrRes.PROJECT_PATH, "Res", "Structure", "Blueprints"));
            _blueprintCollector = new BlueprintCollector(_structures);
        }

        /// <summary>겨눈 집을 도면으로 저장하도록 요청한다. (BLUEPRINT_SAVE_KEY)</summary>
        private void RequestBlueprintSave()
        {
            _blueprintSaveRequested = true;
        }

        /// <summary>캐릭터 둘레에 마을 하나를 만들도록 요청한다. 만드는 중이면 멈춘다. (메뉴)</summary>
        private void RequestVillage()
        {
            _villageToggleRequested = _villageMaker != null;
        }

        /// <summary>만들 마을의 성격을 바꾼다 (땅을 보고 정함 -> 반촌 -> ... ). (메뉴)</summary>
        private void CycleVillageCharacter()
        {
            _villageCharacterIndex = _villageCharacterIndex + 1 < VillageCharacter.All.Count ? _villageCharacterIndex + 1 : -1;
            _hudGroup.SetText("culled", $"만들 마을: {(_villageCharacterIndex < 0 ? "땅을 보고 정함" : VillageCharacter.All[_villageCharacterIndex].Name)}");
        }

        /// <summary>둘레에서 자동으로 놓은 집과 울타리, 살림, 나무, 논밭을 지운다. (메뉴)</summary>
        private void RemoveVillages()
        {
            if (_villageMaker == null) return;

            StopCity();
            StopWorldVillages();
            StopWorldBridges();
            StopFarms();
            StopInns();
            _farms.Remove(_structureStreamer.IsLoaded);     // 가운데가 둘레에 있는 논밭
            _terrainStreamer.NearTreeStreamer?.RemoveGenerated(_structureStreamer.IsLoaded);    // 집을 지우는 존의 마을 나무만 지운다
            _hudGroup.SetText("culled", $"마을: 자동으로 놓은 집 {_villageMaker.RemoveAll()}채와 울타리, 살림, 나무를 지움 (둘레에 건물 {_structures.BuildingCount}채). 멀리 남은 집은 메뉴의 월드 마을 지우기로 지운다");
        }

        /// <summary>월드 곳곳에 마을을 놓도록 요청한다. 놓는 중이면 멈춘다. (메뉴)</summary>
        private void RequestWorldVillages()
        {
            _worldVillageToggleRequested = _worldVillages != null;
        }

        /// <summary>놓을 도면을 고른다. 핫바의 도면 칸이나 그 세부 칸을 골랐을 때 부른다.</summary>
        /// <param name="index">도면 (_blueprints.All 의 번호)</param>
        private void SelectBlueprint(int index)
        {
            if (_blueprints == null || _blueprints.All.Count == 0)
            {
                _hudGroup.SetText("culled", $"저장한 도면이 없음. 지은 집을 겨누고 {BLUEPRINT_SAVE_KEY_NAME} 키");
                return;
            }

            _blueprintIndex = Math.Max(0, Math.Min(index, _blueprints.All.Count - 1));
            Blueprint blueprint = _blueprints.All[_blueprintIndex];
            _hudGroup.SetText("culled", $"{DescribeBlueprint(blueprint)}  [{_blueprintIndex + 1}/{_blueprints.All.Count}]");
        }

        /// <summary>도면 저장 요청을 처리한다.</summary>
        private void UpdateBlueprintSaving(Camera camera)
        {
            if (!_blueprintSaveRequested) return;
            _blueprintSaveRequested = false;

            Piece target = _piecePicker.Pick(GetAimOrigin(camera), camera.Forward, BLUEPRINT_PICK_DISTANCE, out Building building);
            if (target == null)
            {
                _hudGroup.SetText("culled", building == null ? "도면으로 저장할 집이 없음. 집을 화면 가운데로 겨눠야 한다"
                    : $"이미 도면으로 놓은 건물임 ({building.Blueprint.Name})");
                return;
            }
            if (!_blueprintCollector.TryCollect(target, out Blueprint collected, out string problem))
            {
                _hudGroup.SetText("culled", $"도면으로 만들 수 없음: {problem}");
                return;
            }

            // 이미 있는 도면은 이름을 묻지 않는다
            if (_blueprints.FindSame(collected) != null) SaveBlueprint(collected, null);
            else BeginInvoke(new Action(() => AskBlueprintName(collected)));     // 창은 이번 프레임이 끝난 뒤에 띄운다
        }

        /// <summary>새 도면의 이름을 물어 저장한다. 취소하면 저장하지 않는다.</summary>
        private void AskBlueprintName(Blueprint collected)
        {
            using (BlueprintNameDialog dialog = new BlueprintNameDialog(_blueprints.NextName, BlueprintCatalog.MAX_NAME_LENGTH))
            {
                if (dialog.ShowDialog(this) == DialogResult.OK) SaveBlueprint(collected, dialog.BlueprintName);
                else _hudGroup.SetText("culled", "도면을 저장하지 않음");
            }
        }

        /// <summary>도면을 저장하고 지은 집을 건물로 바꾼다.</summary>
        private void SaveBlueprint(Blueprint collected, string name)
        {
            Blueprint saved = _blueprints.Save(collected, name, out bool isNew);
            if (saved == null)
            {
                _hudGroup.SetText("culled", "도면 파일을 쓰지 못함 (콘솔 참고)");
                return;
            }
            _blueprintCollector.ReplaceWithBuilding(saved);
            _blueprintIndex = _blueprints.IndexOf(saved);
            RefreshBlueprintSlot();
            _hudGroup.SetText("culled", $"{(isNew ? "도면 저장" : "이미 있는 도면")}: {DescribeBlueprint(saved)}. 지은 집을 건물로 바꿈 (Shift + Delete = 풀기)");
        }

        /// <summary>놓일 건물 미리보기를 갱신하고 놓기 요청을 처리한다. 핫바에서 도면을 골랐을 때만 부른다.</summary>
        private void UpdateBuildingPlacing(Camera camera, bool isPlaceRequested)
        {
            if (_blueprints.All.Count == 0)
            {
                if (isPlaceRequested) SelectBlueprint(_blueprintIndex);   // 저장하는 방법을 알려 준다
                return;
            }

            // 건물이 어느 방향이든 캐릭터에 닿지 않게, 감싸는 원의 반지름만큼 더 앞에 둔다
            Blueprint blueprint = _blueprints.All[_blueprintIndex];
            GetHorizontalForward(camera, out float dirX, out float dirY);
            Vertex3f pivot = GetAimOrigin(camera);
            float distance = BUILDING_PLACE_GAP + blueprint.Radius;
            float yaw = _structureYawDegree * (float)Math.PI / 180.0f;

            float x = pivot.x + dirX * distance, y = pivot.y + dirY * distance;

            if ((ModifierKeys & Keys.Shift) != 0)
            {
                UpdateBuildingOnPad(blueprint, x, y, yaw, isPlaceRequested);   // 터를 닦고 놓는다 (FormTerrain2.Pad.cs)
                return;
            }

            _canPlaceBuilding = _buildingPlacer.TryCreate(blueprint, x, y, yaw, out _buildingPreview, out string problem);
            if (_canPlaceBuilding && !_structureStreamer.IsLoaded(_buildingPreview.ZoneX, _buildingPreview.ZoneY))
            {
                _canPlaceBuilding = false;   // 읽지 않은 존에 놓으면 나중에 읽은 것을 올릴 수 없다
                problem = "구조물을 읽는 중";
            }
            if (!isPlaceRequested) return;

            if (!_canPlaceBuilding)
            {
                string hint = CanPlaceOnPad(blueprint, x, y, yaw) ? " (Shift + 클릭 = 터를 닦고 놓기)" : "";
                _hudGroup.SetText("culled", $"{blueprint.Name}: 놓을 수 없음. {problem}{hint}");
                return;
            }
            _structures.AddBuilding(_buildingPreview);
            _hudGroup.SetText("culled", $"{blueprint.Name} 놓음 (둘레에 건물 {_structures.BuildingCount}채)");
        }

        /// <summary>마을 만들기 요청을 처리하고, 만드는 중이면 조금 더 놓는다.</summary>
        private void UpdateVillage(Camera camera)
        {
            if (_villageToggleRequested)
            {
                _villageToggleRequested = false;
                _villageTreeCount = 0;
                if (_villageMaker.IsRunning)
                {
                    _villageMaker.Stop();
                    ShowVillageResult("멈춤");
                    return;
                }

                StopCity();
                StopFarms();
                StopWorldBridges();
                StopWorldVillages();   // 두 가지를 함께 하면 같은 자리에 겹쳐 놓을 수 있다
                Vertex3f pivot = camera.PivotPosition;
                VillageCharacter character = _villageCharacterIndex < 0 ? null : VillageCharacter.All[_villageCharacterIndex];
                if (!_villageMaker.Start(_blueprints.All, pivot.x, pivot.y, character, Environment.TickCount))
                    _hudGroup.SetText("culled", "마을: 살림집 도면이 없음");
            }
            if (!_villageMaker.IsRunning) return;

            _villageMaker.Step(VILLAGE_STEP_MS);
            if (_villageMaker.IsRunning) _hudGroup.SetText("culled", _villageMaker.Character == null ? "마을: 길과 물을 읽는 중"
                : $"{_villageMaker.Character.Name} 만드는 중 {_villageMaker.PlacedCount} / {_villageMaker.TargetCount}");
            else
            {
                _villageTreeCount = _terrainStreamer.NearTreeStreamer?.PlantGenerated(_villageMaker.Trees) ?? 0;     // 나무는 집을 다 놓은 뒤에 심는다
                ShowVillageResult(_villageMaker.PlacedCount < _villageMaker.TargetCount ? "놓을 자리가 모자람" : "다 놓음");
                StartFarms(camera);     // 새 마을의 논밭 (FormTerrain2.Farm.cs)
            }
        }

        /// <summary>월드에 마을 놓기 요청을 처리하고, 하는 중이면 이어서 한다. 진행은 HUD 의 "village" 줄에 보인다.</summary>
        private void UpdateWorldVillages(Camera camera)
        {
            Vertex3f pivot = camera.PivotPosition;
            bool wasRunning = _worldVillages.IsRunning;
            if (_worldVillageToggleRequested)
            {
                _worldVillageToggleRequested = false;
                StopCity();
                StopFarms();
                StopWorldBridges();
                _villageMaker.Stop();
                if (wasRunning) _worldVillages.Stop();
                else if (!_worldVillages.Start(_blueprints.All, pivot.x, pivot.y))
                {
                    _hudGroup.SetText("culled", "월드 마을: near_elev.pack 이나 살림집 도면이 없음");
                    return;
                }
            }
            else if (!wasRunning) return;

            _worldVillages.Update(pivot.x, pivot.y);
            string state = $"{_worldVillages.DoneCount} / {_worldVillages.TotalCount}, "
                + (_worldVillages.IsRemoving ? $"지운 집 {_worldVillages.HouseCount}채" : $"마을 {_worldVillages.VillageCount}곳, 집 {_worldVillages.HouseCount}채, 나무 {_worldVillages.TreeCount}그루");
            string title = _worldVillages.IsRemoving ? "월드 마을 지우기" : "월드 마을 놓기";
            if (_worldVillages.IsRunning)
            {
                _hudGroup.SetText("village", $"{title} {state}  (메뉴의 월드 마을 = 멈추기)");
                return;
            }
            _hudGroup.SetText("village", "");
            _hudGroup.SetText("culled", $"{title}: {(_worldVillages.DoneCount < _worldVillages.TotalCount ? "멈춤" : "다 함")}. {state}");
            if (!_worldVillages.IsRemoving && _worldVillages.DoneCount >= _worldVillages.TotalCount) StartFarms(camera);     // 새 마을의 논밭 (FormTerrain2.Farm.cs)
        }

        /// <summary>월드 마을을 멈추고 진행 줄을 지운다.</summary>
        private void StopWorldVillages()
        {
            _worldVillages.Stop();
            _hudGroup.SetText("village", "");
        }

        /// <summary>월드에서 자동으로 놓은 것을 모두 지우기 시작한다.</summary>
        private void StartWorldVillageRemoval()
        {
            if (_worldVillages == null) return;

            StopCity();
            _villageMaker.Stop();
            StopFarms();
            StopWorldBridges();
            _farms.Remove(null);
            _worldVillages.StartRemoval();
        }

        private void ShowVillageResult(string state)
        {
            _hudGroup.SetText("culled", $"{_villageMaker.Character?.Name ?? "마을"}: {state}. 살림집 {_villageMaker.PlacedCount} / {_villageMaker.TargetCount}채, 나무 {_villageTreeCount}그루 (둘레에 건물 {_structures.BuildingCount}채)");
        }

        private void DisposeBlueprints()
        {
            _villageMaker = null;
            _blueprints = null;
            _blueprintCollector = null;
            _buildingPlacer = null;
            _buildingPreview = null;
        }

        private static string DescribeBlueprint(Blueprint blueprint)
        {
            return $"{blueprint.Name} (부재 {blueprint.Pieces.Count}개, {blueprint.Width:F1} x {blueprint.Depth:F1}m)";
        }

        /// <summary>카메라가 보는 쪽의 수평 방향. 똑바로 내려다보면 방향을 정할 수 없으므로 x 축을 쓴다. 수평 길이를 돌려준다.</summary>
        private static float GetHorizontalForward(Camera camera, out float dirX, out float dirY)
        {
            Vertex3f forward = camera.Forward;
            float length = (float)Math.Sqrt(forward.x * forward.x + forward.y * forward.y);
            dirX = length > 1.0e-3f ? forward.x / length : 1.0f;
            dirY = length > 1.0e-3f ? forward.y / length : 0.0f;
            return length;
        }
    }
}