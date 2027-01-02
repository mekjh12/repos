using Common;
using Common.Abstractions;
using KoreaVillage;
using Landscape;
using Light;
using OpenGL;
using Structures;
using System;
using System.Collections.Generic;
using ZetaExt;

namespace csgl3d
{
    // 길가에 서는 것 (KoreaVillage/Road)
    // - 저절로: 큰길의 갈림목에 이정표 장승, 고갯마루에 서낭당, 고샅의 양옆에 돌담. 길에서 다시 구하므로 저장하지 않는다. 메뉴의 "길가 꾸미기"로 켜고 끈다
    // - 메뉴의 "주막 놓기": 둘레의 갈림목과 나루터에 주막을 놓는다. 하는 중에 누르면 멈춘다. 마을처럼 저장되고 "마을 지우기"로 지운다
    // - 주등: 해가 지면 가까운 주등에 불이 켜진다
    public partial class FormTerrain2
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const double INN_STEP_MS = 4.0;                 // 주막을 놓는 데 프레임마다 쓰는 시간 (ms)
        private const int INN_LIGHT_FRAMES = 30;                // 켤 주등을 다시 고르는 간격 (프레임)
        private const int INN_LIGHT_MAX = 12;                   // 한 번에 켜는 주등의 최대 수
        private const float INN_LIGHT_REACH = 120.0f;           // 이 안의 주등만 켠다 (m)
        private const float INN_LIGHT_SUN = 4.0f;               // 해의 고도가 이보다 낮으면 켠다 (도)
        private const float INN_LIGHT_BELOW = 0.36f;            // 빛의 자리를 등의 가운데에서 내리는 거리 (m). 등 속에 두면 등이 제 빛을 가린다
        private const float INN_LIGHT_INTENSITY = 3.5f;         // 주등의 밝기
        private const float INN_LIGHT_RADIUS = 12.0f;           // 주등의 빛이 닿는 거리 (m)

        // ── 멤버변수 ─────────────────────────────────────────────────
        private RoadsideField _roadside;                        // 길가에 저절로 서는 것
        private InnPlacer _innPlacer;                           // 주막 놓기
        private bool _innToggleRequested;                       // 메뉴의 요청 (캐릭터 자리가 필요하므로 Update 에서 처리)
        private int _innLightWait;                              // 주등을 다시 고르기까지 남은 프레임
        private readonly List<PointLight> _innLights = new List<PointLight>();      // 켠 주등
        private readonly List<Piece> _innLanterns = new List<Piece>();              // 둘레의 주등 (재사용)

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>길가의 것을 준비한다. 길을 만든 뒤, 바위를 만들기 전에 부른다.</summary>
        private void InitRoadside(RiverBed river)
        {
            _roadside = new RoadsideField(_structures, _terrainStreamer, _roads, _roadLayer, _farms, (x, y) => !river.IsWater(x, y) && IsAwayFromRampart(x, y))
            {
                IsEnabled = IniFile.GetPrivateProfileString("road", "Roadside", "True") == "True"
            };
            _innPlacer = new InnPlacer(_structures, _roadside, new VillageMaker(_structures, _buildingPlacer, _piecePlacer,
                new VillageGround(_terrainStreamer, _structureStreamer.IsLoaded, IsAwayFromRampart)));
        }

        private void ToggleRoadside()
        {
            if (_roadside == null) return;

            _roadside.IsEnabled = !_roadside.IsEnabled;
            _hudGroup.SetText("culled", _roadside.IsEnabled ? "길가 꾸미기 ON. 가까운 곳부터 나타남" : "길가 꾸미기 OFF");
        }

        /// <summary>둘레에 주막을 놓도록 요청한다. 놓는 중이면 멈춘다. (메뉴)</summary>
        private void RequestInns()
        {
            _innToggleRequested = _innPlacer != null;
        }

        /// <summary>그만둔다. 놓은 주막은 남는다</summary>
        private void StopInns()
        {
            _innPlacer?.Stop();
        }

