using Structures;
using OpenGL;
using System;

namespace KoreaVillage
{
    // 다리의 부재: 디딤돌, 섶다리의 상판과 다리, 나루터의 판과 말뚝
    // 조각은 늘 수평이고 크기가 같으므로, 물에 잠기는 부분은 넉넉히 길게 만들어 강바닥에 묻는다
    public sealed partial class KoreaPieceBuilder
    {
        private static readonly int[] LOG_SIDES = { 7, 5, 4, 3 };           // LOD 마다 통나무의 둘레를 나누는 수
        private static readonly int[] DECK_COLUMNS = { 8, 4, 2, 1 };        // LOD 마다 상판의 길이를 나누는 수
        private static readonly int[] TWIG_COUNTS = { 26, 13, 0, 0 };       // LOD 마다 상판의 한쪽으로 나온 솔가지의 수
        private static readonly Vertex3f DECK_SOIL = new Vertex3f(0.56f, 0.64f, 0.74f);         // 상판에 덮은 흙. 황토 흙벽의 그림에서 누런 기를 뺀다
        private static readonly Vertex3f DECK_BRUSH = new Vertex3f(0.52f, 0.50f, 0.32f);        // 흙 밑의 섶
        private static readonly Vertex3f PINE_TWIG = new Vertex3f(0.42f, 0.55f, 0.26f);         // 솔가지
        private static readonly Vertex3f BRIDGE_LOG = new Vertex3f(0.88f, 1.08f, 1.20f);        // 비바람에 바랜 통나무. 기둥 그림에서 붉은 기를 뺀다

        /// <summary>디딤돌: 윗면이 평평하고 모서리가 닳은 돌기둥. 아래는 물속에 잠긴다</summary>
        private void BuildSteppingStone(PieceKind kind)
        {
            const float GAP = 0.05f;        // 부딪히는 크기보다 안으로 들어온 폭. 이만큼 사이가 벌어져 보인다 (m)
            float[] rings = { 0.80f, 0.0f, 0.94f, -0.035f, 1.0f, -0.12f, 1.05f, -0.5f, 1.12f, -kind.Thickness };        // 반지름의 비율과 높이를 번갈아 적은 것
            int sides = LATHE_SIDES[_lod], count = rings.Length / 2;
            float halfX = kind.Width * 0.5f - GAP, halfY = kind.Depth * 0.5f - 0.02f;

            uint first = (uint)VertexCount;
            AddStoneVertex(P(0.0f, 0.0f, 0.0f), AXIS_Z, 1.0f);
            for (int ring = 0; ring < count; ring++)
            {
                for (int k = 0; k < sides; k++)
                {
                    double angle = Math.PI * 2.0 * k / sides;
                    float c = (float)Math.Cos(angle), s = (float)Math.Sin(angle);
                    float square = 1.0f / (float)Math.Pow(Math.Pow(Math.Abs(c), 3.2) + Math.Pow(Math.Abs(s), 3.2), 1.0 / 3.2);        // 네모에 가까운 둥근 꼴
                    float bump = 1.0f + 0.045f * (float)Math.Sin(angle * 2.0 + 0.7) + 0.035f * (float)Math.Sin(angle * 5.0 + 2.1) - 0.05f;
                    float radius = rings[ring * 2] * square * bump;
                    Vertex3f normal = ring == 0 ? P(c * 0.15f, s * 0.15f, 1.0f) : ring == 1 ? P(c * 0.8f, s * 0.8f, 0.6f) : P(c, s, 0.08f);
                    AddStoneVertex(P(c * radius * halfX, s * radius * halfY, rings[ring * 2 + 1]), Normalize(normal), ring >= 3 ? 0.70f : 1.0f);
                }
            }
            for (int k = 0; k < sides; k++) AddTriangle(first, first + 1 + (uint)k, first + 1 + (uint)((k + 1) % sides));
            for (int ring = 0; ring + 1 < count; ring++)
            {
                uint high = first + 1 + (uint)(ring * sides), low = high + (uint)sides;
                for (int k = 0; k < sides; k++)
                {
                    uint a = (uint)k, b = (uint)((k + 1) % sides);
                    AddTriangle(high + a, low + a, low + b);
                    AddTriangle(high + a, low + b, high + b);
                }
            }
        }

