using Common.Abstractions;
using KoreaVillage;
using OpenGL;
using Structures;
using System;
using System.Collections.Generic;
using Terrain.Edit;
using Terrain.Streamer;

namespace csgl3d
{
    // 회랑과 궁담 두르기, 궁문 세우기의 폼 쪽 연결. 네모를 정하고 조각을 짜는 일은 KoreaVillage/Palace 의 PalaceYardPlanner 가 한다
    // 핫바 4 궁궐의 둘째 쪽에서 회랑 두르기, 궁담 두르기, 궁담과 궁문, 궁문 세우기를 고른다
    //   전각을 겨누면 그 둘레에, 빈 땅을 보면 앞쪽에 네모를 두른다. 캐릭터가 선 쪽이 앞이고 그 가운데에 세 칸 문이 선다
    //   Ctrl + 휠 = 가로, Ctrl + Shift + 휠 = 앞뒤, 왼쪽 클릭 = 두르기, Shift + 클릭 = 겨눈 회랑이나 궁담을 문까지 모두 지우기
    //   회랑은 마당까지 땅을 한 높이로 고른 뒤에 짓는다 (전각이 있으면 전각이 선 땅의 높이). 궁담은 땅을 고르지 않고 따라간다
    //   궁문은 설 자리의 땅만 고른다. 전각을 겨누면 그 축에 맞춰 캐릭터의 앞에 선다
    //   하늘색 줄 = 놓일 자리, 빨강 = 놓을 수 없음, 노랑 = 지울 것
    public partial class FormTerrain2
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const float PALACE_YARD_DISTANCE = 90.0f;       // 전각이나 지울 것을 겨눌 수 있는 거리 (m)
        private const float PALACE_YARD_FRONT = 6.0f;           // 빈 땅에 두를 때 캐릭터에서 앞 변까지의 거리 (m)
        private const int PALACE_YARD_STEP_X = 4;               // 휠 한 칸에 바꾸는 가로 (칸). 문이 가운데에 남는다
        private const int PALACE_YARD_STEP_Y = 2;               // 휠 한 칸에 바꾸는 앞뒤 (칸)
        private const int PALACE_YARD_MIN = 10;                 // 바라는 크기의 최소 (칸). 전각이 있으면 저절로 더 커진다
        private const int PALACE_YARD_MAX = 66;                 // 바라는 크기의 최대 (칸)
        private const int PALACE_YARD_MS = 200;                 // 놓일 자리를 다시 구하는 간격 (ms)

        // ── 멤버변수 ─────────────────────────────────────────────────
        private PalaceYardPlanner _palaceYardPlanner;                           // 회랑과 궁담 짜기
        private readonly List<Piece> _palaceYardPieces = new List<Piece>();     // 짠 조각이나 겨눈 조각 (재사용)
        private int _palaceYardCountX = 22;                                     // 바라는 가로 (칸)
        private int _palaceYardCountY = 20;                                     // 바라는 앞뒤 (칸)
        private PalaceYardPlan _palaceYardPlan;                                 // 놓일 자리 (null = 아직 구하지 않음)
        private TerrainPad _palaceYardPad;                                      // 회랑을 놓기 전에 고를 땅
        private string _palaceYardProblem;                                      // 놓을 수 없는 까닭 (null = 놓을 수 있음)
        private int _palaceYardTick;                                            // 놓일 자리를 구한 때 (Environment.TickCount)

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>핫바에서 고른, 두를 것. 아니면 null</summary>
        private PalaceYardForm? GetSelectedYardForm()
        {
            int itemId = GetSelectedItem();
            return itemId >= ITEM_PALACE_YARD && itemId < ITEM_PALACE_YARD + YARD_LABELS.Length ? (PalaceYardForm)(itemId - ITEM_PALACE_YARD) : (PalaceYardForm?)null;
        }

        /// <summary>두를 네모의 크기를 휠 칸 수만큼 바꾼다.</summary>
        private void ChangePalaceYardSize(int notches, bool isDepth)
        {
            // 전각에 맞춰 커져 있으면 지금 보이는 크기에서 바꾼다
            if (_palaceYardPlan != null)
            {
                _palaceYardCountX = _palaceYardPlan.CountX;
                _palaceYardCountY = _palaceYardPlan.CountY;
            }
            if (isDepth) _palaceYardCountY = Math.Max(PALACE_YARD_MIN, Math.Min(PALACE_YARD_MAX, _palaceYardCountY + notches * PALACE_YARD_STEP_Y));
            else _palaceYardCountX = Math.Max(PALACE_YARD_MIN, Math.Min(PALACE_YARD_MAX, _palaceYardCountX + notches * PALACE_YARD_STEP_X));
            _palaceYardPlan = null;
        }

