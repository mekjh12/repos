using Common;
using Common.Abstractions;
using KoreaVillage;
using Landscape;
using OpenGL;
using System;
using System.IO;
using System.Windows.Forms;
using Structures;
using Terrain;
using Terrain.Edit;
using Terrain.Streamer;
using ZetaExt;

namespace csgl3d
{
    // 구조물의 폼 쪽 연결. 저장과 놓는 규칙, 충돌은 Structures 프로젝트에 있고, 여기서는 놓기와 지우기 요청, HUD, GL 상태만 맡는다.
    // 핫바에서 기와집 부재를 고르면 카메라가 보는 쪽 앞에 놓일 자리가 테두리로 보인다. (FormTerrain2.Ui.cs)
    // 하늘색 = 옆 조각에 붙은 자리(스냅), 초록 = 붙지 않은 자리
    // 왼쪽 마우스 = 놓기, Ctrl + 휠 = 방향 돌리기 (그냥 휠은 줌), Shift 를 누르고 있으면 붙지 않는다
    // Shift 를 누른 채 기단을 기존 기단에 겹치면 그 위에 쌓는다. 조금씩 밀어 쌓으면 계단이 된다 (한 장 0.3 m, 캐릭터는 0.4 m 까지 올라선다)
    // 기단은 아래를 보면 지금 층에, 수평이나 위를 보면 벽 위(위층)에 놓인다
    // 짓는 순서: 기단 -> 기둥 -> 벽, 창호문 -> 마루 -> 지붕. 지붕은 기둥이나 벽 위에만 얹힌다
    // 미리보기가 빨간 자리에는 놓을 수 없다 (같은 부재가 이미 있거나 건물과 겹침)
    // 지우기: Delete 를 누르고 있으면 화면 가운데로 겨눈 조각이나 건물이 빨갛게 보이고, 떼면 지워진다. 빈 곳을 보고 떼면 아무것도 지우지 않는다
    // 풀기: Shift + Delete. 겨눈 건물이 노랗게 보이고, 떼면 낱개 조각으로 풀린다
    // 땅 고르기는 FormTerrain2.Pad.cs 에 있다. 도면을 고르고 Shift 를 누른 채 놓으면 터를 닦고 놓는다
    // 바위: 핫바에서 고르고 놓는다. Ctrl + 휠 = 크기, Ctrl + Shift + 휠 = 방향. 저절로 난 바위도 Delete 로 지울 수 있고, 지운 것은 다시 나지 않는다
    // 절벽: 가파른 땅 앞에 돌기둥과 촛대바위의 메시를 덮는다 (CliffRenderer). 튀어나오는 정도는 테마의 crags, 저절로 생기는 경사는 cragSlope 이다. 턱에 올라설 수 있다
    //   만든 메시는 Cache/Cliff 에 남겨 다음에는 읽기만 한다. 손으로 세우는 절벽은 FormTerrain2.Cliff.cs 에 있다
    // 놓거나 지운 것은 저절로 저장되고, 다음에 켜면 다시 나온다 (Saves\{지형 이름}\structures)
    // 집을 통째로 저장하고 놓기는 FormTerrain2.Blueprint.cs 에 있다
    // 가까운 건물은 그림자를 드리운다 (STRUCTURE_SHADOW_CASCADE_COUNT). 메뉴의 그림자 = 모두, 개발자 키 Ctrl + M = 구조물의 그림자만
    // 문 여닫기는 FormTerrain2.Door.cs 에 있다
    // 강의 수면은 디퍼드 뒤, 연기 앞에 그린다 (RenderRiver). 수면의 높이는 처음 켤 때 지형에서 구해 Cache/River 에 남긴다. 메뉴의 강 = 켜기/끄기
    // 굴뚝의 연기는 디퍼드 뒤에 화면 위로 덮는다 (RenderSmoke). 메뉴의 연기 = 켜기/끄기
    // 캐릭터는 윗면을 밟고 높은 옆면에 막힌다. 던진 물체는 아직 통과한다.
    public partial class FormTerrain2
    {
        private const float STRUCTURE_PLACE_DISTANCE = 2.5f;     // 캐릭터에서 놓을 자리 중심까지의 수평 거리 (m)
        private const float ROOF_PLACE_DISTANCE = 3.5f;          // 지붕은 커서 중심을 더 멀리 둔다 (m)
        private const float CHARACTER_STEP_HEIGHT = 0.4f;        // 캐릭터가 걸어서 올라설 수 있는 턱 높이 (m)
        private const float ERASE_DISTANCE = 8.0f;               // 지울 조각을 찾는 거리 (캐릭터 머리에서, m)
        private const int STRUCTURE_YAW_STEP = 15;               // 휠 한 칸에 돌리는 각도 (도)
        private const int ROCK_SCALE_STEP = 10;                  // 휠 한 칸에 바꾸는 바위의 크기 (%)
        private const float ROCK_PLACE_GAP = 1.2f;               // 캐릭터와 놓을 바위의 가장자리 사이의 거리 (m)
        private const int WHEEL_NOTCH = 120;                     // 휠 한 칸의 Delta
        private const float STRUCTURE_AIM_RAISE = 0.5f;          // 겨눈 높이에 더하는 값 (m). 살짝 내려다볼 때(약 7도)부터 천장이 되게 한다

        private const int STRUCTURE_SHADOW_CASCADE_COUNT = 4;    // 구조물이 그림자를 드리우는 캐스케이드 수. 4 = 카메라에서 1 km 까지 (ShadowManager.SPLITS)
        private const int STRUCTURE_SHADOW_LOD_BIAS = 1;         // 그림자는 화면의 LOD 보다 이만큼 단순한 메시로 그린다
        private const float STRUCTURE_SHADOW_REACH = 100.0f;     // 캐스케이드의 끝에서 이만큼 더 먼 구조물까지 그림자를 그린다 (m). 해가 낮으면 먼 집의 그림자가 안으로 들어온다
        private static readonly string[] STRUCTURE_SHADOW_PROBE = { "Shadow_S0", "Shadow_S1", "Shadow_S2", "Shadow_S3" };    // 캐스케이드마다의 측정 이름 (F7)

        private static readonly Vertex3f PREVIEW_COLOR_FREE = new Vertex3f(0.15f, 1.0f, 0.3f);    // 미리보기 색: 붙지 않은 자리
        private static readonly Vertex3f PREVIEW_COLOR_SNAP = new Vertex3f(0.1f, 0.75f, 1.0f);    // 미리보기 색: 옆 조각에 붙은 자리, 건물을 놓을 수 있는 자리
        private static readonly Vertex3f ERASE_COLOR = new Vertex3f(1.0f, 0.15f, 0.1f);           // 지울 조각과 건물의 색, 놓을 수 없는 자리의 색
        private static readonly Vertex3f SPLIT_COLOR = new Vertex3f(1.0f, 0.8f, 0.1f);            // 낱개로 풀 건물의 색

