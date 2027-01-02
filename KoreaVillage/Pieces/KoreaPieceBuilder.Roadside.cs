using Structures;
using OpenGL;
using System;

namespace KoreaVillage
{
    // 길가에 서는 것의 메시: 이정표 장승, 서낭당과 서낭대, 주막의 주등, 막돌 돌담
    public sealed partial class KoreaPieceBuilder
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private static readonly Vertex3f PAPER = new Vertex3f(1.12f, 1.08f, 0.96f);     // 등과 금줄의 한지. 회벽 색에 곱한다
        private static readonly Vertex3f[] FIVE_COLORS =    // 오색천 (청, 적, 황, 백, 녹). 회벽 색에 곱한다
        {
            new Vertex3f(0.20f, 0.36f, 0.82f), new Vertex3f(0.92f, 0.20f, 0.16f), new Vertex3f(1.10f, 0.86f, 0.22f),
            new Vertex3f(1.10f, 1.10f, 1.08f), new Vertex3f(0.24f, 0.62f, 0.32f)
        };

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>이정표 장승: 돌무지에 박은 장승 하나. 가슴의 판에 먹으로 글을 적었다</summary>
        private void BuildMilePost(PieceKind kind)
        {
            const float BOARD = 0.085f;         // 판의 폭의 절반
            float half = kind.Width * 0.5f, bottom = -kind.Thickness;
            AddLathe(0.0f, 0.0f, 0.0f, 1.0f, 1.0f, _lod < 2
                ? new[] { half, bottom, half * 0.94f, bottom + 0.14f, half * 0.72f, bottom + 0.18f, half * 0.66f, bottom + 0.31f, half * 0.38f, bottom + 0.36f, 0.0f, bottom + 0.37f }
                : new[] { half, bottom, half * 0.6f, bottom + 0.34f, 0.0f, bottom + 0.35f }, WHITE, LAYER_FIELD_STONE);
            AddGuardian(0.0f, bottom, 0.0f, true);
            if (_lod >= 2) return;

            float front = -0.185f, low = bottom + 0.55f, high = -1.18f;
            AddBox(-BOARD, BOARD, front, front + 0.05f, low, high, Shade(PAPER, 0.92f), LAYER_PLASTER);
            if (_lod > 0) return;
            for (int i = 0; i < 4; i++)         // 내려쓴 글자 네 자
            {
                float z = high - 0.1f - i * 0.17f;
                AddBox(-0.045f, 0.045f, front - 0.004f, front, z, z + 0.014f, INK, LAYER_PLASTER, Faces.Front);
                AddBox(-0.055f, 0.055f, front - 0.004f, front, z - 0.05f, z - 0.036f, INK, LAYER_PLASTER, Faces.Front);
                AddBox(-0.008f, 0.008f, front - 0.004f, front, z - 0.095f, z + 0.03f, INK, LAYER_PLASTER, Faces.Front);
                if (i % 2 == 0) AddBox(0.028f, 0.042f, front - 0.004f, front, z - 0.095f, z - 0.045f, INK, LAYER_PLASTER, Faces.Front);
            }
        }