        /// <summary>두를 자리를 보여 주고 놓기 요청을 처리한다.</summary>
        private void UpdatePalaceYardPlacing(Camera camera, PalaceYardForm form, bool isRequested)
        {
            string name = GetYardName(form);
            if (isRequested || _palaceYardPlan == null || _palaceYardPlan.Form != form || Environment.TickCount - _palaceYardTick > PALACE_YARD_MS) AimPalaceYard(camera, form);

            PalaceYardPlan plan = _palaceYardPlan;
            Vertex3f color = _palaceYardProblem == null ? PREVIEW_COLOR_SNAP : ERASE_COLOR;
            AddPalaceYardLines(plan, color);
            if (plan.NeedsPad) AddPadLines(_palaceYardPad, color);
            if (!isRequested)
            {
                bool isGate = form == PalaceYardForm.GreatGate;
                _hudGroup.SetText("culled", $"{name}" + (isGate ? "" : $": {plan.Width:F0} x {plan.Depth:F0} m") + (plan.HallGroundZ.HasValue ? " (전각 둘레)" : "")
                    + (_palaceYardProblem == null ? isGate ? ": 전각을 겨누면 그 축에 맞춘다" : "  Ctrl + 휠 = 가로, Ctrl + Shift + 휠 = 앞뒤" : $"  놓을 수 없음. {_palaceYardProblem}"));
                return;
            }

            string problem = _palaceYardProblem ?? _palaceYardPlanner.Build(plan, _palaceYardPad.Height, _palaceYardPieces) ?? _palaceYardPlanner.FindConflict(_palaceYardPieces);
            if (problem == null && !_palaceYardPieces.TrueForAll(piece => _structureStreamer.IsLoaded(piece.ZoneX, piece.ZoneY))) problem = "둘레를 불러오는 중";
            if (problem == null && plan.NeedsPad)
            {
                // 땅은 놓을 수 있을 때만 고르고, 고른 땅에 맞춰 다시 짠다 (담의 높이와 기초의 깊이)
                problem = TryApplyPad(_palaceYardPad) ? _palaceYardPlanner.Build(plan, _palaceYardPad.Height, _palaceYardPieces) : "지형을 읽는 중";
            }
            if (problem != null)
            {
                _hudGroup.SetText("culled", $"{name}: 놓을 수 없음. {problem}");
                _palaceYardPieces.Clear();
                return;
            }

            int felled = plan.NeedsPad ? FellPalaceYard(plan) : 0;
            foreach (Piece piece in _palaceYardPieces) _structures.Add(piece);
            _hudGroup.SetText("culled", $"{name} 놓음. 조각 {_palaceYardPieces.Count}개" + (felled > 0 ? $", 나무 {felled}그루 벰" : "") + " (Shift + 클릭 = 지우기)");
            _palaceYardPieces.Clear();
            _palaceYardPlan = null;
        }

        /// <summary>겨눈 곳에서 두를 네모와 고를 땅을 구한다.</summary>
        private void AimPalaceYard(Camera camera, PalaceYardForm form)
        {
            Vertex3f origin = GetAimOrigin(camera);
            Piece target = _piecePicker.Pick(origin, camera.Forward, PALACE_YARD_DISTANCE, out Building building);
            if (building != null && !IsPalaceBuilding(building)) building = null;
            GetHorizontalForward(camera, out float dirX, out float dirY);
            PalaceYardPlan plan = _palaceYardPlanner.Aim(form, target, building, origin.x, origin.y,
                origin.x + dirX * PALACE_YARD_FRONT, origin.y + dirY * PALACE_YARD_FRONT, _palaceYardCountX, _palaceYardCountY);

            _palaceYardPlan = plan;
            _palaceYardTick = Environment.TickCount;
            _palaceYardProblem = null;
            if (!plan.NeedsPad) return;

            plan.GetPad(out double centerX, out double centerY, out double halfX, out double halfY);
            Vertex3f center = plan.At(centerX, centerY, 0.0f);
            TerrainPad pad = new TerrainPad(PadMode.Level, center.x, center.y, plan.Yaw, (float)halfX * KoreaPieces.KAN, (float)halfY * KoreaPieces.KAN, 0.0f);
            if (plan.HallGroundZ.HasValue && form == PalaceYardForm.Corridor) pad = pad.WithHeight(plan.HallGroundZ.Value);
            else if (_terrainStreamer.NearZoneStreamer.TryGetPadAverage(pad, out float average)) pad = pad.WithHeight(average);
            else _palaceYardProblem = "지형 높이가 없음";
            _palaceYardPad = pad;
            _palaceYardProblem = _palaceYardProblem ?? GetPadProblem(pad, out _);
        }

        /// <summary>궁의 부재로 지은 건물인가</summary>
        private static bool IsPalaceBuilding(Building building)
        {
            foreach (Piece piece in building.Blueprint.Pieces)
                if (KoreaPieces.IsPalace(piece.Kind)) return true;
            return false;
        }

        /// <summary>고른 땅의 나무를 벤다. 벤 그루 수</summary>
        private int FellPalaceYard(PalaceYardPlan plan)
        {
            return _terrainStreamer.NearTreeStreamer?.FellInside(new GroundRect
            {
                X = _palaceYardPad.X, Y = _palaceYardPad.Y, Cos = (float)Math.Cos(plan.Yaw), Sin = (float)Math.Sin(plan.Yaw), HalfX = _palaceYardPad.HalfX, HalfY = _palaceYardPad.HalfY
            }) ?? 0;
        }

