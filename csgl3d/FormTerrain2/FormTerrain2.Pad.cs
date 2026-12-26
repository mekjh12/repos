using Common;
using Common.Abstractions;
using OpenGL;
using Structures;
using System;
using System.Collections.Generic;
using Terrain.Edit;
using Terrain.Streamer;

namespace csgl3d
{
    // 터 닦기의 폼 쪽 연결. 땅을 고르는 일은 Terrain 의 ZoneStreamer.Pad.cs, 비탈의 모양은 TerrainPad.cs 에 있다
    // 손으로 닦기: 핫바 1 도구에서 터 닦기를 고르고 왼쪽 클릭. 캐릭터가 선 땅의 높이로 앞의 네모를 고른다. 걸어 나가며 이어서 누르면 같은 높이로 넓어진다
    //   Ctrl + 휠 = 크기, Ctrl + Shift + 휠 = 방향, Shift + 클릭 = 원래 땅으로 되돌리기
    // 집과 함께 닦기: 도면을 고르고 Shift 를 누른 채 클릭. 깎는 흙과 돋우는 흙이 같아지는 높이로 집터를 고르고 그 위에 집을 놓는다
    // 놓일 자리는 말뚝과 줄로 보인다. 아랫줄 = 지금 땅, 윗줄 = 고를 높이. 하늘색 = 닦기, 노랑 = 되돌리기, 빨강 = 할 수 없음
    // 이미 있는 구조물이 선 땅은 바꾸지 않는다. 네모 안의 나무는 베고, 둘레의 나무는 바뀐 땅에 맞춰 선다
    public partial class FormTerrain2
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const int PAD_SIZE_MIN = 4;                 // 손으로 닦는 터의 가장 작은 한 변 (m)
        private const int PAD_SIZE_MAX = 24;                // 손으로 닦는 터의 가장 큰 한 변 (m)
        private const int PAD_SIZE_STEP = 2;                // 휠 한 칸에 바꾸는 크기 (m)
        private const float PAD_MAX_CHANGE = 6.0f;          // 한 번에 깎거나 돋울 수 있는 높이 (m). 이보다 크면 비탈이 원래 땅에 닿지 못한다
        private const float PAD_FEET_INSIDE = 1.5f;         // 캐릭터의 발이 네모의 변에서 안으로 들어와 있는 거리 (m). 지형 칸의 대각선(1.4 m)보다 커야 발밑까지 평평하다
        private const float PAD_HOUSE_MARGIN = 1.5f;        // 집과 함께 닦을 때 집의 둘레에 더하는 폭 (m)
        private const float PAD_KEEP_REACH = 3.5f;          // 터의 끝에서 이만큼 더 떨어진 구조물까지 지킨다 (m)
        private const float PAD_POST_GAP = 4.0f;            // 말뚝 사이의 거리 (m)
        private const float PAD_POST_HEIGHT = 0.7f;         // 말뚝이 땅과 줄 위로 나오는 높이 (m)
        private const float PAD_LINE_RAISE = 0.05f;         // 줄을 땅에서 띄우는 높이 (m)
        private static readonly Vertex3f PAD_COLOR_RESTORE = new Vertex3f(1.0f, 0.8f, 0.1f);     // 되돌릴 자리의 색

        // ── 멤버변수 ─────────────────────────────────────────────────
        private readonly List<MarkerLine> _padLines = new List<MarkerLine>(256);     // 닦을 자리의 말뚝과 줄. 비어 있으면 그리지 않는다
        private readonly List<GroundRect> _padKeeps = new List<GroundRect>();        // 땅을 바꾸지 않을 자리 (재사용)
        private int _padSize = 8;                                                    // 손으로 닦는 터의 한 변 (m)

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>핫바에서 터 닦기를 골랐는가</summary>
        private bool IsPadSelected()
        {
            return _uiHotbar?.GetSlot(_uiHotbar.SelectedIndex)?.ItemId == ITEM_PAD;
        }

        /// <summary>손으로 닦는 터의 크기를 휠 칸 수만큼 바꾼다.</summary>
        private void ChangePadSize(int notches)
        {
            _padSize = Math.Max(PAD_SIZE_MIN, Math.Min(PAD_SIZE_MAX, _padSize + notches * PAD_SIZE_STEP));
            _hudGroup.SetText("culled", $"터의 크기 {_padSize} × {_padSize} m");
        }

