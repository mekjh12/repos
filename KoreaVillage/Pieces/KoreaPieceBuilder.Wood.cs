using Structures;
using OpenGL;

namespace KoreaVillage
{
    // 난간과 홍살문의 메시
    public sealed partial class KoreaPieceBuilder
    {
        private static readonly Vertex3f RED = new Vertex3f(1.35f, 0.36f, 0.24f);      // 홍살문의 붉은 칠. 나무 색에 곱한다
        private static readonly Vertex3f RAIL = new Vertex3f(0.95f, 0.72f, 0.60f);     // 난간. 기둥보다 붉고 밝다

        /// <summary>난간: 짧은 기둥 사이에 궁판을 끼우고 둥근 난간대를 올린다</summary>
        private void BuildRailing(PieceKind kind)
        {
            const float POST = 0.045f;      // 짧은 기둥의 굵기 절반
            float half = kind.Width * 0.5f;
            float bottom = -kind.Thickness;

            if (_lod >= 2)
            {
                AddPanel(-half, half, 0.0f, bottom + 0.06f, bottom + 0.48f, RAIL, LAYER_WOOD);
                AddPanel(-half, half, 0.0f, -0.09f, 0.0f, RAIL, LAYER_WOOD);
                return;
            }

            Faces faces = _lod == 0 ? Faces.All : Faces.Front | Faces.Back | Faces.Top;
            AddWood(-half, half, -0.05f, 0.05f, bottom, bottom + 0.09f, RAIL, faces);              // 밑의 난간대
            AddWood(-half, half, -0.04f, 0.04f, bottom + 0.45f, bottom + 0.52f, RAIL, faces);      // 가운데 난간대
            AddWood(-half, half, -0.05f, 0.05f, -0.09f, 0.0f, RAIL, faces);                        // 손잡이

            for (int i = 0; i <= 4; i++)
            {
                float x = -half + kind.Width * i / 4;
                float x0 = i == 0 ? x : x - POST;       // 양 끝의 기둥은 반쪽이다. 옆 난간의 반쪽과 만나 하나가 된다
                float x1 = i == 4 ? x : x + POST;
                AddWood(x0, x1, -POST, POST, bottom, -0.09f, RAIL, _lod == 0 ? Faces.All : Faces.Sides);
                if (i == 4) break;

                float a = x + POST + 0.03f, b = x + kind.Width / 4 - POST - 0.03f;
                AddBox(a, b, -0.015f, 0.015f, bottom + 0.09f, bottom + 0.45f, WOOD_LIGHT, LAYER_GATE_PLANK, Faces.Front | Faces.Back);     // 궁판
                float middle = (a + b) * 0.5f;
                AddWood(middle - 0.05f, middle + 0.05f, -0.03f, 0.03f, bottom + 0.52f, -0.09f, RAIL, _lod == 0 ? Faces.All : Faces.Sides);  // 손잡이를 받치는 하엽
            }
        }

        /// <summary>홍살문: 붉은 기둥 두 개, 가로대 두 줄, 그 위로 솟은 살</summary>
        private void BuildRedGate(PieceKind kind)
        {
            const float POST = 0.15f;       // 기둥 굵기의 절반
            const float BEAM = 0.08f;       // 가로대 굵기의 절반
            const int SPIKES = 13;
            float half = kind.Width * 0.5f;
            float open = kind.OpeningWidth * 0.5f;
            float post = (half + open) * 0.5f;      // 기둥 가운데의 x
            float bottom = -kind.Thickness;
            float lower = -1.55f;                   // 아래 가로대의 가운데 높이
            float upper = -0.75f;                   // 위 가로대의 가운데 높이

            Faces faces = _lod == 0 ? Faces.All : Faces.Sides | Faces.Top;
            for (int side = -1; side <= 1; side += 2)
            {
                if (_lod >= 2) AddWood(side * post - POST, side * post + POST, -POST, POST, bottom, -0.3f, RED, Faces.Sides);
                else
                {
                    AddWood(side * post - POST, side * post + POST, -POST, POST, bottom + 0.25f, -0.3f, RED, faces);
                    AddBox(side * post - 0.24f, side * post + 0.24f, -0.24f, 0.24f, bottom, bottom + 0.25f, WHITE, LAYER_STONE_BASE, Faces.Sides | Faces.Top);
                }
            }

            if (_lod == 3)
            {
                // 살은 하나씩 보이지 않으므로 가로대와 함께 옅은 띠로 둔다
                AddPanel(-half, half, 0.0f, lower - BEAM, lower + BEAM, RED, LAYER_WOOD);
                AddPanel(-half, half, 0.0f, upper - BEAM, upper + BEAM, RED, LAYER_WOOD);
                return;
            }
            AddWood(-half - 0.15f, half + 0.15f, -BEAM, BEAM, lower - BEAM, lower + BEAM, RED, _lod == 2 ? Faces.Front | Faces.Back : Faces.All);
            AddWood(-half - 0.15f, half + 0.15f, -BEAM, BEAM, upper - BEAM, upper + BEAM, RED, _lod == 2 ? Faces.Front | Faces.Back : Faces.All);

            for (int i = 0; i < SPIKES; i++)
            {
                float x = -open + 0.15f + (kind.OpeningWidth - 0.3f) * i / (SPIKES - 1);
                bool isMiddle = i == SPIKES / 2;
                float top = isMiddle ? 0.0f : -0.25f;
                float width = isMiddle ? 0.05f : 0.03f;
                if (_lod == 2) AddPanel(x - width, x + width, 0.0f, lower - 0.25f, top, RED, LAYER_WOOD);
                else AddWood(x - width, x + width, -width, width, lower - 0.25f, top, RED, _lod == 0 ? Faces.All : Faces.Sides);
            }
        }
    }
}