        /// <summary>섶다리의 상판: 길게 놓은 통나무 위에 섶을 깔고 흙을 덮었다. 양옆으로 솔가지가 삐져나온다</summary>
        private void BuildBridgeDeck(PieceKind kind)
        {
            const float OVERHANG = 0.03f;       // 옆 상판과 이만큼 겹친다 (m)
            const float SOIL = 0.05f;           // 가장자리의 흙이 낮아진 높이 (m)
            const float BRUSH = 0.18f;          // 섶의 아랫면 (윗면에서, m)
            const float LOG = 0.058f;           // 통나무의 반지름 (m)
            int columns = DECK_COLUMNS[_lod];
            float half = kind.Width * 0.5f + OVERHANG, edge = kind.Depth * 0.5f;

            for (int side = -1; side <= 1; side += 2)
            {
                for (int i = 0; i < columns; i++)
                {
                    float x0 = -half + 2.0f * half * i / columns, x1 = -half + 2.0f * half * (i + 1) / columns;
                    float y0 = GetDeckEdge(x0, side, edge), y1 = GetDeckEdge(x1, side, edge);
                    float m0 = y0 * 0.55f, m1 = y1 * 0.55f;
                    AddSheet(P(x0, 0.0f, 0.0f), P(x1, 0.0f, 0.0f), P(x1, m1, -0.012f), P(x0, m0, -0.012f), DECK_SOIL, LAYER_MUD, AXIS_Z, AXIS_X);           // 밟아 다져진 흙
                    AddSheet(P(x0, m0, -0.012f), P(x1, m1, -0.012f), P(x1, y1, -SOIL), P(x0, y0, -SOIL), Shade(DECK_SOIL, 0.9f), LAYER_MUD, AXIS_Z, AXIS_X);
                    AddSheet(P(x0, y0, -SOIL), P(x1, y1, -SOIL), P(x1, y1 - side * 0.05f, -BRUSH), P(x0, y0 - side * 0.05f, -BRUSH), DECK_BRUSH, LAYER_BRUSH, P(0.0f, side, 0.2f), AXIS_X);
                }
                AddTwigs(side, half, edge, TWIG_COUNTS[_lod]);
                AddSheet(P(side * half, -edge * 0.92f, -SOIL), P(side * half, edge * 0.92f, -SOIL), P(side * half, edge * 0.86f, -BRUSH), P(side * half, -edge * 0.86f, -BRUSH), DECK_BRUSH, LAYER_BRUSH,
                    P(side, 0.0f, 0.0f), AXIS_Y);
            }
            AddSheet(P(-half, -edge * 0.9f, -BRUSH), P(half, -edge * 0.9f, -BRUSH), P(half, edge * 0.9f, -BRUSH), P(-half, edge * 0.9f, -BRUSH), Shade(DECK_BRUSH, 0.6f), LAYER_BRUSH, P(0.0f, 0.0f, -1.0f), AXIS_X);

            int logs = _lod >= 2 ? 2 : 5;
            for (int i = 0; i < logs; i++)
            {
                float y = edge * 0.80f * (2.0f * i / (logs - 1) - 1.0f), sway = 0.03f * (float)Math.Sin(i * 2.3f);
                AddLog(P(-half - 0.05f, y + sway, -BRUSH - LOG), P(half + 0.05f, y - sway, -BRUSH - LOG), LOG * (0.88f + 0.12f * (i % 3)), LOG * (1.0f - 0.10f * (i % 2)), Shade(BRIDGE_LOG, 0.80f + 0.07f * (i % 3)));
            }
        }

        /// <summary>섶다리의 다리: 가지가 갈라진 통나무 두 개를 박고 그 위에 멍에를 걸었다. 아래는 강바닥에 묻힌다</summary>
        private void BuildBridgeLeg(PieceKind kind)
        {
            const float BEAM = 0.075f;          // 멍에의 반지름 (m)
            const float POST = 0.070f;          // 기둥의 반지름 (m)
            const float FORK = 0.55f;           // 가지가 갈라지는 곳 (윗면에서, m)
            float half = kind.Depth * 0.5f;

            AddLog(P(0.02f, -half - 0.12f, -BEAM), P(-0.02f, half + 0.14f, -BEAM), BEAM * 1.05f, BEAM * 0.92f, BRIDGE_LOG);        // 멍에
            for (int side = -1; side <= 1; side += 2)
            {
                Vertex3f fork = P(side * 0.02f, side * half * 0.66f, -FORK);
                Vertex3f foot = P(side * 0.05f, side * half * 0.90f, -kind.Thickness);
                AddLog(foot, fork, POST * 1.15f, POST, Shade(BRIDGE_LOG, side < 0 ? 0.78f : 0.86f));
                if (_lod >= 2)
                {
                    AddLog(fork, P(0.0f, side * half * 0.62f, -BEAM), POST, POST * 0.8f, Shade(BRIDGE_LOG, 0.8f));
                    continue;
                }
                AddLog(fork, P(0.05f, side * half * 0.88f, -BEAM * 0.6f), POST * 0.85f, POST * 0.62f, Shade(BRIDGE_LOG, 0.82f));       // 두 갈래의 가지가 멍에를 받친다
                AddLog(fork, P(-0.05f, side * half * 0.38f, -BEAM * 0.6f), POST * 0.80f, POST * 0.58f, Shade(BRIDGE_LOG, 0.86f));
            }
        }