        /// <summary>닦을 자리를 보여 주고 터 닦기 요청을 처리한다. 핫바에서 터 닦기를 골랐을 때만 부른다.</summary>
        private void UpdatePadLeveling(Camera camera, PadMode mode, bool isRequested)
        {
            string name = mode == PadMode.Level ? "터 닦기" : "땅 되돌리기";
            Vertex3f pivot = camera.PivotPosition;
            float? ground = _terrainStreamer.SampleZoneHeight(pivot.x, pivot.y);
            if (!ground.HasValue)
            {
                if (isRequested) _hudGroup.SetText("culled", $"{name}: 지형 높이가 없음");
                return;
            }

            // 어느 방향이든 발이 네모의 가까운 변 바로 안에 오게 둔다
            GetHorizontalForward(camera, out float dirX, out float dirY);
            float yaw = _structureYawDegree * (float)Math.PI / 180.0f, half = _padSize * 0.5f;
            float cos = (float)Math.Cos(yaw), sin = (float)Math.Sin(yaw);
            float distance = (half - PAD_FEET_INSIDE) / Math.Max(Math.Abs(dirX * cos + dirY * sin), Math.Abs(-dirX * sin + dirY * cos));
            TerrainPad pad = new TerrainPad(mode, pivot.x + dirX * distance, pivot.y + dirY * distance, yaw, half, half, ground.Value);

            string problem = GetPadProblem(pad, out PadResult result);
            AddPadLines(pad, problem != null ? ERASE_COLOR : mode == PadMode.Level ? PREVIEW_COLOR_SNAP : PAD_COLOR_RESTORE);
            if (!isRequested) return;

            if (problem == null && !TryApplyPad(pad)) problem = "지형을 읽는 중";
            if (problem != null)
            {
                _hudGroup.SetText("culled", $"{name}: 할 수 없음. {problem}");
                return;
            }
            if (mode == PadMode.Restore)
            {
                _hudGroup.SetText("culled", $"땅 되돌림 {_padSize} × {_padSize} m");
                return;
            }

            int felled = _terrainStreamer.NearTreeStreamer?.FellInside(new GroundRect { X = pad.X, Y = pad.Y, Cos = cos, Sin = sin, HalfX = half, HalfY = half }) ?? 0;
            _hudGroup.SetText("culled", $"터 닦음 {_padSize} × {_padSize} m, 깎기 {result.Cut:F1} m, 돋우기 {result.Fill:F1} m"
                + (felled > 0 ? $", 나무 {felled}그루 벰" : "") + " (Shift + 클릭 = 되돌리기)");
        }

        /// <summary>
        /// 도면을 고르고 Shift 를 누르고 있을 때: 닦을 집터와 그 위의 집을 보여 주고, 요청이 있으면 터를 닦고 집을 놓는다.
        /// </summary>
        private void UpdateBuildingOnPad(Blueprint blueprint, float x, float y, float yaw, bool isPlaceRequested)
        {
            _canPlaceBuilding = false;
            if (!TryCreateHousePad(blueprint, x, y, yaw, out TerrainPad pad))
            {
                if (isPlaceRequested) _hudGroup.SetText("culled", $"{blueprint.Name}: 놓을 수 없음. 지형 높이가 없음");
                return;
            }

            _canPlaceBuilding = _buildingPlacer.TryCreateOnLevel(blueprint, x, y, yaw, pad.Height, out _buildingPreview, out string problem);
            if (_canPlaceBuilding) problem = GetPadProblem(pad, out _);
            _canPlaceBuilding = problem == null;
            AddPadLines(pad, _canPlaceBuilding ? PREVIEW_COLOR_SNAP : ERASE_COLOR);
            if (!isPlaceRequested) return;

            if (_canPlaceBuilding && !TryApplyPad(pad)) problem = "지형을 읽는 중";
            // 이웃 집이 선 땅은 그대로이므로, 고른 땅을 다시 읽어 기초의 깊이를 정한다
            if (problem != null || !_buildingPlacer.TryCreate(blueprint, x, y, yaw, out _buildingPreview, out problem))
            {
                _canPlaceBuilding = false;
                _hudGroup.SetText("culled", $"{blueprint.Name}: 놓을 수 없음. {problem}");
                return;
            }
            _structures.AddBuilding(_buildingPreview);
            _hudGroup.SetText("culled", $"터를 닦고 {blueprint.Name} 놓음 (둘레에 건물 {_structures.BuildingCount}채)");
        }

        /// <summary>터를 닦으면 도면을 그 자리에 놓을 수 있는가</summary>
        private bool CanPlaceOnPad(Blueprint blueprint, float x, float y, float yaw)
        {
            return TryCreateHousePad(blueprint, x, y, yaw, out TerrainPad pad)
                && _buildingPlacer.TryCreateOnLevel(blueprint, x, y, yaw, pad.Height, out _, out _)
                && GetPadProblem(pad, out _) == null;
        }

        /// <summary>집보다 조금 큰 터를 만든다. 높이는 깎는 흙과 돋우는 흙이 같아지는 곳이다. 지형 높이가 없으면 false.</summary>
        private bool TryCreateHousePad(Blueprint blueprint, float x, float y, float yaw, out TerrainPad pad)
        {
            pad = new TerrainPad(PadMode.Level, x, y, yaw, blueprint.Width * 0.5f + PAD_HOUSE_MARGIN, blueprint.Depth * 0.5f + PAD_HOUSE_MARGIN, 0.0f);
            if (!_terrainStreamer.NearZoneStreamer.TryGetPadAverage(pad, out float height)) return false;

            pad = pad.WithHeight(height);
            return true;
        }