        /// <summary>서낭당: 막돌 기단 위의 흙벽 한 칸. 앞에 널문 두 짝이 닫혀 있고, 처마 밑에 금줄과 오색천을 늘였다</summary>
        private void BuildSpiritShrine(PieceKind kind)
        {
            const float BASE = 0.24f;           // 기단의 높이
            const float ROOF = 0.78f;           // 처마에서 용마루까지
            const float DOOR = 0.5f;            // 문의 폭의 절반
            float half = kind.Width * 0.5f, depth = kind.Depth * 0.5f, bottom = -kind.Thickness;
            float wall = half - 0.18f, side = depth - 0.16f, floor = bottom + BASE;

            AddBox(-half, half, -depth, depth, bottom, floor, WHITE, LAYER_FIELD_STONE, Faces.Sides | Faces.Top);
            AddBox(-wall, wall, -side, side, floor, -ROOF, WHITE, LAYER_MUD, Faces.Sides);
            AddSmallRoof(half, depth + 0.28f, -ROOF, 0.0f);
            AddBox(-DOOR, DOOR, -side - 0.03f, -side, floor + 0.06f, -ROOF - 0.16f, Shade(WHITE, 0.8f), LAYER_GATE_PLANK, _lod == 0 ? Faces.All : Faces.Front);
            if (_lod == 3) return;

            for (int i = -1; i <= 1; i += 2)
            {
                float x = i * wall;
                AddWood(x - 0.07f, x + 0.07f, -side - 0.04f, -side + 0.1f, floor, -ROOF, WOOD);       // 앞기둥
                AddWood(x - 0.07f, x + 0.07f, side - 0.1f, side + 0.04f, floor, -ROOF, WOOD);         // 뒷기둥
                AddWood(i * DOOR - 0.04f, i * DOOR + 0.04f, -side - 0.05f, -side, floor, -ROOF, WOOD);        // 문설주
            }
            for (int i = -1; i <= 1; i += 2) AddWood(-wall, wall, i * side - 0.05f, i * side + 0.05f, -ROOF - 0.15f, -ROOF, WOOD);     // 창방
            if (_lod == 2) return;
            AddWood(-0.015f, 0.015f, -side - 0.045f, -side, floor + 0.06f, -ROOF - 0.16f, WOOD);      // 두 문짝의 사이

            // 기둥 사이에 늘인 금줄. 가운데가 처지고, 오색천과 한지가 번갈아 달린다
            const int SPANS = 8;
            float front = -side - 0.16f, high = -ROOF - 0.10f;
            for (int i = 0; i < SPANS; i++)
            {
                float u0 = i / (float)SPANS * 2.0f - 1.0f, u1 = (i + 1) / (float)SPANS * 2.0f - 1.0f;
                Vertex3f a = P(u0 * wall, front, high - 0.16f * (1.0f - u0 * u0)), b = P(u1 * wall, front, high - 0.16f * (1.0f - u1 * u1));
                AddRope(a, b, AXIS_Y);
                if (i == 0) continue;
                AddRibbon(a, AXIS_X, P(0.0f, -0.03f, -1.0f), 0.07f, i % 2 == 0 ? 0.22f : 0.42f, i % 2 == 0 ? PAPER : FIVE_COLORS[i / 2 % FIVE_COLORS.Length]);
            }
        }

        /// <summary>서낭대: 장대의 위에 오색천을 매고, 아래를 막돌로 눌렀다</summary>
        private void BuildSpiritFlag(PieceKind kind)
        {
            float bottom = -kind.Thickness, tie = -0.38f;
            AddLathe(0.0f, 0.0f, 0.0f, 1.0f, 1.0f, new[] { 0.07f, bottom, 0.04f, 0.0f }, WOOD_LIGHT, LAYER_WOOD);
            if (_lod < 3) AddLathe(0.0f, 0.0f, 0.0f, 1.0f, 1.0f, new[] { 0.30f, bottom, 0.26f, bottom + 0.16f, 0.1f, bottom + 0.24f, 0.0f, bottom + 0.25f }, WHITE, LAYER_FIELD_STONE);
            for (int i = 0; i < FIVE_COLORS.Length; i++)
            {
                double angle = Math.PI * 2.0 * i / FIVE_COLORS.Length + 0.4;
                float cos = (float)Math.Cos(angle), sin = (float)Math.Sin(angle), spread = 0.16f + 0.05f * (i % 3);
                AddRibbon(P(cos * 0.05f, sin * 0.05f, tie), P(-sin, cos, 0.0f), P(cos * spread, sin * spread, -1.0f), 0.11f, 1.35f + 0.18f * (i % 2), FIVE_COLORS[i]);
            }
            if (_lod > 0) return;
            for (int k = 0; k < 3; k++)         // 장대에 감은 금줄
                for (int i = 0; i < 6; i++)
                {
                    double a0 = Math.PI * i / 3.0, a1 = Math.PI * (i + 1) / 3.0;
                    Vertex3f from = P(0.07f * (float)Math.Cos(a0), 0.07f * (float)Math.Sin(a0), tie - 0.02f + k * 0.045f), to = P(0.07f * (float)Math.Cos(a1), 0.07f * (float)Math.Sin(a1), tie - 0.02f + k * 0.045f);
                    AddRope(from, to, Normalize(P(from.x + to.x, from.y + to.y, 0.0f)));
                }
        }

