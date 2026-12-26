using Common;
using Common.Abstractions;
using OpenGL;
using System.IO;
using Structures;
using Terrain.Farm;

namespace csgl3d
{
    // 논밭. 배미의 모양은 Terrain/Farm 이 저장하고, 땅은 ZoneStreamer 가 닦는다. 여기는 메뉴와 잇는 곳이다
    // 만들기: 메뉴(Tab)의 단추. 월드의 마을을 모두 찾아 논밭이 없는 곳에 만든다. 만드는 중에 누르면 멈춘다. 마을을 새로 놓은 뒤에는 저절로 한다
    // 지우기: 메뉴의 단추로 모두 지운다. 마을을 지울 때 그 마을의 것도 함께 지운다
    public partial class FormTerrain2
    {
        private const string FARM_SAVE_FOLDER = "farms";         // 논밭을 저장하는 폴더 (Saves/지형 이름 아래)

        private FarmStore _farms;                                // 월드의 논밭
        private FarmMaker _farmMaker;                            // 논밭 만들기
        private bool _farmToggleRequested;                       // 논밭 만들기나 멈추기 요청 (캐릭터 자리가 필요하므로 Update 에서 처리)

        /// <summary>저장한 논밭을 읽고 지형에 잇는다. 구조물 스트리머를 만든 뒤, 월드 마을을 만들기 전에 부른다.</summary>
        private void InitFarms()
        {
            _farms = new FarmStore(Path.Combine(StrRes.PROJECT_PATH, STRUCTURE_SAVE_FOLDER, TERRAIN_NAME, FARM_SAVE_FOLDER));
            _terrainStreamer.NearZoneStreamer.Farms = _farms;    // 첫 존을 읽기 전에 넣어야 닦은 땅이 바로 올라온다
            _farmMaker = new FarmMaker(_structureStreamer, _terrainStreamer);
        }

        /// <summary>월드의 마을에 논밭을 만들도록 요청한다. 만드는 중이면 멈춘다. (메뉴)</summary>
        private void RequestFarms()
        {
            _farmToggleRequested = _farmMaker != null;
        }

        /// <summary>월드의 논밭을 모두 지운다. (메뉴)</summary>
        private void RemoveFarms()
        {
            if (_farmMaker == null) return;

            StopFarms();
            _hudGroup.SetText("culled", $"논밭: 마을 {_farms.Remove(null)}곳의 논밭을 지움. 땅은 원래대로 돌아간다");
        }

        /// <summary>논밭 만들기 요청을 처리하고, 하는 중이면 이어서 한다. 진행은 HUD 의 "village" 줄에 보인다.</summary>
        private void UpdateFarms(Camera camera)
        {
            if (_farmToggleRequested)
            {
                _farmToggleRequested = false;
                if (_farmMaker.IsRunning)
                {
                    StopFarms();
                    ShowFarmResult("멈춤");
                    return;
                }
                if (_worldVillages.IsRunning || _villageMaker.IsRunning)
                {
                    _hudGroup.SetText("culled", "논밭: 마을을 다 놓으면 저절로 만든다");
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

        private void DisposeFarms()
        {
            _farmMaker?.Dispose();      // 백그라운드에서 존 파일과 지형 파일을 읽으므로 먼저 멈춘다
            _farmMaker = null;
        }
    }
}