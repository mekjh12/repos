using Common.Abstractions;
using KoreaVillage;
using OpenGL;
using Structures;
using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace csgl3d
{
    // 궁 지붕 얹기의 폼 쪽 연결. 네모를 찾고 조각을 정하는 일은 KoreaVillage/Palace 의 PalaceRoofPlanner 가 한다
    // 핫바 5 지붕에서 궁 지붕을 고르고, 공포를 두른 전각을 겨누고 왼쪽 클릭. 아래의 네모에 맞춰 지붕이 통째로 얹힌다
    //   Ctrl + 휠 = 모양 바꾸기 (팔작, 우진각, 맞배, 이층)
    //   Shift + 클릭 = 겨눈 궁 지붕 지우기. Delete 로 지붕의 조각을 겨눠도 이어진 지붕을 통째로 지운다
    //   하늘색 줄 = 얹힐 지붕, 빨강 = 얹을 수 없음, 노랑 = 지울 지붕
    public partial class FormTerrain2
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const float PALACE_ROOF_DISTANCE = 60.0f;       // 전각을 겨눌 수 있는 거리 (m)
        private const float PALACE_ROOF_REACH = 8.0f;           // 겨눈 것이 받침이 아닐 때 둘레에서 받침을 찾는 거리 (m)
        private const int PALACE_ROOF_FORMS = 4;                // 지붕 모양의 수 (PalaceRoofForm)

        // ── 멤버변수 ─────────────────────────────────────────────────
        private PalaceRoofPlanner _palaceRoofPlanner;                           // 궁 지붕 짜기
        private PalaceRoofForm _palaceRoofForm = PalaceRoofForm.Paljak;         // 얹을 모양
        private readonly List<Piece> _palaceRoofPieces = new List<Piece>();     // 겨눈 지붕의 조각 (재사용)

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>핫바에서 궁 지붕을 골랐는가</summary>
        private bool IsPalaceRoofSelected()
        {
            return GetSelectedItem() == ITEM_PALACE_ROOF;
        }

        /// <summary>얹을 지붕의 모양을 휠 칸 수만큼 바꾼다.</summary>
        private void ChangePalaceRoofForm(int notches)
        {
            _palaceRoofForm = (PalaceRoofForm)((((int)_palaceRoofForm + notches) % PALACE_ROOF_FORMS + PALACE_ROOF_FORMS) % PALACE_ROOF_FORMS);
            _hudGroup.SetText("culled", $"궁 지붕의 모양: {PalaceRoofPlan.GetName(_palaceRoofForm)}");
        }

        /// <summary>얹힐 지붕을 보여 주고 놓기 요청을 처리한다.</summary>
        private void UpdatePalaceRoofPlacing(Camera camera, bool isRequested)
        {
            Vertex3f origin = GetAimOrigin(camera);
            string name = PalaceRoofPlan.GetName(_palaceRoofForm);
            Piece target = _piecePicker.Pick(origin, camera.Forward, PALACE_ROOF_DISTANCE, out Building building);
            if (building != null)
            {
                if (isRequested) _hudGroup.SetText("culled", $"{name}: 건물로 바뀐 집이다. Shift + Delete 로 먼저 풀어야 한다");
                return;
            }
            if (target == null || !target.Kind.IsCarrier)
            {
                // 바닥이나 빈 곳을 겨눴으면 그 둘레의 받침을 쓴다
                double x = target == null ? origin.x : target.ZoneX * (double)_structures.ZoneSize + target.LocalX;
                double y = target == null ? origin.y : target.ZoneY * (double)_structures.ZoneSize + target.LocalY;
                target = _palaceRoofPlanner.FindCarrier(x, y, PALACE_ROOF_REACH);
            }

            bool isReady = _palaceRoofPlanner.TryPlan(_palaceRoofForm, target, out PalaceRoofPlan plan, out string problem);
            if (isReady && !plan.Pieces.TrueForAll(piece => _structureStreamer.IsLoaded(piece.ZoneX, piece.ZoneY)))
            {
                isReady = false;
                problem = "둘레를 불러오는 중";
            }
            for (int i = 0; plan != null && i + 1 < plan.Outline.Count; i += 2)
                _padLines.Add(new MarkerLine { From = plan.Outline[i], To = plan.Outline[i + 1], Color = isReady ? PREVIEW_COLOR_SNAP : ERASE_COLOR });
            if (!isRequested) return;

            if (!isReady)
            {
                _hudGroup.SetText("culled", $"{name}: 얹을 수 없음. {problem}");
                return;
            }
            foreach (Piece piece in plan.Pieces) _structures.Add(piece);
            _hudGroup.SetText("culled", $"{name} 얹음. {plan.Width:F1} x {plan.Depth:F1} m, 조각 {plan.Pieces.Count}개 (Shift + 클릭 = 지우기)");
        }

        /// <summary>Shift 를 누르고 있을 때: 지울 지붕을 보여 주고 지우기 요청을 처리한다.</summary>
        private void UpdatePalaceRoofRemoving(Camera camera, bool isRequested)
        {
            Piece target = _piecePicker.Pick(GetAimOrigin(camera), camera.Forward, PALACE_ROOF_DISTANCE, out _);
            if (isRequested)
            {
                if (target?.Kind.RoofForm == RoofForm.Band) RemovePalaceRoof(target);
                else _hudGroup.SetText("culled", "지울 궁 지붕이 없음. 지붕을 화면 가운데로 겨눠야 한다");
                return;
            }
            ShowPalaceRoof(target, PAD_COLOR_RESTORE);
        }

        /// <summary>조각 하나에서 이어진 궁 지붕을 모두 지운다.</summary>
        private void RemovePalaceRoof(Piece start)
        {
            _palaceRoofPlanner.CollectRoof(start, _palaceRoofPieces);
            foreach (Piece piece in _palaceRoofPieces) _structures.Remove(piece);
            _hudGroup.SetText("culled", $"궁 지붕 지움 (조각 {_palaceRoofPieces.Count}개)");
            _palaceRoofPieces.Clear();
        }

        /// <summary>조각 하나에서 이어진 궁 지붕의 조각마다 안쪽 끝을 네모 줄로 보인다.</summary>
        private void ShowPalaceRoof(Piece start, Vertex3f color)
        {
            _palaceRoofPlanner.CollectRoof(start, _palaceRoofPieces);
            foreach (Piece piece in _palaceRoofPieces)
            {
                float x = piece.ZoneX * (float)_structures.ZoneSize + piece.LocalX, y = piece.ZoneY * (float)_structures.ZoneSize + piece.LocalY;
                float cos = (float)Math.Cos(piece.Yaw), sin = (float)Math.Sin(piece.Yaw), halfX = piece.Width * 0.5f, halfY = piece.Depth * 0.5f;
                Vertex3f from = new Vertex3f(x - cos * halfX - sin * halfY, y - sin * halfX + cos * halfY, piece.TopZ + PAD_LINE_RAISE);
                Vertex3f to = new Vertex3f(x + cos * halfX - sin * halfY, y + sin * halfX + cos * halfY, piece.TopZ + PAD_LINE_RAISE);
                _padLines.Add(new MarkerLine { From = from, To = to, Color = color });
            }
            _palaceRoofPieces.Clear();
        }
    }
}