        /// <summary>주막 놓기를 이어서 하고, 주등의 불을 켜고 끈다. 매 프레임 부른다.</summary>
        private void UpdateRoadside(Camera camera)
        {
            if (_innPlacer == null) return;

            UpdateInnLights(camera);
            if (_innToggleRequested)
            {
                _innToggleRequested = false;
                if (_innPlacer.IsRunning)
                {
                    StopInns();
                    _hudGroup.SetText("culled", $"주막: 멈춤. {_innPlacer.PlacedCount}채 놓음");
                    PlantInnTrees();
                    return;
                }
                StopCity();
                StopFarms();
                StopWorldBridges();
                StopWorldVillages();
                _villageMaker.Stop();
                if (!_innPlacer.Start(_blueprints.All, camera.PivotPosition.x, camera.PivotPosition.y)) _hudGroup.SetText("culled", "주막: 주막 도면(마루가 있는 초가)이 없음");
            }
            if (!_innPlacer.IsRunning) return;

            // 마을이나 도성을 만들기 시작했으면 비킨다. 같은 자리에 겹쳐 놓을 수 있다
            if (_villageMaker.IsRunning || _worldVillages.IsRunning || IsCityRunning())
            {
                StopInns();
                PlantInnTrees();
                return;
            }
            _innPlacer.Step(INN_STEP_MS);
            if (_innPlacer.IsRunning)
            {
                _hudGroup.SetText("culled", $"주막: 갈림목과 나루터를 살피는 중 ({_innPlacer.PlacedCount}채 놓음)");
                return;
            }
            PlantInnTrees();
            _hudGroup.SetText("culled", _innPlacer.SpotCount == 0 ? $"주막: {InnPlacer.REACH:F0} m 안에 큰길의 갈림목도 나루터도 없음"
                : _innPlacer.PlacedCount == 0 ? "주막: 놓을 자리가 없음 (이미 주막이나 마을이 있거나 땅이 좁음)" : $"주막: {_innPlacer.PlacedCount}채 놓음. 지우기 = 마을 지우기");
        }

        private void PlantInnTrees()
        {
            if (_innPlacer.PlacedCount > 0) _terrainStreamer.NearTreeStreamer?.PlantGenerated(_innPlacer.Trees);
        }

        /// <summary>해가 졌으면 가까운 주등에 불을 켠다.</summary>
        private void UpdateInnLights(Camera camera)
        {
            if (_localLights == null || --_innLightWait > 0) return;
            _innLightWait = INN_LIGHT_FRAMES;

            _innLanterns.Clear();
            Vertex3f pivot = camera.PivotPosition;
            if (_sunLight.Elevation < INN_LIGHT_SUN)
            {
                _structures.CollectNear(pivot.x, pivot.y, INN_LIGHT_REACH, INN_LIGHT_REACH, _innLanterns);
                _innLanterns.RemoveAll(piece => piece.Kind != KoreaPieces.InnLantern);
                _innLanterns.Sort((a, b) => GetInnDistance(a, pivot).CompareTo(GetInnDistance(b, pivot)));
            }
            int count = Math.Min(_innLanterns.Count, INN_LIGHT_MAX);
            for (; _innLights.Count > count; _innLights.RemoveAt(_innLights.Count - 1)) _localLights.Remove(_innLights[_innLights.Count - 1]);
            for (int i = 0; i < count; i++)
            {
                Piece piece = _innLanterns[i];
                float x = piece.ZoneX * (float)_structures.ZoneSize + piece.LocalX + (float)Math.Sin(piece.Yaw) * KoreaPieces.LANTERN_REACH;
                float y = piece.ZoneY * (float)_structures.ZoneSize + piece.LocalY - (float)Math.Cos(piece.Yaw) * KoreaPieces.LANTERN_REACH;
                Vertex3f position = new Vertex3f(x, y, piece.TopZ - KoreaPieces.LANTERN_DROP - INN_LIGHT_BELOW);
                if (i < _innLights.Count) _innLights[i].Position = position;
                else
                {
                    PointLight light = new PointLight(position, LANTERN_COLOR, INN_LIGHT_INTENSITY, INN_LIGHT_RADIUS);
                    _innLights.Add(light);
                    _localLights.Add(light);
                }
            }
        }

        private float GetInnDistance(Piece piece, Vertex3f pivot)
        {
            float dx = piece.ZoneX * (float)_structures.ZoneSize + piece.LocalX - pivot.x, dy = piece.ZoneY * (float)_structures.ZoneSize + piece.LocalY - pivot.y;
            return dx * dx + dy * dy;
        }
    }
}