        /// <summary>두를 네모와 문의 자리를 줄로 보인다. 회랑은 안쪽 기둥 줄도 보인다</summary>
        private void AddPalaceYardLines(PalaceYardPlan plan, Vertex3f color)
        {
            float gateHeight = plan.HasGreatGate ? PalaceFortPieces.FORT_HEIGHT : 6.3f;     // 문의 공포나 육축의 높이 (m)
            bool isCorridor = plan.Form == PalaceYardForm.Corridor;
            float height = isCorridor ? 3.9f : PalaceYardPieces.FENCE_HEIGHT;
            Func<double, double, float, Vertex3f> at = (x, y, raise) =>
            {
                Vertex3f point = plan.At(x, y, 0.0f);
                float ground = isCorridor ? _palaceYardPad.Height : _terrainStreamer.SampleZoneHeight(point.x, point.y) ?? 0.0f;
                return new Vertex3f(point.x, point.y, ground + raise);
            };
            Action<Vertex3f, Vertex3f> line = (from, to) => _padLines.Add(new MarkerLine { From = from, To = to, Color = color });

            for (int inset = 0; inset <= (isCorridor ? 2 : 0) && plan.Form != PalaceYardForm.GreatGate; inset += 2)
                for (int k = 0; k < 4; k++)
                {
                    int count = plan.GetCount(k);
                    Vertex3f previous = new Vertex3f();
                    for (int i = inset; i <= count - inset; i += 2)
                    {
                        plan.GetSidePoint(k, i, inset, out double x, out double y);
                        Vertex3f point = at(x, y, height);
                        if (i > inset) line(previous, point);
                        previous = point;
                        if (i == inset) line(at(x, y, 0.0f), point);
                    }
                }

            // 문
            double gate0 = plan.GateStart, gate1 = gate0 + plan.GateCount, front = isCorridor ? 0.0 : plan.HasGreatGate ? -2.0 : -1.0, back = plan.HasGreatGate ? 2.0 : front + 2.0;
            Vertex3f[] corners = { at(gate0, front, gateHeight), at(gate1, front, gateHeight), at(gate1, back, gateHeight), at(gate0, back, gateHeight) };
            for (int i = 0; i < 4; i++)
            {
                line(corners[i], corners[(i + 1) % 4]);
                line(corners[i], new Vertex3f(corners[i].x, corners[i].y, corners[i].z - gateHeight));
            }
        }

        /// <summary>Shift 를 누르고 있을 때: 지울 회랑이나 궁담을 보여 주고 지우기 요청을 처리한다.</summary>
        private void UpdatePalaceYardRemoving(Camera camera, bool isRequested)
        {
            _palaceYardPlan = null;
            Piece target = _piecePicker.Pick(GetAimOrigin(camera), camera.Forward, PALACE_YARD_DISTANCE, out _);
            _palaceYardPlanner.Collect(target, _palaceYardPieces);
            if (!isRequested)
            {
                foreach (Piece piece in _palaceYardPieces)
                    if (piece.Kind == PalaceRoofPieces.Ridge || piece.Kind == PalaceYardPieces.Fence || piece.Kind == PalaceFortPieces.Parapet) AddRidgeMarker(piece, PAD_COLOR_RESTORE);
            }
            else if (_palaceYardPieces.Count == 0)
            {
                _hudGroup.SetText("culled", "지울 회랑이나 궁담이 없음. 화면 가운데로 겨눠야 한다");
            }
            else
            {
                foreach (Piece piece in _palaceYardPieces) _structures.Remove(piece);
                _hudGroup.SetText("culled", $"두른 것 지움 (조각 {_palaceYardPieces.Count}개). 고른 땅은 그대로 남는다");
            }
            _palaceYardPieces.Clear();
        }

        /// <summary>조각의 윗면 가운데에 가로 방향의 줄을 긋는다.</summary>
        private void AddRidgeMarker(Piece piece, Vertex3f color)
        {
            float x = piece.ZoneX * (float)_structures.ZoneSize + piece.LocalX, y = piece.ZoneY * (float)_structures.ZoneSize + piece.LocalY;
            float dx = (float)Math.Cos(piece.Yaw) * piece.Width * 0.5f, dy = (float)Math.Sin(piece.Yaw) * piece.Width * 0.5f, z = piece.TopZ + PAD_LINE_RAISE;
            _padLines.Add(new MarkerLine { From = new Vertex3f(x - dx, y - dy, z), To = new Vertex3f(x + dx, y + dy, z), Color = color });
        }

        // ── 정적함수 ─────────────────────────────────────────────────

        private static string GetYardName(PalaceYardForm form)
        {
            switch (form)
            {
                case PalaceYardForm.Corridor: return "회랑";
                case PalaceYardForm.Fence: return "궁담";
                case PalaceYardForm.GreatFence: return "궁담과 궁문";
                default: return "궁문";
            }
        }
    }
}