        /// <summary>나루터의 판: 멍에 두 줄 위에 널을 가로로 깔았다. 널마다 빛깔과 길이가 조금 다르다</summary>
        private void BuildLandingDeck(PieceKind kind)
        {
            const float PLANK = 0.055f;     // 널의 두께 (m)
            const float GAP = 0.016f;       // 널 사이 (m)
            const float STRINGER = 0.05f;   // 밑을 받치는 통나무의 반지름 (m)
            const float OVERHANG = 0.008f;  // 옆 판과 이만큼 겹친다 (m)
            int count = _lod == 0 ? 10 : _lod == 1 ? 5 : 1;
            float half = kind.Width * 0.5f + OVERHANG, edge = kind.Depth * 0.5f, pitch = kind.Width / count;

            for (int i = 0; i < count; i++)
            {
                float x0 = -kind.Width * 0.5f + i * pitch, x1 = x0 + pitch - (_lod == 0 ? GAP : 0.0f);
                if (count == 1) { x0 = -half; x1 = half; }
                float end = edge * (0.96f + 0.04f * (float)Math.Abs(Math.Sin(i * 2.7f)));       // 널의 끝이 들쭉날쭉하다
                float drop = _lod == 0 ? 0.004f * (float)Math.Abs(Math.Sin(i * 4.1f)) : 0.0f;
                AddBox(x0, x1, -end, end, -PLANK - drop, -drop, Shade(BRIDGE_LOG, 0.86f + 0.07f * (i % 3)), LAYER_WOOD, Faces.All, AXIS_Y, i * 0.37f);
            }
            if (_lod >= 2) return;
            for (int side = -1; side <= 1; side += 2)
            {
                float y = side * edge * 0.72f;
                AddLog(P(-half, y, -PLANK - STRINGER * 0.8f), P(half, y, -PLANK - STRINGER * 0.8f), STRINGER, STRINGER, Shade(BRIDGE_LOG, 0.75f));
            }
        }

        /// <summary>나루터의 말뚝: 판의 양옆에 통나무를 박고 멍에를 걸었다. 머리는 판 위로 올라온다. 조각의 윗면은 판의 밑면이다</summary>
        private void BuildLandingPile(PieceKind kind)
        {
            const float POST = 0.085f;      // 말뚝의 반지름 (m)
            const float HEAD = 0.52f;       // 멍에 윗면에서 말뚝 머리까지 (m). 판 위로는 0.38 m 이다
            const float BEAM = 0.065f;      // 멍에의 반지름 (m)
            float at = kind.Depth * 0.5f - POST - 0.01f;

            AddLog(P(0.0f, -at, -BEAM), P(0.0f, at, -BEAM), BEAM, BEAM, Shade(BRIDGE_LOG, 0.8f));
            for (int side = -1; side <= 1; side += 2)
                AddLog(P(0.0f, side * at, -kind.Thickness), P(side * 0.012f, side * at, HEAD), POST * 1.1f, POST * 0.9f, Shade(BRIDGE_LOG, side < 0 ? 0.80f : 0.88f));
        }

        /// <summary>상판의 가장자리. 곧지 않고 조금 들쭉날쭉하다</summary>
        private static float GetDeckEdge(float x, int side, float edge)
        {
            return side * edge * (0.95f + 0.035f * (float)Math.Sin(x * 5.3f + side * 1.7f) + 0.015f * (float)Math.Sin(x * 13.0f + side));
        }