        private StructureStore _structures;                      // 캐릭터 둘레의 구조물
        private StructureStreamer _structureStreamer;            // 파일에서 읽고 저장하기
        private PiecePlacer _piecePlacer;                        // 놓을 높이 정하기
        private PiecePicker _piecePicker;                        // 겨눈 조각 찾기 (지우기)
        private StructureCollision _structureCollision;          // 캐릭터 충돌
        private PieceSnapper _pieceSnapper;                      // 옆 조각에 자리와 방향 맞추기
        private StructureRenderer _structureRenderer;            // 구조물 렌더러
        private StructureOccluders _structureOccluders;          // 카메라 둘레의 건물을 HiZ 에 그리는 것
        private ChimneySmoke _chimneySmoke;                      // 굴뚝의 연기
        private RiverRenderer _river;                            // 강의 수면
        private bool _isStructureShadowed = true;                // 구조물이 그림자를 드리우는가
        private bool _isStructureShadowCountRequested;           // 이번에 섀도맵에 그린 구조물의 수를 HUD 에 보여 줄 것인가
        private long _structureShadowTriangles;                  // 이번 프레임에 섀도맵에 그린 삼각형 수의 합 (요청이 있을 때만 센다)
        private bool _isStructureCountRequested;                 // 이번에 그린 구조물의 수를 HUD 에 보여 줄 것인가 (HiZ 확인용)
        private StructureGroundCover _structureGroundCover;      // 풀과 나무를 비울 자리
        private RockField _rocks;                                // 저절로 난 바위
        private CliffRenderer _cliffs;                           // 절벽의 돌기둥과 촛대바위
        private int _rockScalePercent = 100;                     // 놓을 바위의 크기 (%)
        private StructureGround _structureGround;                // 화면에 그려지는 땅. 먼 집을 거친 지형에 맞춘다
        private Piece _piecePreview;                             // 놓일 자리 미리보기 (null = 구조물을 고르지 않았거나 놓을 수 없음)
        private bool _isPieceSnapped;                            // 미리보기가 옆 조각에 붙은 자리인가
        private string _pieceConflict;                           // 미리보기 자리에 놓을 수 없는 까닭 (놓을 수 있으면 null)
        private int _structureYawDegree;                         // 놓을 방향 (도, 0 ~ 359, 위에서 볼 때 반시계 방향)
        private int _structureWheelDelta;                        // 아직 한 칸이 되지 않은 휠 Delta
        private bool _structurePlaceRequested;                   // 놓기 요청 (카메라가 필요하므로 Update 에서 처리)
        private bool _isErasing;                                 // Delete 를 누르고 있는가
        private bool _isSplitting;                               // Shift + Delete 로 시작했는가 (지우지 않고 낱개로 푼다)
        private bool _structureEraseRequested;                   // 지우기 요청 (Delete 를 뗐다)
        private Piece _erasePiece;                               // 지금 겨눈, 지울 조각 (없으면 null)
        private Building _eraseBuilding;                         // 지금 겨눈, 지우거나 풀 건물 (없으면 null)

