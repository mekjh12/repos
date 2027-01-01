using Common.Abstractions;
using Landscape;
using OpenGL;
using Structures;
using System;

namespace csgl3d
{
    // 손으로 세우는 절벽의 폼 쪽 연결. 모양과 메시는 Structures/Cliff 가 만든다
    // 핫바 6 바위와 절벽에서 바위벽, 봉우리, 돌기둥을 고르고 왼쪽 클릭. 캐릭터 앞의 땅 위에 솟는다. 평지에도 비탈에도 세울 수 있다
    //   Ctrl + 휠 = 크기, Ctrl + Shift + 휠 = 방향, Shift + 클릭 = 겨눈 절벽 지우기 (저절로 생긴 절벽은 지우지 못한다)
    //   길, 집, 담장, 논밭에 걸린 곳에는 솟지 않는다. 자리 안의 나무는 벤다
    //   하늘색 줄 = 놓일 자리 (아랫줄 = 땅, 윗줄 = 높이의 어림), 노랑 = 지울 절벽, 빨강 = 놓을 수 없음. 놓은 뒤에는 메시가 나올 때까지 줄이 남는다
    // 놓거나 지우면 바로 저장한다 (Saves\{지형 이름}\cliffs\cliffs.txt). 저절로 생기는 절벽은 테마의 crags, cragSlope 가 정한다
    public partial class FormTerrain2
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const string CRAG_SAVE_FOLDER = "cliffs";       // 손으로 세운 절벽을 저장하는 폴더 (Saves/지형 이름 아래)
        private const string CRAG_SAVE_FILE = "cliffs.txt";     // 그 폴더의 파일
        private const int CRAG_SCALE_STEP = 10;                 // 휠 한 칸에 바꾸는 크기 (%)
        private const float CRAG_PLACE_GAP = 3.0f;              // 캐릭터와 놓을 절벽의 가장자리 사이의 거리 (m)
        private const float CRAG_REMOVE_REACH = 120.0f;         // 지울 절벽을 겨눌 수 있는 거리 (m)
        private const int CRAG_LINE_STEPS = 32;                 // 둘레의 줄을 나누는 수

        // ── 멤버변수 ─────────────────────────────────────────────────
        private int _cragScalePercent = 100;                    // 놓을 절벽의 크기 (%)
        private Crag _cragPending;                              // 방금 놓아 메시를 기다리는 절벽 (없으면 null)

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>핫바에서 고른 절벽의 종류. 절벽이 아니면 null.</summary>
        private CragKind? GetSelectedCragKind()
        {
            int itemId = GetSelectedItem();
            return itemId >= ITEM_CRAG && itemId < ITEM_CRAG + CRAG_LABELS.Length ? (CragKind)(itemId - ITEM_CRAG + 1) : (CragKind?)null;
        }

        /// <summary>놓을 절벽의 크기를 휠 칸 수만큼 바꾼다.</summary>
        private void ChangeCragScale(int notches)
        {
            _cragScalePercent = Math.Max(Crag.SCALE_MIN, Math.Min(Crag.SCALE_MAX, _cragScalePercent + notches * CRAG_SCALE_STEP));
            _hudGroup.SetText("culled", $"놓을 절벽의 크기 {_cragScalePercent}%  (Ctrl + Shift + 휠 = 방향)");
        }

        /// <summary>방금 놓은 절벽의 메시가 나올 때까지 자리를 보여 준다. 무엇을 골랐든 매 프레임 부른다.</summary>
        private void UpdateCragPending()
        {
            if (_cragPending == null) return;

            if (_cliffs.IsPending(_cragPending.X, _cragPending.Y)) AddCragLines(_cragPending, PREVIEW_COLOR_FREE);
            else _cragPending = null;
        }

