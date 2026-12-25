using Common;
using Common.Abstractions;
using OpenGL;
using Structures;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Terrain.Streamer;

namespace csgl3d
{
    // 나무 심기와 베기의 폼 쪽 연결. 합치기와 저장은 Terrain 의 TreeStreamer.Edit.cs 에 있다
    // 심기: 핫바의 나무 칸을 고르고 왼쪽 클릭. Ctrl + 휠 = 크기. 방향과 작은 크기 차이는 심을 때마다 달라진다
    // 심을 자리가 기둥 모양으로 보인다. 초록 = 심을 수 있음, 빨강 = 심을 수 없음
    // 베기: Delete 를 누르고 있으면 겨눈 나무가 빨갛게 보이고, 떼면 벤다. 원래 있던 숲의 나무도 벤다. 구조물이 더 가까우면 구조물을 지운다
    // 심은 것과 벤 것은 저절로 저장된다 (Saves\{지형 이름}\trees). 원본 near_trees.pack 은 고치지 않는다
    public partial class FormTerrain2
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const string TREE_SAVE_FOLDER = "trees";         // 저장 폴더 (Saves\{지형 이름} 아래)
        private const float TREE_PLACE_DISTANCE = 3.5f;          // 캐릭터에서 심을 자리까지의 수평 거리 (m)
        private const float TREE_GAP = 1.5f;                     // 다른 나무와 띄우는 거리 (m)
        private const float TREE_BASE_CLEARANCE = 0.3f;          // 기단이나 담장과 띄우는 거리 (m)
        private const int TREE_SCALE_STEP = 10;                  // 휠 한 칸에 바꾸는 크기 (%)
        private const int TREE_SCALE_JITTER = 8;                 // 심을 때마다 크기를 달리하는 폭 (%)
        private const float TREE_MARKER_RADIUS = 0.3f;           // 표시 기둥의 최소 굵기 절반 (m)

        // ── 멤버변수 ─────────────────────────────────────────────────
        private readonly Random _treeRandom = new Random();      // 심을 나무의 방향과 크기
        private readonly List<GroundRect> _treeBases = new List<GroundRect>();   // 심을 자리 둘레의 구조물 (재사용)
        private int _treeScalePercent = 50;                      // 심을 크기 (%, 0 = 그 수종의 가장 작은 것, 100 = 가장 큰 것)
        private int _nextTreeJitter;                             // 다음에 심을 나무의 크기 차이 (%)
        private byte _nextTreeYaw;                               // 다음에 심을 나무의 방향 (0 ~ 255)
        private PostMarker? _treeMarker;                         // 심을 자리나 벨 나무의 표시 (없으면 null)

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>나무 편집을 연다. InitStructures 에서 부른다.</summary>
        private void InitTrees()
        {
            _terrainStreamer.NearTreeStreamer?.OpenEdits(Path.Combine(StrRes.PROJECT_PATH, STRUCTURE_SAVE_FOLDER, TERRAIN_NAME, TREE_SAVE_FOLDER));
        }

        /// <summary>불러오지 못한 나무 파일을 화면 왼쪽 위에 알린다. Init2d 에서 안내 칸을 만든 뒤에 한 번 부른다 (Init3d 가 먼저 불린다).</summary>
        private void ShowMissingTreeFiles()
        {
            string text = string.Empty;     // 빠진 것이 없으면 비운다. 그대로 두면 칸의 이름이 화면에 보인다
            if (_forestPass == null) text = "숲을 불러오지 못함. 출력 창의 [Forest] 줄을 볼 것";
            else
            {
                string[] files = _forestPass.MissingFiles.Where(file => file != null).Distinct().ToArray();
                if (files.Length > 0) text = $"나무 파일 {files.Length}개 없음 (다른 나무로 대신 그림). 실행 폴더의 Res/Foliage 에 넣을 것: {string.Join(", ", files)}";
            }
            _hudGroup.SetText("missingTrees", text);
        }

        /// <summary>그 수종의 파일을 불러오지 못했으면 파일 이름, 아니면 null.</summary>
        private string GetMissingTreeFile(int species)
        {
            return _forestPass != null && species < _forestPass.MissingFiles.Count ? _forestPass.MissingFiles[species] : null;
        }

        /// <summary>핫바에서 고른 칸이 나무이면 수종 번호, 아니면 -1.</summary>
        private int GetSelectedTreeSpecies()
        {
            int itemId = _uiHotbar?.GetSlot(_uiHotbar.SelectedIndex)?.ItemId ?? 0;
            return itemId >= ITEM_TREE && itemId < ITEM_TREE + TREE_NAMES.Length ? itemId - ITEM_TREE : -1;
        }

        /// <summary>심을 크기를 휠 칸 수만큼 바꾼다.</summary>
        private void ChangeTreeScale(int notches)
        {
            _treeScalePercent = Math.Max(0, Math.Min(100, _treeScalePercent + notches * TREE_SCALE_STEP));
            _hudGroup.SetText("culled", $"심을 나무의 크기 {_treeScalePercent}%");
        }