        /// <summary>Init3d 에서 지형 스트리머를 만든 뒤에 부른다 (GL 컨텍스트 필요).</summary>
        private void InitStructures()
        {
            // 존이 없으면 거친 높이로 넘어가는 SampleHeight 대신, 1 m 간격 높이만 주는 SampleZoneHeight 를 쓴다
            Func<float, float, float?> zoneHeight = (x, y) => _terrainStreamer.SampleZoneHeight(x, y);
            _structures = new StructureStore(Constants.TERRAIN_ZONE_SIZE);
            InitBlueprints();   // 도면이 있어야 저장된 건물을 읽을 수 있다 (FormTerrain2.Blueprint.cs)
            _structureStreamer = new StructureStreamer(_structures,
                GetSaveFolder("structures"),
                Path.Combine(ProjectFolder.Terrain, _world.Name, "Tiles", "near_elev.pack"), _blueprints);
            _structureCollision = new StructureCollision(_structures);
            _structureSight = new StructureSight(_structures);   // 카메라가 막히는 곳 (FormTerrain2.Camera.cs)
            _doors = new StructureDoors(_structures);   // 문 여닫기 (FormTerrain2.Door.cs)
            _piecePlacer = new PiecePlacer(_structures, zoneHeight);
            _piecePicker = new PiecePicker(_structures, zoneHeight);
            _pieceSnapper = new PieceSnapper(_structures, _piecePlacer);
            _bridgePlanner = new BridgePlanner(_structures, zoneHeight);    // 다리 놓기 (FormTerrain2.Bridge.cs)
            _palaceRoofPlanner = new PalaceRoofPlanner(_structures, _piecePlacer);   // 궁 지붕 얹기 (FormTerrain2.PalaceRoof.cs)
            _palaceInteriorPlanner = new PalaceInteriorPlanner(_structures);         // 전각 안 꾸미기 (FormTerrain2.PalaceInterior.cs)
            _palaceYardPlanner = new PalaceYardPlanner(_structures, _piecePlacer, _palaceRoofPlanner, zoneHeight);     // 회랑과 궁담 두르기 (FormTerrain2.PalaceYard.cs)
            _buildingPlacer = new BuildingPlacer(_structures, _piecePlacer);
            _villageMaker = new VillageMaker(_structures, _buildingPlacer, _piecePlacer, new VillageGround(_terrainStreamer, _structureStreamer.IsLoaded, IsAwayFromRampart));
            _structureGroundCover = new StructureGroundCover(_structures, new StructureYardGround(_structures));
            RiverBed riverBed = new RiverBed();
            InitRoadGround(riverBed);   // 강과 길에 맞춰 땅을 다듬는다 (FormTerrain2.Road.cs). 지도는 아래의 _river 가 넣는다
            InitFarms();   // 논밭 (FormTerrain2.Farm.cs). 월드 마을이 닦은 땅을 보므로 먼저 만든다
            InitRoads();   // 길 긋기 (FormTerrain2.Road.cs)
            InitPalace(zoneHeight);   // 궁 한 번에 짓기 (FormTerrain2.Palace.cs)
            _worldVillages = new WorldVillageMaker(_structures, _structureStreamer, _terrainStreamer);
            _worldBridges = new WorldBridgeMaker(_structures, _structureStreamer, _terrainStreamer);      // 길에 다리 놓기 (FormTerrain2.Bridge.cs)
            InitTrees();   // 나무 심기와 베기 (FormTerrain2.Tree.cs)
            _rocks = new RockField(_structures, _structureStreamer, _terrainStreamer, _structureGroundCover, _reservedLands) { Density = _theme.Ground.BoulderDensity, River = riverBed, Extra = new RoadSteps(_roads, KoreaPieces.TrailStep).Add };
            InitRoadside(riverBed);   // 길가의 장승, 서낭당, 돌담과 주막 (FormTerrain2.Roadside.cs)
            _rocks.Extra += _roadside.Add;
            _rocks.IsExtraReady = _roadside.Prepare;
            _rocks.ExtraVersion = _roadside.GetVersion;
            _terrainStreamer.NearZoneStreamer.GroundCover = _structureGroundCover;   // 마당과 고샅의 흙바닥
            _terrainRenderer.LandUse.Yards = new StructureFarYards(_structureStreamer, Constants.TERRAIN_ZONE_SIZE, store => new StructureYardGround(store));      // 먼 마을의 흙바닥
            _terrainRenderer.Plants.GroundCover = _structureGroundCover;   // 나무는 숲을 만든 뒤에 잇는다 (Start)
            _structureGround = new StructureGround(zoneHeight, (x, y) => _terrainStreamer.SampleTileHeight(x, y),
                (zoneX, zoneY) => _terrainStreamer.GetZoneBlendFactor(zoneX, zoneY), NearTerrainRenderer.OUTER_BLEND_WIDTH);
            _structureRenderer = new StructureRenderer(StrRes.PROJECT_PATH, _theme.FindGround(_theme.Ground.Boulder), new KoreaPieceBuilder()) { Streamer = _structureStreamer, Ground = _structureGround };
            _cliffs = new CliffRenderer(StrRes.PROJECT_PATH, _terrainStreamer, _structureGround, _structureRenderer,
                _structures, _structureStreamer, _structureGroundCover, _reservedLands,
                new CragStore(Path.Combine(GetSaveFolder(CRAG_SAVE_FOLDER), CRAG_SAVE_FILE)),
                Path.Combine(ProjectFolder.Terrain, _world.Name, "Tiles"), Path.Combine(ProjectFolder.CliffCache, _world.Name))
            { Strength = _theme.Ground.CragStrength, Steepness = (float)Math.Tan(_theme.Ground.CragSlope * Math.PI / 180.0) };
            InitRamparts(zoneHeight);   // 성벽 (FormTerrain2.Rampart.cs)
            InitCity();                 // 도성 한 번에 만들기 (FormTerrain2.City.cs)
            _chimneySmoke = new ChimneySmoke(StrRes.PROJECT_PATH, _structures, _structureStreamer, _structureGround) { Wind = _wind };
            _river = new RiverRenderer(StrRes.PROJECT_PATH, _terrainStreamer, _structureGround, riverBed, _structures, Path.Combine(ProjectFolder.Terrain, _world.Name, "Tiles"),
                Path.Combine(ProjectFolder.RiverCache, _world.Name + ".river"), Constants.TERRAIN_ZONE_SIZE)
            { Wind = _wind, IsReflected = IniFile.GetPrivateProfileString("river", "Reflection", "True") == "True" };
            InitBoats();       // 나룻배 (FormTerrain2.Boat.cs)
            InitFog();         // 안개 (FormTerrain2.Fog.cs)
            InitSunShade();    // 산과 구름의 그림자 (FormTerrain2.SunShade.cs)
            InitLivestock();   // 마을의 가축 (FormTerrain2.Npc.cs)
            _structureOccluders = new StructureOccluders(_structureRenderer, _structures);
            _hiZ.AttachRenderer(_structureOccluders);   // 지형 다음에 이어 그린다
            _glControl3.MouseWheelFilter = HandleStructureWheel;
        }

        /// <summary>캐릭터 둘레의 구조물을 읽고, 바뀐 것을 저장한다. 캐릭터를 움직이기 전에 매 프레임 부른다.</summary>
        private void StreamStructures(float worldX, float worldY)
        {
            _structureStreamer?.Update(worldX, worldY);
            using (new Probe("Update_Rock")) _rocks?.Update(worldX, worldY);
            using (new Probe("Update_Cliff")) _cliffs?.Update(worldX, worldY);
            using (new Probe("Update_River")) _river?.Update(worldX, worldY);
        }

        /// <summary>구조물 놓기를 요청한다. 실제로 놓는 일은 UpdateStructures 가 한다.</summary>
        private void RequestPlaceStructure()
        {
            _structurePlaceRequested = true;
        }

        /// <summary>Delete 를 누르면 지울 것을, Shift + Delete 를 누르면 풀 건물을 보여 주기 시작하고 true. 폼의 KeyDown 에서 부른다.</summary>
        private bool HandleStructureKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Delete) return false;