        /// <summary>한끝을 맨 천. 가운데에서 한 번 꺾여 늘어진다</summary>
        /// <param name="tie">맨 자리의 가운데</param>
        /// <param name="across">폭의 방향 (길이 1)</param>
        /// <param name="along">늘어지는 방향</param>
        private void AddRibbon(Vertex3f tie, Vertex3f across, Vertex3f along, float width, float length, Vertex3f color)
        {
            along = Normalize(along);
            Vertex3f side = Scale(across, width * 0.5f), outward = Cross(across, along);
            Vertex3f middle = Add(tie, Scale(along, length * 0.5f)), end = Add(middle, Scale(Normalize(P(along.x * 0.4f, along.y * 0.4f, -1.0f)), length * 0.5f));
            AddSheet(Sub(tie, side), Add(tie, side), Add(middle, side), Sub(middle, side), color, LAYER_PLASTER, outward, AXIS_Z);
            AddSheet(Sub(middle, side), Add(middle, side), Add(end, side), Sub(end, side), Shade(color, 0.9f), LAYER_PLASTER, outward, AXIS_Z);
        }

        /// <summary>주등: 장대의 팔에 건 둥근 등. 앞에 "주" 라고 적었다</summary>
        private void BuildInnLantern(PieceKind kind)
        {
            const float RADIUS = 0.17f;
            float bottom = -kind.Thickness, y = -KoreaPieces.LANTERN_REACH, center = -KoreaPieces.LANTERN_DROP;
            AddWood(-0.06f, 0.06f, -0.06f, 0.06f, bottom, 0.0f, WOOD, _lod == 0 ? Faces.All : Faces.Sides | Faces.Top);
            AddWood(-0.035f, 0.035f, y - 0.12f, 0.16f, -0.24f, -0.17f, WOOD);
            AddLathe(0.0f, y, center, 1.0f, 1.0f, _lod < 2
                ? new[] { RADIUS * 0.62f, -0.24f, RADIUS * 0.95f, -0.14f, RADIUS, 0.0f, RADIUS * 0.95f, 0.14f, RADIUS * 0.62f, 0.24f }
                : new[] { RADIUS * 0.7f, -0.24f, RADIUS, 0.0f, RADIUS * 0.7f, 0.24f }, new Vertex3f(1.25f, 1.05f, 0.72f), LAYER_PLASTER);
            if (_lod >= 2) return;

            AddLathe(0.0f, y, center, 1.0f, 1.0f, new[] { 0.0f, -0.28f, RADIUS * 0.66f, -0.28f, RADIUS * 0.66f, -0.23f }, WOOD, LAYER_WOOD);
            AddLathe(0.0f, y, center, 1.0f, 1.0f, new[] { RADIUS * 0.66f, 0.23f, RADIUS * 0.66f, 0.28f, 0.0f, 0.28f }, WOOD, LAYER_WOOD);
            AddWood(-0.008f, 0.008f, y - 0.008f, y + 0.008f, center + 0.28f, -0.24f, WOOD, Faces.Sides);
            AddSheet(P(-0.03f, 0.0f, -0.62f), P(0.03f, 0.0f, -0.62f), P(0.03f, y * 0.6f, -0.24f), P(-0.03f, y * 0.6f, -0.24f), WOOD, LAYER_WOOD, P(0.0f, -1.0f, -1.0f), AXIS_Z);      // 팔을 받친 까치발
            if (_lod > 0) return;

            // "주"
            float front = y - RADIUS - 0.006f;
            AddStroke(-0.055f, 0.055f, 0.055f, 0.055f, center, front);
            AddStroke(0.0f, 0.05f, -0.06f, -0.005f, center, front);
            AddStroke(0.0f, 0.05f, 0.06f, -0.005f, center, front);
            AddStroke(-0.075f, -0.035f, 0.075f, -0.035f, center, front);
            AddStroke(0.0f, -0.035f, 0.0f, -0.105f, center, front);
        }