        /// <summary>상판의 한쪽으로 삐져나온 솔가지. 흙 밑에서 나와 끝이 처진다</summary>
        private void AddTwigs(int side, float half, float edge, int count)
        {
            Random random = new Random(8200 + side);
            for (int i = 0; i < count; i++)
            {
                float x = -half + 2.0f * half * (i + (float)random.NextDouble()) / count;
                float length = 0.12f + 0.20f * (float)random.NextDouble(), lean = ((float)random.NextDouble() - 0.5f) * 0.24f;
                float width = (0.035f + 0.045f * (float)random.NextDouble()) * TWIG_COUNTS[0] / count, tone = 0.75f + 0.5f * (float)random.NextDouble();
                float y = side * edge * 0.90f, z = -0.07f - 0.07f * (float)random.NextDouble(), drop = 0.03f + 0.10f * (float)random.NextDouble();
                Vertex3f tip = P(x + lean, y + side * length, z - drop);
                AddSheet(P(x - width, y, z), P(x + width, y, z), P(tip.x + width * 0.45f, tip.y, tip.z), P(tip.x - width * 0.45f, tip.y, tip.z), Shade(PINE_TWIG, tone), LAYER_BRUSH, P(0.0f, side * 0.3f, 1.0f), P(0.0f, side, 0.0f));
            }
        }

        /// <summary>두 점을 잇는 통나무. 가까이에서는 양 끝을 막는다</summary>
        /// <param name="radius0">from 쪽의 반지름 (m)</param>
        /// <param name="radius1">to 쪽의 반지름 (m)</param>
        private void AddLog(Vertex3f from, Vertex3f to, float radius0, float radius1, Vertex3f color)
        {
            int sides = LOG_SIDES[_lod];
            float length = Length(Sub(to, from)), shift = 0.61f * _woodCount++;
            Vertex3f axis = Scale(Sub(to, from), 1.0f / length);
            Vertex3f right = Normalize(Cross(axis, Math.Abs(axis.z) < 0.9f ? AXIS_Z : AXIS_X)), up = Cross(right, axis);

            uint first = (uint)VertexCount;
            for (int end = 0; end < 2; end++)
            {
                Vertex3f center = end == 0 ? from : to;
                float radius = end == 0 ? radius0 : radius1;
                for (int k = 0; k <= sides; k++)
                {
                    double angle = Math.PI * 2.0 * k / sides;
                    Vertex3f normal = Add(Scale(right, (float)Math.Cos(angle)), Scale(up, (float)Math.Sin(angle)));
                    Vertex3f p = Add(center, Scale(normal, radius)), tangent = Cross(axis, normal);
                    float u = (float)angle * radius0 + shift;
                    AddVertex(p, color, normal, tangent, P(LAYER_WOOD, u - Dot(p, tangent), -end * length + Dot(p, axis)));       // 텍스처의 위쪽(결)이 통나무를 따라간다
                }
            }
            for (int k = 0; k < sides; k++)
            {
                uint a = first + (uint)k, b = a + (uint)sides + 1;
                AddTriangle(a, a + 1, b + 1);
                AddTriangle(a, b + 1, b);
            }
            if (_lod > 0) return;
            for (int end = 0; end < 2; end++)
            {
                uint rim = (uint)VertexCount;
                Vertex3f normal = end == 0 ? Scale(axis, -1.0f) : axis;
                for (int k = 0; k < sides; k++)
                {
                    double angle = Math.PI * 2.0 * k / sides;
                    Vertex3f offset = Add(Scale(right, (float)Math.Cos(angle)), Scale(up, (float)Math.Sin(angle)));
                    AddVertex(Add(end == 0 ? from : to, Scale(offset, end == 0 ? radius0 : radius1)), Shade(WOOD_LIGHT, 1.1f), normal, right, P(LAYER_WOOD, 0.0f, 0.0f));
                }
                for (int k = 1; k + 1 < sides; k++) AddTriangle(rim, rim + (uint)k, rim + (uint)k + 1);
            }
        }

        private void AddStoneVertex(Vertex3f p, Vertex3f normal, float tone)
        {
            Vertex3f tangent = normal.x * normal.x + normal.y * normal.y < 1.0e-6f ? AXIS_X : Normalize(P(-normal.y, normal.x, 0.0f));
            AddVertex(p, Shade(WHITE, tone), normal, tangent, P(LAYER_ROCK, 0.0f, 0.0f));
        }

    }
}