            // 처음 누를 때 정하고 뗄 때까지 바꾸지 않는다. Shift 를 먼저 떼어도 풀려던 건물이 지워지지 않는다
            if (!_isErasing) _isSplitting = (ModifierKeys & Keys.Shift) != 0;
            _isErasing = true;
            return true;
        }

        /// <summary>Delete 를 떼면 겨눈 것을 지우거나 풀도록 요청하고 true. 폼의 KeyUp 에서 부른다.</summary>
        private bool HandleStructureKeyUp(KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Delete) return false;

            _structureEraseRequested = _isErasing;
            return true;
        }

        /// <summary>
        /// 핫바에서 구조물이나 도면을 골랐고 Ctrl 을 누르고 있으면 휠로 놓을 방향을 돌리고(나무, 터, 논밭, 바위, 절벽이면 크기를 바꾸고) true (줌을 하지 않는다).
        /// 터와 논밭, 바위, 절벽의 방향은 Ctrl + Shift 를 누르고 돌린다. 집을 놓을 방향과 같은 값이다.
        /// 아니면 false (평소처럼 줌).
        /// </summary>
        private bool HandleStructureWheel(int delta)
        {
            if (_glControl3.IsUi2dMode || (GetSelectedPieceKind() == null && !IsBlueprintSelected() && !IsPadSelected() && !IsFarmSelected() && !IsPalaceRoofSelected() && !GetSelectedYardForm().HasValue && !IsPalaceSelected() && !IsRampartSelected() && !IsPalaceInteriorSelected() && !IsBoatSelected() && !GetSelectedRoadKind().HasValue && !IsRoadEditSelected() && !IsRoadLinkSelected()
                && !GetSelectedCragKind().HasValue && GetSelectedTreeSpecies() < 0)) return false;
            if ((ModifierKeys & Keys.Control) == 0) return false;

            // 한 칸(120)보다 잘게 오는 휠은 모았다가 한 칸이 되면 돌린다
            _structureWheelDelta += delta;
            int notches = _structureWheelDelta / WHEEL_NOTCH;
            if (notches == 0) return true;

            _structureWheelDelta -= notches * WHEEL_NOTCH;
            if (GetSelectedTreeSpecies() >= 0)
            {
                ChangeTreeScale(notches);
                return true;
            }
            if (IsPadSelected() && (ModifierKeys & Keys.Shift) == 0)
            {
                ChangePadSize(notches);
                return true;
            }
            if (IsFarmSelected() && (ModifierKeys & Keys.Shift) == 0)
            {
                ChangeFarmSize(notches);
                return true;
            }
            if (GetSelectedCragKind().HasValue && (ModifierKeys & Keys.Shift) == 0)
            {
                ChangeCragScale(notches);
                return true;
            }
            if (IsPalaceRoofSelected())
            {
                ChangePalaceRoofForm(notches);
                return true;
            }
            if (IsPalaceSelected())
            {
                TurnPalace(notches);
                return true;
            }
            if (IsPalaceInteriorSelected())
            {
                ChangePalaceInterior(notches);
                return true;
            }
            if (IsBoatSelected())
            {
                TurnBoat(notches);      // FormTerrain2.Boat.cs
                return true;
            }
            if (IsRoadEditSelected())
            {
                ChangeRoadEdit(notches, (ModifierKeys & Keys.Shift) != 0);      // FormTerrain2.Road.cs
                return true;
            }
            if (IsRoadLinkSelected())
            {
                ChangeRoadLinkKind(notches);      // FormTerrain2.RoadLink.cs
                return true;
            }
            if (GetSelectedRoadKind().HasValue)
            {
                ChangeRoadWidth(notches);      // FormTerrain2.Road.cs
                return true;
            }
            if (IsRampartSelected())
            {
                ChangeRampart(notches, (ModifierKeys & Keys.Shift) != 0);
                return true;
            }
            if (GetSelectedYardForm().HasValue)
            {
                ChangePalaceYardSize(notches, (ModifierKeys & Keys.Shift) != 0);
                return true;
            }
            if (GetSelectedPieceKind()?.IsRock == true && (ModifierKeys & Keys.Shift) == 0)
            {
                ChangeRockScale(notches);
                return true;
            }
            _structureYawDegree = ((_structureYawDegree + notches * STRUCTURE_YAW_STEP) % 360 + 360) % 360;
            _hudGroup.SetText("culled", $"놓을 방향 {_structureYawDegree}도");
            return true;
        }

        /// <summary>놓일 자리 미리보기를 갱신하고 놓기 요청을 처리한다. 캐릭터 위치(카메라 피봇)가 정해진 뒤에 매 프레임 부른다.</summary>
        private void UpdateStructures(Camera camera)
        {
            bool isPlaceRequested = _structurePlaceRequested;
            _structurePlaceRequested = false;
            _piecePreview = null;
            _pieceConflict = null;
            _isPieceSnapped = false;
            _buildingPreview = null;
            _treeMarker = null;
            _padLines.Clear();

            UpdateBlueprintSaving(camera);
            UpdateCity(camera);                  // FormTerrain2.City.cs
            UpdateVillage(camera);
            UpdateWorldVillages(camera);
            UpdateFarms(camera);
            ReleasePalaceTool();
            ReleaseRampartTool();                // FormTerrain2.Rampart.cs
            ReleaseRoadTool();                   // FormTerrain2.Road.cs
            _roadFarLayer?.Update();             // 먼 땅의 길
            UpdateRoadLinks(camera);             // FormTerrain2.RoadLink.cs
            UpdateRoadside(camera);              // FormTerrain2.Roadside.cs
            UpdateWorldBridges(camera);          // FormTerrain2.Bridge.cs
            UpdateCragPending();                 // FormTerrain2.Cliff.cs
            if (UpdateErasing(camera)) return;   // 지우는 동안에는 놓지 않는다

            if (IsBlueprintSelected())
            {
                UpdateBuildingPlacing(camera, isPlaceRequested);
                return;
            }

            if (IsPadSelected())
            {
                UpdatePadLeveling(camera, (ModifierKeys & Keys.Shift) != 0 ? PadMode.Restore : PadMode.Level, isPlaceRequested);
                return;
            }

            if (IsFarmSelected())
            {
                if ((ModifierKeys & Keys.Shift) != 0) UpdateFarmRemoving(camera, isPlaceRequested);   // FormTerrain2.Farm.cs
                else UpdateFarmPlacing(camera, isPlaceRequested);
                return;
            }

            CragKind? crag = GetSelectedCragKind();
            if (crag.HasValue)
            {
                if ((ModifierKeys & Keys.Shift) != 0) UpdateCragRemoving(camera, isPlaceRequested);
                else UpdateCragPlacing(camera, crag.Value, isPlaceRequested);
                return;
            }

            BridgeKind? bridge = GetSelectedBridgeKind();
            if (bridge.HasValue)
            {
                if ((ModifierKeys & Keys.Shift) != 0) UpdateBridgeRemoving(camera, isPlaceRequested);   // FormTerrain2.Bridge.cs
                else UpdateBridgePlacing(camera, bridge.Value, isPlaceRequested);
                return;
            }

            if (IsPalaceRoofSelected())
            {
                if ((ModifierKeys & Keys.Shift) != 0) UpdatePalaceRoofRemoving(camera, isPlaceRequested);   // FormTerrain2.PalaceRoof.cs
                else UpdatePalaceRoofPlacing(camera, isPlaceRequested);
                return;
            }

            if (IsPalaceSelected())
            {
                if ((ModifierKeys & Keys.Shift) != 0) UpdatePalaceRemoving(camera, isPlaceRequested);   // FormTerrain2.Palace.cs
                else UpdatePalacePlacing(camera, isPlaceRequested);
                return;
            }

            if (IsPalaceInteriorSelected())
            {
                UpdatePalaceInterior(camera, (ModifierKeys & Keys.Shift) != 0, isPlaceRequested);   // FormTerrain2.PalaceInterior.cs
                return;
            }

            if (IsBoatSelected())
            {
                if ((ModifierKeys & Keys.Shift) != 0) UpdateBoatRemoving(camera, isPlaceRequested);   // FormTerrain2.Boat.cs
                else UpdateBoatPlacing(camera, isPlaceRequested);
                return;
            }

            bool isSizing = (ModifierKeys & Keys.Control) != 0;      // Ctrl + Shift + 휠을 쓰는 중에는 지우기로 보지 않는다
            if (IsRampartSelected())
            {
                if ((ModifierKeys & Keys.Shift) != 0 && !isSizing) UpdateRampartRemoving(camera, isPlaceRequested);   // FormTerrain2.Rampart.cs
                else UpdateRampartPlacing(camera, isPlaceRequested);
                return;
            }

            RoadKind? road = GetSelectedRoadKind();
            if (road.HasValue)
            {
                if ((ModifierKeys & Keys.Shift) != 0 && !isSizing) UpdateRoadRemoving(camera, isPlaceRequested);   // FormTerrain2.Road.cs
                else UpdateRoadPlacing(camera, road.Value, isPlaceRequested);
                return;
            }

            if (IsRoadEditSelected())
            {
                if ((ModifierKeys & Keys.Shift) != 0 && !isSizing) UpdateRoadRestoring(camera, isPlaceRequested);   // FormTerrain2.Road.cs
                else UpdateRoadEditing(camera, GetSelectedItem() == ITEM_ROAD_CHANGE, isPlaceRequested);
                return;
            }

            if (IsRoadLinkSelected())
            {
                if ((ModifierKeys & Keys.Shift) != 0 && !isSizing) UpdateRoadLinkCanceling(isPlaceRequested);   // FormTerrain2.RoadLink.cs
                else UpdateRoadLinking(camera, isPlaceRequested);
                return;
            }

            PalaceYardForm? yard = GetSelectedYardForm();
            if (yard.HasValue)
            {
                if ((ModifierKeys & Keys.Shift) != 0 && !isSizing) UpdatePalaceYardRemoving(camera, isPlaceRequested);   // FormTerrain2.PalaceYard.cs
                else UpdatePalaceYardPlacing(camera, yard.Value, isPlaceRequested);
                return;
            }

            int species = GetSelectedTreeSpecies();
            if (species >= 0)
            {
                UpdateTreePlanting(camera, species, isPlaceRequested);
                return;
            }

            PieceKind kind = GetSelectedPieceKind();
            if (kind == null) return;

            if (kind.IsRock)
            {
                UpdateRockPlacing(camera, kind, isPlaceRequested);
                return;
            }

            float length = GetHorizontalForward(camera, out float dirX, out float dirY);
            Vertex3f pivot = GetAimOrigin(camera);   // 발에서 ACTOR_CAMERA_HEIGHT 위에 있다
            float distance = kind.Role == PieceRole.Roof ? ROOF_PLACE_DISTANCE : STRUCTURE_PLACE_DISTANCE;
            float x = pivot.x + dirX * distance;
            float y = pivot.y + dirY * distance;
            float yaw = _structureYawDegree * (float)Math.PI / 180.0f;

            // 놓을 자리에서 시선이 지나는 높이 (발 기준). 발보다 아래를 봐도 지금 층으로 본다
            float footZ = pivot.z - ACTOR_CAMERA_HEIGHT;
            float slope = length > 1.0e-3f ? camera.Forward.z / length : 0.0f;
            float aimHeight = Math.Max(0.0f, ACTOR_CAMERA_HEIGHT + slope * distance + STRUCTURE_AIM_RAISE);

            bool isFree = (ModifierKeys & Keys.Shift) != 0;   // 붙지 않고 놓기. 바닥은 겹치면 쌓는다
            _isPieceSnapped = !isFree
                && _pieceSnapper.TrySnap(kind, x, y, yaw, footZ, aimHeight, out _piecePreview);
            bool canPlace = _isPieceSnapped
                || _piecePlacer.TryCreate(kind, x, y, yaw, footZ, aimHeight, isFree, out _piecePreview);
            canPlace = canPlace && _structureStreamer.IsLoaded(_piecePreview.ZoneX, _piecePreview.ZoneY);   // 읽지 않은 존에 놓으면 파일의 것을 덮어쓴다
            if (canPlace) _pieceConflict = _piecePlacer.FindConflict(_piecePreview);
            if (!isPlaceRequested) return;

            if (_pieceConflict != null)
            {
                _hudGroup.SetText("culled", $"{kind.Name}: 놓을 수 없음. {_pieceConflict}");
                return;
            }
            if (!canPlace)
            {
                _hudGroup.SetText("culled", kind.Role == PieceRole.Roof || kind.IsCap
                    ? $"{kind.Name}: 기둥이나 벽 위를 겨눠야 한다"
                    : $"{kind.Name}: 지형 높이가 없어 놓을 수 없음");
                return;
            }

            _structures.Add(_piecePreview);
            _hudGroup.SetText("culled",
                $"{kind.Name} 놓음 (둘레에 {_structures.Count}개), 윗면 {_piecePreview.TopZ:F2}m{(_isPieceSnapped ? ", 붙임" : "")}");
        }

        /// <summary>놓을 바위의 크기를 휠 칸 수만큼 바꾼다.</summary>
        private void ChangeRockScale(int notches)
        {
            _rockScalePercent = Math.Max(PieceKind.ROCK_SCALE_MIN, Math.Min(PieceKind.ROCK_SCALE_MAX, _rockScalePercent + notches * ROCK_SCALE_STEP));
            _hudGroup.SetText("culled", $"놓을 바위의 크기 {_rockScalePercent}%  (Ctrl + Shift + 휠 = 방향)");
        }

        /// <summary>바위가 놓일 자리를 보여 주고 놓기 요청을 처리한다. 큰 바위일수록 캐릭터에서 멀리 놓는다.</summary>
        private void UpdateRockPlacing(Camera camera, PieceKind kind, bool isPlaceRequested)
        {
            GetHorizontalForward(camera, out float dirX, out float dirY);
            float distance = kind.Radius * _rockScalePercent * 0.01f + ROCK_PLACE_GAP;
            float x = GetAimOrigin(camera).x + dirX * distance, y = GetAimOrigin(camera).y + dirY * distance;
            string problem = null;
            if (!_piecePlacer.TryCreateRock(kind, x, y, _structureYawDegree * (float)Math.PI / 180.0f, _rockScalePercent, out Piece rock)) problem = "땅이 너무 가파름";
            else if (!_structureStreamer.IsLoaded(rock.ZoneX, rock.ZoneY)) problem = "아직 불러오는 중";
            else
            {
                _piecePreview = rock;
                _pieceConflict = problem = _piecePlacer.FindConflict(rock);
            }
            if (!isPlaceRequested) return;

            if (problem != null)
            {
                _hudGroup.SetText("culled", $"{kind.Name}: 놓을 수 없음. {problem}");
                return;
            }
            _structures.Add(rock);
            _hudGroup.SetText("culled", $"{kind.Name} 놓음 ({rock.Width:F1} x {rock.Depth:F1} m, 높이 {rock.Rise:F1} m)  Ctrl + 휠 = 크기, Delete = 지우기");
        }

        /// <summary>Delete 를 누르고 있으면 겨눈 것을 찾고, 뗐으면 지우거나 푼다. 지우는 중이면 true.</summary>
        private bool UpdateErasing(Camera camera)
        {
            bool isEraseRequested = _structureEraseRequested;
            _structureEraseRequested = false;
            _erasePiece = null;
            _eraseBuilding = null;

            if (_glControl3.IsUi2dMode || !_glControl3.ContainsFocus) _isErasing = false;   // 이때는 키를 떼도 알 수 없으므로 그만둔다
            if (!_isErasing) return false;

            // 눈이 아니라 캐릭터 머리(피봇)의 곁에서 시작한다. 카메라와 캐릭터 사이의 조각이 잡히지 않는다
            Piece target = _piecePicker.Pick(GetAimOrigin(camera), camera.Forward, ERASE_DISTANCE, out Building building);

            // 나무가 구조물보다 가까우면 나무를 벤다. 풀기(Shift)는 건물에만 쓴다
            TreePick tree = new TreePick();
            bool isTree = !_isSplitting && TryPickTree(camera, ERASE_DISTANCE, out tree);
            if (isTree)
            {
                target = null;
                building = null;
                if (!isEraseRequested) ShowTreeMarker(tree);
            }
            if (!isEraseRequested)
            {
                _erasePiece = _isSplitting ? null : target;
                _eraseBuilding = building;
                if (_erasePiece?.Kind.Role == PieceRole.Bridge && !_erasePiece.IsWild)     // 다리는 통째로 지워진다
                {
                    _bridgePlanner.CollectBridge(_erasePiece, _bridgePieces);
                    AddBridgeLines(_bridgePieces, ERASE_COLOR);
                }
                if (_erasePiece?.Kind.RoofForm == RoofForm.Band) ShowPalaceRoof(_erasePiece, ERASE_COLOR);      // 궁 지붕도 통째로 지워진다
                return true;
            }

            _isErasing = false;
            if (isTree)
            {
                FellTree(tree);
                return true;
            }
            if (building != null)
            {
                if (_isSplitting) _structures.SplitBuilding(building);
                else _structures.RemoveBuilding(building);
                _hudGroup.SetText("culled", _isSplitting
                    ? $"{building.Blueprint.Name} 건물을 부재 {building.Blueprint.Pieces.Count}개로 풀었음"
                    : $"{building.Blueprint.Name} 건물 지움 (둘레에 건물 {_structures.BuildingCount}채)");
            }
            else if (_isSplitting)
            {
                _hudGroup.SetText("culled", target == null ? "풀 건물이 없음" : $"{target.Kind.Name}: 이미 낱개임");
            }
            else if (target == null)
            {
                _hudGroup.SetText("culled", "지울 구조물이나 나무가 없음");
            }
            else if (target.Kind.Role == PieceRole.Bridge && !target.IsWild)
            {
                RemoveBridge(target);
            }
            else if (target.Kind.RoofForm == RoofForm.Band)
            {
                RemovePalaceRoof(target);
            }
            else
            {
                if (target.IsWild) _structures.RemoveWild(target);
                else _structures.Remove(target);
                _hudGroup.SetText("culled", target.IsWild ? $"{target.Kind.Name} 지움 (저절로 난 것)" : $"{target.Kind.Name} 지움 (둘레에 {_structures.Count}개)");
            }
            return true;
        }

        /// <summary>
        /// 캐릭터가 디딜 바닥의 높이: 지형과, 올라설 수 있는 구조물 윗면 중 높은 쪽. 지형 높이가 없으면 null.
        /// - 올라설 수 있는 높이는 발과 그 자리 지형 중 높은 쪽에서 `CHARACTER_STEP_HEIGHT` 까지이다
        /// > 발만 기준으로 하면 오르막을 빨리 달릴 때 발 높이가 지형보다 늦어서 낮은 턱에도 막힌다
        /// </summary>
        private float? SampleCharacterGround(float x, float y, float footZ)
        {
            float? terrain = _terrainStreamer.SampleHeight(x, y);
            if (!terrain.HasValue || _structureCollision == null) return terrain;

            float? support = _structureCollision.GetSupportHeight(x, y, Math.Max(footZ, terrain.Value) + CHARACTER_STEP_HEIGHT);
            float? ledge = _cliffs?.GetSupportHeight(x, y, Math.Max(footZ, terrain.Value) + CHARACTER_STEP_HEIGHT);     // 절벽에서 튀어나온 턱
            if (ledge.HasValue && (!support.HasValue || ledge.Value > support.Value)) support = ledge;
            float? walk = _ramparts?.GetSupportHeight(x, y, Math.Max(footZ, terrain.Value) + CHARACTER_STEP_HEIGHT);    // 성벽의 윗길과 계단
            if (walk.HasValue && (!support.HasValue || walk.Value > support.Value)) support = walk;
            float? deck = _boats?.GetSupportHeight(x, y, Math.Max(footZ, terrain.Value) + CHARACTER_STEP_HEIGHT);      // 나룻배의 바닥과 뱃전
            if (deck.HasValue && (!support.HasValue || deck.Value > support.Value)) support = deck;
            return support.HasValue && support.Value > terrain.Value ? support : terrain;
        }

        /// <summary>캐릭터를 올라설 수 없는 구조물 밖으로 민다. 부딪히지 않았으면 false.</summary>
        private bool ResolveCharacterStructures(float x, float y, float footZ, float height, float radius, out float resolvedX, out float resolvedY)
        {
            resolvedX = x;
            resolvedY = y;
            if (_structureCollision == null) return false;

            bool isHit = _structureCollision.ResolveCircle(x, y, footZ, height, radius, CHARACTER_STEP_HEIGHT, out resolvedX, out resolvedY);
            if (_ramparts != null) isHit |= _ramparts.ResolveCircle(resolvedX, resolvedY, footZ, radius, CHARACTER_STEP_HEIGHT, out resolvedX, out resolvedY);
            if (_boats != null) isHit |= _boats.ResolveCircle(resolvedX, resolvedY, footZ, height, radius, CHARACTER_STEP_HEIGHT, out resolvedX, out resolvedY);
            if (_cliffs == null) return isHit;
            return _cliffs.ResolveCircle(resolvedX, resolvedY, footZ, height, radius, CHARACTER_STEP_HEIGHT, out resolvedX, out resolvedY) || isHit;
        }

        /// <summary>구조물을 G-버퍼에 그린다. 지형 뒤에, G-버퍼가 바인딩된 상태로 부른다.</summary>
        private void RenderStructures(Camera camera)
        {
            if (_structures == null) return;
            if (_structures.Count == 0 && _rocks.Count == 0 && _theme.Ground.CragStrength <= 0.0f && _structures.BuildingCount == 0 && _structureStreamer.FarZoneCount == 0 && _ramparts.Shapes.Count == 0
                && _piecePreview == null && _buildingPreview == null && _treeMarker == null && _padLines.Count == 0
                && (_boats == null || _boats.Boats.Count == 0)) return;

            Gl.Enable(EnableCap.DepthTest);
            Gl.DepthFunc(DepthFunction.Less);
            Gl.DepthMask(true);
            Gl.ColorMask(true, true, true, true);
            Gl.Disable(EnableCap.StencilTest);
            Gl.Disable(EnableCap.Blend);
            Gl.PolygonMode(MaterialFace.FrontAndBack, _glControl3.PolygonMode);

            // 지형 깊이와 비교할 수 있게 같은 클립으로 투영한다. 근거리 지형 위의 것과 중거리 지형 위의 것이 다를 수 있다
            float baseNear = camera.NEAR;
            float baseFar = camera.FAR;
            camera.NEAR = camera.CloseNear;
            camera.FAR = Camera.CLOSE_FAR;
            Matrix4x4f vp = camera.VPMatrix;
            Vertex2f clipDepth = camera.ClipDepth;
            Matrix4x4f relativeView = camera.ViewMatrix;       // 카메라의 자리를 뺀 행렬 (가는 줄이 떨리지 않게)
            relativeView[3, 0] = relativeView[3, 1] = relativeView[3, 2] = 0.0f;
            Matrix4x4f relativeVp = camera.ProjectiveMatrix * relativeView;
            TerrainRenderer3.ApplyMidPassClip(camera);
            Matrix4x4f farVp = camera.VPMatrix;
            Vertex2f farClipDepth = camera.ClipDepth;
            camera.NEAR = baseNear;
            camera.FAR = baseFar;
            _ = camera.VPMatrix;   // 행렬 캐시를 원래 클립으로 되돌린다

            PrepareStructureView();
            using (new Probe("Cliff_Draw"))      // Render_Structure 안에 들어 있으므로 합계에 두 번 더해지지 않게 접두사를 달리한다
            {
                _cliffs.Render(vp, clipDepth, camera.Position);
            }
            using (new Probe("Rampart_Draw"))
            {
                _rampartRenderer.Render(vp, farVp, clipDepth, farClipDepth, camera.Position);
            }
            _structureRenderer.Marker = _treeMarker;
            _structureRenderer.Lines = _padLines;
            _structureRenderer.SetHiZ(_hiZ.Buffer.MipChain, _hiZ.Buffer.Levels);   // 이번 프레임에 만든 것 (UpdateFrame)
            Vertex3f previewColor = _isPieceSnapped ? PREVIEW_COLOR_SNAP : PREVIEW_COLOR_FREE;
            if (_pieceConflict != null) previewColor = ERASE_COLOR;
            if (_buildingPreview != null) previewColor = _canPlaceBuilding ? PREVIEW_COLOR_SNAP : ERASE_COLOR;
            _structureRenderer.Render(_structures, _piecePreview, _buildingPreview, previewColor,
                _erasePiece, _eraseBuilding, _isSplitting ? SPLIT_COLOR : ERASE_COLOR, vp, farVp, clipDepth, farClipDepth, camera.Position);
            RenderTethers(relativeVp, camera.Position);     // FormTerrain2.Npc.cs
            RenderBoats(relativeVp, camera.Position);       // FormTerrain2.Boat.cs

            Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);
            ShowStructureCount();
        }

        /// <summary>강에 비칠 풍경을 구해 둔다. 디퍼드 뒤, `RenderRiver` 앞에 부른다. 꺼져 있거나 물이 보이지 않으면 아무것도 하지 않는다.</summary>
        /// <param name="width">화면 너비 (픽셀)</param>
        /// <param name="height">화면 높이 (픽셀)</param>
        private void RenderRiverReflection(Camera camera, int width, int height)
        {
            _river?.RenderReflection(_antiAliasing.Target, camera.VPMatrix, camera.Position, _gbuffer.NormalTextureId, _gbuffer.DepthTextureId,
                _skyLutShader.LutTexture, _cloudRenderer?.GetView() ?? new CloudView(), width, height);
        }

        /// <summary>강의 수면을 그린다. 디퍼드로 그린 화면을 읽어 덮으므로 디퍼드 뒤, 연기 앞에 부른다.</summary>
        /// <param name="duration">이번 프레임 시간 (초)</param>
        /// <param name="width">화면 너비 (픽셀)</param>
        /// <param name="height">화면 높이 (픽셀)</param>
        private void RenderRiver(float duration, Camera camera, int width, int height)
        {
            _river?.Render(duration, camera.VPMatrix, camera.Position, _gbuffer.AlbedoTextureId, _gbuffer.NormalTextureId, _gbuffer.DepthTextureId,
                _skyLutShader.LutTexture, _skyLutShader.AirTexture, width, height);
        }

        /// <summary>굴뚝의 연기를 그린다. 디퍼드로 그린 화면 위에 덮으므로 디퍼드 뒤, 계단 줄이기(`_antiAliasing.End`) 앞에 부른다.</summary>
        /// <param name="duration">이번 프레임 시간 (초)</param>
        /// <param name="width">화면 너비 (픽셀)</param>
        /// <param name="height">화면 높이 (픽셀)</param>
        private void RenderSmoke(float duration, Camera camera, int width, int height)
        {
            _chimneySmoke?.Render(duration, camera.Position, camera.Forward, _gbuffer.DepthTextureId, _skyLutShader.AirTexture, width, height);
        }

        /// <summary>구조물을 그림자 캐스터로 등록한다. RegisterShadowCasters 에서 부른다.</summary>
        private void RegisterStructureShadowCaster()
        {
            _shadow.AddCaster((cam, ubo, lightView, lightProj, planes, cascadeIndex) =>
            {
                if (!_isStructureShadowed || _structureRenderer == null || cascadeIndex >= STRUCTURE_SHADOW_CASCADE_COUNT) return;

                using (new Probe(STRUCTURE_SHADOW_PROBE[cascadeIndex]))
                {
                    _cliffs?.RenderShadow(lightProj * lightView, cam.Position, _shadow.Cascades.Cascades[cascadeIndex].Far + STRUCTURE_SHADOW_REACH, STRUCTURE_SHADOW_LOD_BIAS);
                    _rampartRenderer?.RenderShadow(lightProj * lightView, cam.Position, _shadow.Cascades.Cascades[cascadeIndex].Far + STRUCTURE_SHADOW_REACH, STRUCTURE_SHADOW_LOD_BIAS);
                    _structureRenderer.RenderShadow(_structures, lightProj * lightView, cam.VPMatrix, cam.Position,
                        _shadow.Cascades.Cascades[cascadeIndex].Far + STRUCTURE_SHADOW_REACH, STRUCTURE_SHADOW_LOD_BIAS);
                }
                if (_isStructureShadowCountRequested) CountStructureShadow(cascadeIndex);
            });
        }

        /// <summary>방금 그린 캐스케이드의 삼각형을 더하고, 마지막 캐스케이드이면 합을 HUD 에 한 번 보여 준다.</summary>
        private void CountStructureShadow(int cascadeIndex)
        {
            if (cascadeIndex == 0) _structureShadowTriangles = 0;
            _structureRenderer.ReadDrawnCounts(out _, out long triangles);
            _structureShadowTriangles += triangles;
            if (cascadeIndex < Math.Min(STRUCTURE_SHADOW_CASCADE_COUNT, _shadow.Cascades.Count) - 1) return;

            _isStructureShadowCountRequested = false;
            _hudGroup.SetText("culled", $"구조물 그림자 ON: 캐스케이드 {cascadeIndex + 1}장에 삼각형 {_structureShadowTriangles:N0}개");
        }

        /// <summary>구조물의 그림자를 켜고 끈다. 켜면 다음에 그린 뒤 삼각형 수를 HUD 에 보여 준다. (개발자 키)</summary>
        private void ToggleStructureShadow()
        {
            _isStructureShadowed = !_isStructureShadowed;
            _isStructureShadowCountRequested = _isStructureShadowed;
            _shadow?.Invalidate();      // 먼 캐스케이드도 바로 다시 그린다. 삼각형도 모두 센다
            _hudGroup.SetText("culled", $"구조물 그림자 {(_isStructureShadowed ? "ON" : "OFF")}{(_shadow.Enabled ? "" : " (메뉴에서 모든 그림자가 꺼져 있음)")}");
        }

        /// <summary>요청이 있으면 방금 그린 구조물의 수를 HUD 에 한 번 보여 준다.</summary>
        private void ShowStructureCount()
        {
            if (!_isStructureCountRequested) return;

            _isStructureCountRequested = false;
            _structureRenderer.ReadDrawnCounts(out int pieces, out long triangles);
            _hudGroup.SetText("culled", $"구조물 HiZ 거르기 {(_structureRenderer.IsHiZCulled ? "ON" : "OFF")}: 조각 {pieces:N0}개, 삼각형 {triangles:N0}개");
        }

        /// <summary>화면에 그려지는 땅과 화면 크기를 구조물 렌더러에 알린다. HiZ 에 그리기 전과 화면에 그리기 전에 부른다.</summary>
        private void PrepareStructureView()
        {
            if (_structureRenderer == null) return;

            ZoneStreamer zones = _terrainStreamer.NearZoneStreamer;
            _structureGround.SetWindow(zones.CurrentZoneX, zones.CurrentZoneY, zones.PrevZoneX, zones.PrevZoneY,
                ZoneStreamer.RADIUS_NORMAL, Constants.TERRAIN_ZONE_SIZE, zones.WindowLerp);
            _structureRenderer.ViewHeight = _glControl3.Height;
        }

        /// <summary>가려진 구조물을 HiZ 로 거를지 켜고 끈다. 다음에 그린 뒤 그린 수를 HUD 에 보여 준다. (디버그 키)</summary>
        private void ToggleStructureHiZ()
        {
            _structureRenderer.IsHiZCulled = !_structureRenderer.IsHiZCulled;
            _isStructureCountRequested = true;
        }

        /// <summary>HiZ 에 구조물을 넣을지 켜고 끈다. 상태를 돌려준다. (디버그 키)</summary>
        private string ToggleStructureOccluders()
        {
            _structureOccluders.IsEnabled = !_structureOccluders.IsEnabled;
            return $"HiZ 에 구조물 {(_structureOccluders.IsEnabled ? $"넣음 ({_structureOccluders.Distance:F0} m 안)" : "뺌 (지형만)")}";
        }

        /// <summary>구조물 LOD 색 보기를 켜고 끈다. 상태를 돌려준다. (디버그 키)</summary>
        private string ToggleStructureLodColor()
        {
            _structureRenderer.IsLodColorShown = !_structureRenderer.IsLodColorShown;
            return $"구조물 LOD 색 {(_structureRenderer.IsLodColorShown ? "ON (0 초록, 1 노랑, 2 빨강, 3 보라, 기초 파랑)" : "OFF")}";
        }

        /// <summary>구조물 시차의 세기를 바꾼다 (2배 -> 끔 -> 1배 -> 2배). 상태를 돌려준다. (디버그 키)</summary>
        private string CycleStructureParallax()
        {
            _structureRenderer.Parallax = _structureRenderer.Parallax >= 2.0f ? 0.0f : _structureRenderer.Parallax + 1.0f;
            return $"구조물 시차 {(_structureRenderer.Parallax > 0.0f ? $"{_structureRenderer.Parallax:F0}배" : "끔")}";
        }

        /// <summary>구조물 LOD 를 강제한다 (자동 -> 0 -> 1 -> 2 -> 3 -> 자동). 상태를 돌려준다. (디버그 키)</summary>
        private string CycleStructureForcedLod()
        {
            int next = _structureRenderer.ForcedLod + 1;
            _structureRenderer.ForcedLod = next >= PieceMesher.LOD_COUNT ? -1 : next;
            return $"구조물 LOD {(_structureRenderer.ForcedLod < 0 ? "자동" : _structureRenderer.ForcedLod.ToString())}";
        }

        /// <summary>창을 닫을 때 부른다. 저장이 끝날 때까지 기다린다.</summary>
        private void DisposeStructures()
        {
            _worldVillages?.Dispose();   // 백그라운드에서 존 파일과 지형 파일을 읽으므로 가장 먼저 멈춘다
            _worldVillages = null;
            _worldBridges?.Dispose();
            _worldBridges = null;
            DisposeRoadLinks();
            DisposeCity();
            DisposeFarms();
            StopInns();
            _innPlacer = null;
            _roadside = null;
            _rocks?.Dispose();
            _rocks = null;
            _cliffs?.Dispose();
            _cliffs = null;
            _rampartRenderer?.Dispose();
            _rampartRenderer = null;
            _ramparts = null;
            _terrainStreamer?.NearTreeStreamer?.SaveEdits();
            _structureStreamer?.Dispose();
            _structureStreamer = null;
            DisposeFog();
            _river?.Dispose();
            _river = null;
            DisposeBoats();
            DisposeLivestock();
            _chimneySmoke?.Dispose();
            _chimneySmoke = null;
            _structureRenderer?.Dispose();
            _structureRenderer = null;
            DisposeBlueprints();
            _structures = null;
            _structureCollision = null;
            _structureSight = null;
            _doors = null;
            _piecePlacer = null;
            _piecePicker = null;
            _pieceSnapper = null;
            _erasePiece = null;
            _eraseBuilding = null;
            _piecePreview = null;
        }
    }
}