        /// <summary>앞(-y)을 보는 면에 먹으로 그은 획. (x0, z0) 에서 (x1, z1) 까지</summary>
        private void AddStroke(float x0, float z0, float x1, float z1, float center, float y)
        {
            const float HALF = 0.009f;
            float dx = x1 - x0, dz = z1 - z0, length = (float)Math.Sqrt(dx * dx + dz * dz), nx = -dz / length * HALF, nz = dx / length * HALF;
            AddSheet(P(x0 - nx, y, center + z0 - nz), P(x1 - nx, y, center + z1 - nz), P(x1 + nx, y, center + z1 + nz), P(x0 + nx, y, center + z0 + nz), INK, LAYER_PLASTER, P(0.0f, -1.0f, 0.0f), AXIS_Z);
        }

        /// <summary>돌담: 위로 갈수록 좁아지게 쌓은 막돌. 맨 위의 돌은 들쭉날쭉하다</summary>
        private void BuildFieldWall(PieceKind kind)
        {
            const int CAPS = 7;                 // 맨 위에 얹은 돌의 수
            const float CAP = 0.17f;            // 그 돌이 차지하는 높이
            float half = kind.Width * 0.5f, depth = kind.Depth * 0.5f, top = depth * 0.78f, bottom = -kind.Thickness;
            if (_lod == 3)
            {
                AddBox(-half, half, -depth, depth, bottom, -0.05f, WHITE, LAYER_FIELD_STONE, Faces.Front | Faces.Back | Faces.Top);
                return;
            }

            float high = _lod == 2 ? -0.05f : -CAP;
            for (int side = -1; side <= 1; side += 2)
                AddSheet(P(-half, side * depth, bottom), P(half, side * depth, bottom), P(half, side * top, high), P(-half, side * top, high), WHITE, LAYER_FIELD_STONE, P(0.0f, side, 0.0f), AXIS_Z);
            for (int end = -1; end <= 1; end += 2)
                AddSheet(P(end * half, -depth, bottom), P(end * half, depth, bottom), P(end * half, top, high), P(end * half, -top, high), WHITE, LAYER_FIELD_STONE, P(end, 0.0f, 0.0f), AXIS_Z);
            if (_lod == 2)
            {
                AddBox(-half, half, -top, top, high - 0.1f, high, WHITE, LAYER_FIELD_STONE, Faces.Top);
                return;
            }
            for (int i = 0; i < CAPS; i++)
            {
                float x0 = -half + kind.Width * i / CAPS, x1 = x0 + kind.Width / CAPS - 0.015f;
                float drop = 0.02f + 0.05f * (i * 5 % CAPS) / CAPS, inset = 0.03f * (i * 3 % CAPS) / CAPS;
                AddBox(x0, x1, -top + inset, top - 0.02f + inset, -CAP - 0.03f, -drop, Shade(WHITE, 0.92f + 0.03f * (i * 4 % CAPS)), LAYER_FIELD_STONE, Faces.Sides | Faces.Top, default(Vertex3f), i * 0.37f);
            }
        }
    }
}
