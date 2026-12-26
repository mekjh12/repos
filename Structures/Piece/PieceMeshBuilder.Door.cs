using OpenGL;
using System;

namespace Structures
{
    // 여닫는 문의 문짝. 닫힌 모습으로 만들고, 꼭짓점마다 돌쩌귀의 자리와 활짝 열린 각도를 적어 둔다. 셰이더가 열린 만큼 돌린다 (inc_structure_door.glsl)
    public sealed partial class PieceMeshBuilder
    {
        private const float SWING_IN = (float)Math.PI * 0.5f;      // 안으로 열리는 널문과 사립문이 활짝 열린 각도 (라디안)
        private const float SWING_OUT = (float)Math.PI * 0.93f;    // 밖으로 열려 벽에 붙는 띠살문의 각도. 반 바퀴를 다 돌면 옆 기둥에 박힌다
        private const int SWING_STEPS = 8;                         // 문짝이 도는 자리를 잴 때 나누는 수

        /// <summary>띠살문 두 짝. 벽의 앞(-y)에 매달려 밖으로 열리고, 활짝 열면 벽 앞에 붙는다</summary>
        /// <param name="lintel">윗면에서 문짝의 위까지 (m)</param>
        private void AddPaperLeaves(PieceKind kind, float lintel)
        {
            const float GAP = 0.02f;            // 문짝의 위아래 틈 (m)
            const float PANEL = 0.45f;          // 아래쪽 궁판의 높이 (m)
            const float FRAME = 0.045f;         // 문틀의 너비 (m)
            const float THICK = 0.025f;         // 문틀 두께의 절반 (m)
            float open = kind.OpeningWidth * 0.5f;
            float front = -kind.Depth * 0.5f;
            float y = front + THICK + 0.005f;   // 닫힌 문짝의 가운데
            float bottom = -kind.Thickness + GAP;
            float top = -lintel - (_lod >= 2 ? 0.0f : 0.005f);

            for (int side = -1; side <= 1; side += 2)
            {
                float gap = _lod >= 2 ? 0.0f : 0.003f;      // 멀리서는 틈으로 뒤가 비쳐 보이지 않게 메운다
                float x0 = side < 0 ? -open + gap : gap;
                float x1 = side < 0 ? -gap : open - gap;
                _hinge = P(side * open, front - 0.015f, side * SWING_OUT);
                if (_lod >= 2)
                {
                    AddPanel(x0, x1, y, bottom, bottom + PANEL, Shade(WOOD_LIGHT, 0.95f), LAYER_WOOD);
                    AddPanel(x0, x1, y, bottom + PANEL, top, Shade(WHITE, 0.92f), LAYER_PAPER_DOOR);
                    continue;
                }
                AddBox(x0, x1, y - 0.012f, y + 0.012f, bottom + PANEL, top, WHITE, LAYER_PAPER_DOOR, Faces.Front | Faces.Back);
                AddWood(x0, x1, y - 0.018f, y + 0.018f, bottom, bottom + PANEL, WOOD_LIGHT);        // 궁판
                AddWood(x0, x0 + FRAME, y - THICK, y + THICK, bottom, top, WOOD);
                AddWood(x1 - FRAME, x1, y - THICK, y + THICK, bottom, top, WOOD);
                AddWood(x0 + FRAME, x1 - FRAME, y - THICK, y + THICK, top - FRAME, top, WOOD);
                AddWood(x0 + FRAME, x1 - FRAME, y - THICK, y + THICK, bottom + PANEL - FRAME * 0.5f, bottom + PANEL + FRAME * 0.5f, WOOD);
            }
            _hinge = P(0.0f, 0.0f, 0.0f);
        }

        /// <summary>널빤지 문 두 짝. 벽의 뒤(+y)에 매달려 안으로 열린다</summary>
        /// <param name="thickness">널의 두께 (m)</param>
        /// <param name="top">문짝 위의 높이 (메시 좌표, m)</param>
        /// <param name="bands">가로로 댄 띠장의 수</param>
        /// <param name="spacing">띠장 사이의 높이 (m)</param>
        private void AddPlankLeaves(PieceKind kind, float thickness, float top, int bands, float spacing)
        {
            const float FIRST = 0.42f;          // 바닥에서 첫 띠장까지 (m)
            float open = kind.OpeningWidth * 0.5f;
            float back = kind.Depth * 0.5f;
            float bottom = -kind.Thickness + 0.05f;

            for (int side = -1; side <= 1; side += 2)
            {
                float gap = _lod >= 2 ? 0.0f : 0.004f;      // 멀리서는 틈으로 뒤가 비쳐 보이지 않게 메운다
                float x0 = side < 0 ? -open + gap : gap;
                float x1 = side < 0 ? -gap : open - gap;
                _hinge = P(side * open, back, -side * SWING_IN);
                if (_lod >= 2)
                {
                    AddPanel(x0, x1, back - thickness * 0.5f, bottom, top, WHITE, LAYER_GATE_PLANK);
                    continue;
                }
                AddBox(x0, x1, back - thickness, back, bottom, top, WHITE, LAYER_GATE_PLANK);
                for (int k = 0; k < bands && _lod == 0; k++)
                {
                    float z = bottom + FIRST + k * spacing;
                    AddWood(x0 + 0.02f, x1 - 0.02f, back - thickness * 1.5f, back + thickness * 0.5f, z - 0.045f, z + 0.045f, WOOD);
                }
            }
            _hinge = P(0.0f, 0.0f, 0.0f);
        }

        /// <summary>꼭짓점이 지나는 자리를 몇 번으로 나눠 볼 것인가. 문짝이 아니면 0 (제자리만 본다)</summary>
        /// <param name="i">꼭짓점이 `_vertices` 에서 시작하는 자리</param>
        private int GetSwingSteps(int i)
        {
            return _vertices[i + FLOATS_PER_VERTEX - 1] != 0.0f ? SWING_STEPS : 0;
        }

        /// <summary>문을 step / `SWING_STEPS` 만큼 열었을 때 꼭짓점의 자리</summary>
        private void GetSwungPosition(int i, int step, out float x, out float y)
        {
            int hinge = i + FLOATS_PER_VERTEX - 3;
            double angle = _vertices[hinge + 2] * step / SWING_STEPS;
            float cos = (float)Math.Cos(angle), sin = (float)Math.Sin(angle);
            float dx = _vertices[i] - _vertices[hinge], dy = _vertices[i + 1] - _vertices[hinge + 1];
            x = _vertices[hinge] + dx * cos - dy * sin;
            y = _vertices[hinge + 1] + dx * sin + dy * cos;
        }
    }
}