        /// <summary>터를 닦을 수 없는 까닭. 닦을 수 있으면 null.</summary>
        /// <param name="pad">터</param>
        /// <param name="result">얼마나 깎고 돋우는가</param>
        private string GetPadProblem(TerrainPad pad, out PadResult result)
        {
            if (!_terrainStreamer.NearZoneStreamer.TryMeasurePad(pad, out result)) return "지형 높이가 없음";
            if (!IsPadStructuresLoaded(pad)) return "구조물을 읽는 중";
            if (pad.Mode == PadMode.Restore) return null;
            if (result.Cut > PAD_MAX_CHANGE) return $"{result.Cut:F1} m 를 깎아야 함 (최대 {PAD_MAX_CHANGE:F0} m)";
            if (result.Fill > PAD_MAX_CHANGE) return $"{result.Fill:F1} m 를 돋워야 함 (최대 {PAD_MAX_CHANGE:F0} m)";
            return null;
        }

        /// <summary>터가 닿는 존의 구조물을 모두 읽었는가. 읽지 않은 집의 땅을 바꾸면 안 된다</summary>
        private bool IsPadStructuresLoaded(TerrainPad pad)
        {
            float reach = pad.Radius + PAD_KEEP_REACH;     // 존 하나보다 작으므로 네 귀퉁이만 보면 된다
            for (int i = 0; i < 4; i++)
            {
                _terrainStreamer.GetZoneCoord(pad.X + ((i & 1) == 0 ? -reach : reach), pad.Y + ((i & 2) == 0 ? -reach : reach), out int zoneX, out int zoneY);
                if (!_structureStreamer.IsLoaded(zoneX, zoneY)) return false;
            }
            return true;
        }

        /// <summary>구조물이 선 땅을 빼고 터를 닦는다. 지형이 올라와 있지 않으면 false.</summary>
        private bool TryApplyPad(TerrainPad pad)
        {
            _padKeeps.Clear();
            _structureGroundCover.CollectBases(pad.X, pad.Y, pad.Radius + PAD_KEEP_REACH, _padKeeps);
            return _terrainStreamer.NearZoneStreamer.ApplyPad(pad, _padKeeps);
        }

        /// <summary>닦을 자리를 말뚝과 줄로 보인다. 되돌릴 때는 고를 높이가 없으므로 땅에 붙은 줄만 있다.</summary>
        private void AddPadLines(TerrainPad pad, Vertex3f color)
        {
            for (int side = 0; side < 4; side++)
            {
                // 네 변을 차례로 돈다: (-1,-1) -> (1,-1) -> (1,1) -> (-1,1)
                float u0 = side == 0 || side == 3 ? -1.0f : 1.0f, v0 = side < 2 ? -1.0f : 1.0f;
                float u1 = side < 2 ? 1.0f : -1.0f, v1 = side == 0 || side == 3 ? -1.0f : 1.0f;
                float length = 2.0f * (side % 2 == 0 ? pad.HalfX : pad.HalfY);
                int posts = Math.Max(1, (int)Math.Round(length / PAD_POST_GAP)), stepsPerPost = Math.Max(1, (int)Math.Ceiling(length / posts));
                int steps = posts * stepsPerPost;

                Vertex3f previous = new Vertex3f();
                for (int i = 0; i <= steps; i++)
                {
                    float t = i / (float)steps;
                    pad.ToWorld(u0 + (u1 - u0) * t, v0 + (v1 - v0) * t, out float x, out float y);
                    float z = (_terrainStreamer.SampleZoneHeight(x, y) ?? pad.Height) + PAD_LINE_RAISE;
                    Vertex3f point = new Vertex3f(x, y, z);
                    if (i > 0) _padLines.Add(new MarkerLine { From = previous, To = point, Color = color });
                    previous = point;

                    if (i % stepsPerPost != 0 || i == steps) continue;     // 변의 끝 말뚝은 다음 변의 첫 말뚝이다
                    float bottom = pad.Mode == PadMode.Level ? Math.Min(z, pad.Height) : z, top = pad.Mode == PadMode.Level ? Math.Max(z, pad.Height) : z;
                    _padLines.Add(new MarkerLine { From = new Vertex3f(x, y, bottom), To = new Vertex3f(x, y, top + PAD_POST_HEIGHT), Color = color });
                }
                if (pad.Mode == PadMode.Restore) continue;

                pad.ToWorld(u0, v0, out float x0, out float y0);
                pad.ToWorld(u1, v1, out float x1, out float y1);
                float height = pad.Height + PAD_LINE_RAISE * 2.0f;
                _padLines.Add(new MarkerLine { From = new Vertex3f(x0, y0, height), To = new Vertex3f(x1, y1, height), Color = color });
            }
        }
    }
}