        /// <summary>놓일 자리를 보여 주고 놓기 요청을 처리한다.</summary>
        private void UpdateCragPlacing(Camera camera, CragKind kind, bool isRequested)
        {
            // 어느 방향이든 캐릭터가 바위에 파묻히지 않게 앞으로 띄운다
            Vertex3f pivot = GetAimOrigin(camera);
            GetHorizontalForward(camera, out float dirX, out float dirY);
            Crag size = new Crag(kind, 0.0f, 0.0f, 0.0f, _structureYawDegree, _cragScalePercent);
            float yaw = _structureYawDegree * (float)Math.PI / 180.0f, cos = (float)Math.Cos(yaw), sin = (float)Math.Sin(yaw);
            float distance = (Math.Abs(dirX * cos + dirY * sin) * size.Width + Math.Abs(-dirX * sin + dirY * cos) * size.Depth) * 0.5f + CRAG_PLACE_GAP;
            float x = pivot.x + dirX * distance, y = pivot.y + dirY * distance;

            float? ground = _terrainStreamer.SampleZoneHeight(x, y);
            string problem = !ground.HasValue ? "지형 높이가 없음" : _cliffs.Strength <= 0.0f ? "이 테마는 절벽을 만들지 않음 (crags 가 0)" : null;
            if (ground.HasValue) AddCragLines(new Crag(kind, x, y, ground.Value, _structureYawDegree, _cragScalePercent), problem == null ? PREVIEW_COLOR_SNAP : ERASE_COLOR);
            if (!isRequested) return;

            if (problem != null)
            {
                _hudGroup.SetText("culled", $"{Crag.GetName(kind)}: 놓을 수 없음. {problem}");
                return;
            }
            Crag crag = new Crag(kind, x, y, ground.Value, _structureYawDegree, _cragScalePercent);
            string failure = _cliffs.Crags.Add(crag);
            _cragPending = crag;
            int felled = _terrainStreamer.NearTreeStreamer?.FellInside(new GroundRect
            {
                X = crag.X,
                Y = crag.Y,
                Cos = cos,
                Sin = sin,
                HalfX = crag.Width * 0.5f,
                HalfY = crag.Depth * 0.5f
            }) ?? 0;
            _hudGroup.SetText("culled", $"{crag.Name} 놓음 {crag.Width:F0} × {crag.Depth:F0} m, 높이 {crag.Height:F0} m" + (felled > 0 ? $", 나무 {felled}그루 벰" : "")
                + (failure == null ? " (Shift + 클릭 = 지우기)" : $". 저장하지 못함: {failure}"));
        }

        /// <summary>Shift 를 누르고 있을 때: 지울 절벽을 보여 주고 지우기 요청을 처리한다.</summary>
        private void UpdateCragRemoving(Camera camera, bool isRequested)
        {
            Crag crag = PickCrag(camera);
            if (crag != null) AddCragLines(crag, PAD_COLOR_RESTORE);
            if (!isRequested) return;

            if (crag == null)
            {
                _hudGroup.SetText("culled", "지울 절벽이 없음. 손으로 세운 절벽을 화면 가운데로 겨눠야 한다");
                return;
            }
            string failure = _cliffs.Crags.Remove(crag);
            if (_cragPending == crag) _cragPending = null;
            _hudGroup.SetText("culled", $"{crag.Name} 지움" + (failure == null ? "" : $". 저장하지 못함: {failure}"));
        }

        /// <summary>시선이 처음 닿는, 손으로 세운 절벽. 땅에 먼저 닿으면 null.</summary>
        private Crag PickCrag(Camera camera)
        {
            const float STEP = 0.5f;        // 시선을 따라 살피는 간격 (m)
            Vertex3f from = GetAimOrigin(camera), forward = camera.Forward;
            for (float t = 0.0f; t < CRAG_REMOVE_REACH; t += STEP)
            {
                float x = from.x + forward.x * t, y = from.y + forward.y * t, z = from.z + forward.z * t;
                Crag crag = _cliffs.Crags.Find(x, y);
                if (crag != null && z < crag.Base + crag.Height) return crag;

                float? ground = _terrainStreamer.SampleZoneHeight(x, y);
                if (!ground.HasValue || z <= ground.Value) return null;
            }
            return null;
        }

        /// <summary>절벽의 둘레를 땅과 윗면에 줄로 보이고, 사이에 말뚝을 세운다.</summary>
        private void AddCragLines(Crag crag, Vertex3f color)
        {
            Vertex3f previous = new Vertex3f(), previousTop = new Vertex3f();
            for (int i = 0; i <= CRAG_LINE_STEPS; i++)
            {
                crag.GetOutline(i / (float)CRAG_LINE_STEPS, out float x, out float y);
                float z = (_terrainStreamer.SampleZoneHeight(x, y) ?? crag.Base) + PAD_LINE_RAISE;
                Vertex3f point = new Vertex3f(x, y, z), top = new Vertex3f(x, y, Math.Max(z, crag.Base + crag.Height));
                if (i > 0)
                {
                    _padLines.Add(new MarkerLine { From = previous, To = point, Color = color });
                    _padLines.Add(new MarkerLine { From = previousTop, To = top, Color = color });
                }
                if (i % 4 == 0) _padLines.Add(new MarkerLine { From = point, To = top, Color = color });
                previous = point;
                previousTop = top;
            }
        }
    }
}