        /// <summary>심을 자리를 보여 주고 심기 요청을 처리한다. 핫바에서 나무를 골랐을 때만 부른다.</summary>
        private void UpdateTreePlanting(Camera camera, int species, bool isPlantRequested)
        {
            TreeStreamer trees = _terrainStreamer.NearTreeStreamer;
            if (trees == null) return;

            GetHorizontalForward(camera, out float dirX, out float dirY);
            float x = camera.PivotPosition.x + dirX * TREE_PLACE_DISTANCE, y = camera.PivotPosition.y + dirY * TREE_PLACE_DISTANCE;
            float? ground = _terrainStreamer.SampleZoneHeight(x, y);
            string missing = GetMissingTreeFile(species);
            string problem = missing != null ? $"{missing} 파일이 없음" : ground.HasValue ? GetTreeProblem(trees, x, y) : "지형 높이가 없음";
            byte scale = (byte)(Math.Max(0, Math.Min(100, _treeScalePercent + _nextTreeJitter)) * 255 / 100);

            if (ground.HasValue && trees.TryGetSize((byte)species, scale, out float radius, out float height))
                _treeMarker = new PostMarker
                {
                    X = x,
                    Y = y,
                    BaseZ = ground.Value,
                    Radius = Math.Max(radius, TREE_MARKER_RADIUS),
                    Height = height,
                    Color = problem == null ? PREVIEW_COLOR_FREE : ERASE_COLOR
                };
            if (!isPlantRequested) return;

            if (problem == null && trees.TryPlant(x, y, (byte)species, _nextTreeYaw, scale, out problem))
            {
                _nextTreeYaw = (byte)_treeRandom.Next(256);
                _nextTreeJitter = _treeRandom.Next(-TREE_SCALE_JITTER, TREE_SCALE_JITTER + 1);
                _hudGroup.SetText("culled", $"{TREE_NAMES[species]} 심음 (Ctrl + 휠 = 크기, Delete = 베기)");
            }
            else _hudGroup.SetText("culled", $"{TREE_NAMES[species]}: 심을 수 없음. {problem}");
        }

        /// <summary>그 자리에 심을 수 없는 까닭. 심을 수 있으면 null.</summary>
        private string GetTreeProblem(TreeStreamer trees, float x, float y)
        {
            string problem = trees.GetPlantProblem(x, y);
            if (problem != null) return problem;
            if (trees.HasTreeNear(x, y, TREE_GAP)) return "다른 나무와 너무 가까움";

            _treeBases.Clear();
            _structureGroundCover?.CollectBases(x, y, TREE_BASE_CLEARANCE, _treeBases);
            for (int i = 0; i < _treeBases.Count; i++)
            {
                GroundRect rect = _treeBases[i];
                rect.HalfX += TREE_BASE_CLEARANCE;
                rect.HalfY += TREE_BASE_CLEARANCE;
                if (rect.Contains(x, y)) return "구조물이 있음";
            }
            return null;
        }

        /// <summary>겨눈 나무를 찾는다. 구조물이 더 가까우면 false.</summary>
        private bool TryPickTree(Camera camera, float maxDistance, out TreePick pick)
        {
            pick = new TreePick();
            TreeStreamer trees = _terrainStreamer.NearTreeStreamer;
            if (trees == null || !trees.TryPick(camera.PivotPosition, camera.Forward, maxDistance, out pick)) return false;

            Piece piece = _piecePicker.Pick(camera.PivotPosition, camera.Forward, Math.Max(pick.Distance, 0.01f), out Building building);
            return piece == null && building == null;
        }

        /// <summary>벨 나무를 빨간 기둥으로 보여 준다.</summary>
        private void ShowTreeMarker(TreePick pick)
        {
            _treeMarker = new PostMarker
            {
                X = pick.X,
                Y = pick.Y,
                BaseZ = pick.BaseZ,
                Radius = Math.Max(pick.Radius * 1.15f, TREE_MARKER_RADIUS),
                Height = pick.Height,
                Color = ERASE_COLOR
            };
        }

        /// <summary>나무를 벤다.</summary>
        private void FellTree(TreePick pick)
        {
            bool wasPlanted = _terrainStreamer.NearTreeStreamer.Fell(pick);
            _hudGroup.SetText("culled", wasPlanted ? $"{GetTreeName(pick.Species)} 벰 (심은 나무)" : $"{GetTreeName(pick.Species)} 벰 (숲의 나무)");
        }

        /// <summary>데이터 수종 번호의 이름. 표 밖의 번호는 숲을 불러올 때처럼 접어서 찾는다.</summary>
        private static string GetTreeName(int species)
        {
            return TREE_NAMES[species % TREE_NAMES.Length];
        }
    }
}