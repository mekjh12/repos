using Common.Abstractions;
using KoreaVillage;
using OpenGL;
using Structures;
using System;
using System.Collections.Generic;

namespace csgl3d
{
    // 전각 안 꾸미기의 폼 쪽 연결. 조각을 짜는 일은 KoreaVillage/Palace 의 PalaceInteriorPlanner 가 한다
    // 핫바 4 궁궐의 셋째 쪽에서 전각 안 꾸미기를 고르고, 이미 지은 전각을 안이나 밖에서 겨누고 왼쪽 클릭
    //   Ctrl + 휠 = 꾸미는 정도 (반자와 대들보, 어좌까지, 어좌와 닫집까지). 어좌는 캐릭터가 선 쪽을 본다
    //   이미 꾸민 전각이면 바꾼다. Shift + 클릭 = 전각 안의 것만 지우기
    //   하늘색 줄 = 놓일 자리, 빨강 = 놓을 수 없음, 노랑 = 지울 것
    //   궁 세우기(FormTerrain2.Palace.cs)로 지은 궁은 처음부터 꾸며져 있다
    public partial class FormTerrain2
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const int PALACE_INTERIOR_LEVELS = 3;       // 꾸미는 정도의 수 (PalaceInteriorLevel)

        // ── 멤버변수 ─────────────────────────────────────────────────
        private PalaceInteriorPlanner _palaceInteriorPlanner;                           // 전각 안 짜기
        private PalaceInteriorLevel _palaceInteriorLevel = PalaceInteriorLevel.Canopy;  // 꾸미는 정도
        private readonly List<Piece> _palaceInteriorPieces = new List<Piece>();         // 짠 조각 (재사용)
        private readonly List<Piece> _palaceInteriorOld = new List<Piece>();            // 이미 있는 조각 (재사용)
        private readonly List<Vertex3f> _palaceInteriorLines = new List<Vertex3f>();    // 미리보기 줄 (재사용)

        // ── 비공개함수 ───────────────────────────────────────────────

        private bool IsPalaceInteriorSelected()
        {
            return GetSelectedItem() == ITEM_PALACE_INTERIOR;
        }

        /// <summary>꾸미는 정도를 휠 칸 수만큼 바꾼다.</summary>
        private void ChangePalaceInterior(int notches)
        {
            _palaceInteriorLevel = (PalaceInteriorLevel)((((int)_palaceInteriorLevel + notches) % PALACE_INTERIOR_LEVELS + PALACE_INTERIOR_LEVELS) % PALACE_INTERIOR_LEVELS);
        }

        /// <summary>겨눈 전각의 안을 꾸미거나, isRemoving 이면 꾸민 것을 지운다.</summary>
        private void UpdatePalaceInterior(Camera camera, bool isRemoving, bool isRequested)
        {
            string name = $"전각 안: {PalaceInteriorPlanner.GetName(_palaceInteriorLevel)}";
            Vertex3f origin = GetAimOrigin(camera);
            Piece target = _piecePicker.Pick(origin, camera.Forward, PALACE_ROOF_DISTANCE, out Building building);
            if (building != null)
            {
                _hudGroup.SetText("culled", $"{name}. 건물로 바뀐 집이다. Shift + Delete 로 먼저 풀어야 한다");
                return;
            }
            if (target == null || !target.Kind.IsCarrier)
            {
                // 바닥이나 천장을 겨눴으면 그 둘레의 받침을 쓴다
                double x = target == null ? origin.x : target.ZoneX * (double)_structures.ZoneSize + target.LocalX;
                double y = target == null ? origin.y : target.ZoneY * (double)_structures.ZoneSize + target.LocalY;
                target = _palaceRoofPlanner.FindCarrier(x, y, PALACE_ROOF_REACH);
            }

            PalaceHall hall = _palaceRoofPlanner.TryFindHall(target, origin.x, origin.y, out string problem);
            if (hall != null && !isRemoving) problem = PalaceInteriorPlanner.FindProblem(hall, _palaceInteriorLevel);
            _palaceInteriorPieces.Clear();
            _palaceInteriorOld.Clear();
            if (hall != null)
            {
                _palaceInteriorPlanner.Collect(hall, _palaceInteriorOld);
                if (problem == null && !isRemoving) _palaceInteriorPlanner.Append(hall, _palaceInteriorLevel, _palaceInteriorPieces);
                if (!_palaceInteriorPieces.TrueForAll(piece => _structureStreamer.IsLoaded(piece.ZoneX, piece.ZoneY))) problem = "둘레를 불러오는 중";
                _palaceInteriorLines.Clear();
                PalaceInteriorPlanner.AppendOutline(hall, _palaceInteriorLevel, _palaceInteriorLines);
                Vertex3f color = isRemoving ? PAD_COLOR_RESTORE : problem == null ? PREVIEW_COLOR_SNAP : ERASE_COLOR;
                for (int i = 0; i + 1 < _palaceInteriorLines.Count; i += 2)
                    _padLines.Add(new MarkerLine { From = _palaceInteriorLines[i], To = _palaceInteriorLines[i + 1], Color = color });
            }

            if (problem != null) _hudGroup.SetText("culled", $"{name}. 놓을 수 없음. {problem}");
            else if (!isRequested) _hudGroup.SetText("culled", isRemoving ? $"전각 안: 클릭 = 꾸민 것 지우기 (조각 {_palaceInteriorOld.Count}개)"
                : $"{name}. 클릭 = {(_palaceInteriorOld.Count > 0 ? "바꾸기" : "꾸미기")}, Ctrl + 휠 = 꾸미는 정도. 화살표 쪽을 본다");
            if (!isRequested || problem != null) return;

            foreach (Piece piece in _palaceInteriorOld) _structures.Remove(piece);
            foreach (Piece piece in _palaceInteriorPieces) _structures.Add(piece);
            _hudGroup.SetText("culled", isRemoving ? $"전각 안을 비움 (조각 {_palaceInteriorOld.Count}개)" : $"{name} 꾸밈. 조각 {_palaceInteriorPieces.Count}개 (Shift + 클릭 = 지우기)");
        }
    }
}
