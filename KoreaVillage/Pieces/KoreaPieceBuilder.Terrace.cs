using OpenGL;
using Structures;
using System;

namespace KoreaVillage
{
    // 궁의 마당. 장대석을 두른 월대, 박석, 돌난간, 판돌이 놓인 계단, 품계석.
    // 높이는 윗면이 0 이고 아래로 -Thickness 까지이다
    public sealed partial class KoreaPieceBuilder
    {
        private const float TERRACE_COPING = 0.24f;    // 월대 갑석의 두께 (m)
        private const float TERRACE_LIP = 0.10f;       // 갑석이 밖으로 나온 길이 (m)
        private const float TERRACE_PLINTH = 0.22f;    // 월대 지대석의 높이 (m)
        private const float SLAB_HALF = 0.6f;          // 계단 가운데 판돌(답도)의 절반 너비 (m)
        private const float SLAB_LIFT = 0.04f;         // 판돌이 단의 모서리보다 높은 길이 (m)
        private const float STONE_LIFT = 0.16f;        // 계단 양옆 소맷돌이 단의 모서리보다 높은 길이 (m)

        private static readonly Vertex3f CARVED_TINT = new Vertex3f(1.06f, 1.05f, 1.02f);    // 다듬은 돌에 곱하는 색. 밝다
        private static readonly Vertex3f SHADE_TINT = new Vertex3f(0.88f, 0.87f, 0.85f);     // 들어간 돌에 곱하는 색

        /// <summary>월대: 지대석, 면석과 동자주, 갑석. 윗면은 박석</summary>
        private void BuildTerrace(PieceKind kind)
        {
            float half = kind.Width * 0.5f;
            float bottom = -kind.Thickness;

            AddTop(half, half, WHITE, LAYER_PAVING);
            if (_lod >= 2)
            {
                AddBox(-half, half, -half, half, bottom, 0.0f, SHADE_TINT, LAYER_STONE_BASE, Faces.Sides);
                return;
            }
            AddBox(-half, half, -half, half, bottom, 0.0f, SHADE_TINT, LAYER_STONE_BASE, Faces.Sides);
            // 갑석과 지대석은 네 변 밖으로 내민다. 옆 월대와 닿는 곳에서는 옆 조각 속에 묻힌다
            AddRim(half, TERRACE_LIP, -TERRACE_COPING, -0.004f, CARVED_TINT);
            AddRim(half, 0.06f, bottom, bottom + TERRACE_PLINTH, WHITE);
            if (_lod > 0) return;

            for (int i = -1; i <= 1; i++)
            {
                float at = i * (half - 0.001f);
                AddBox(at - 0.1f, at + 0.1f, -half - 0.04f, -half, bottom + TERRACE_PLINTH, -TERRACE_COPING, CARVED_TINT, LAYER_STONE_BASE, Faces.Front | Faces.Ends);
                AddBox(at - 0.1f, at + 0.1f, half, half + 0.04f, bottom + TERRACE_PLINTH, -TERRACE_COPING, CARVED_TINT, LAYER_STONE_BASE, Faces.Back | Faces.Ends);
                AddBox(-half - 0.04f, -half, at - 0.1f, at + 0.1f, bottom + TERRACE_PLINTH, -TERRACE_COPING, CARVED_TINT, LAYER_STONE_BASE, Faces.Left | Faces.Front | Faces.Back);
                AddBox(half, half + 0.04f, at - 0.1f, at + 0.1f, bottom + TERRACE_PLINTH, -TERRACE_COPING, CARVED_TINT, LAYER_STONE_BASE, Faces.Right | Faces.Front | Faces.Back);
            }
        }

        /// <summary>정사각형의 네 변 밖에 두른 돌 띠</summary>
        private void AddRim(float half, float lip, float z0, float z1, Vertex3f color)
        {
            AddBox(-half - lip, half + lip, -half - lip, -half, z0, z1, color, LAYER_STONE_BASE);
            AddBox(-half - lip, half + lip, half, half + lip, z0, z1, color, LAYER_STONE_BASE);
            AddBox(-half - lip, -half, -half, half, z0, z1, color, LAYER_STONE_BASE);
            AddBox(half, half + lip, -half, half, z0, z1, color, LAYER_STONE_BASE);
        }

        /// <summary>마당의 박석</summary>
        private void BuildRoughPaving(PieceKind kind)
        {
            float half = kind.Width * 0.5f;

            AddTop(half, half, WHITE, LAYER_ROUGH_PAVING);
            AddBox(-half, half, -half, half, -kind.Thickness, 0.0f, SHADE_TINT, LAYER_STONE_BASE, Faces.Sides);
        }

        /// <summary>돌난간: 양 끝의 엄주, 지대석, 풍혈을 낸 판, 동자와 돌란대</summary>
        private void BuildStoneRail(PieceKind kind)
        {
            float half = kind.Width * 0.5f;
            float bottom = -kind.Thickness;

            if (_lod == 3)
            {
                AddPanel(-half, half, 0.0f, bottom, -0.1f, CARVED_TINT, LAYER_STONE_BASE);
                return;
            }
            Faces faces = _lod == 0 ? Faces.All : Faces.Front | Faces.Back | Faces.Top;
            AddBox(-half, half, -0.13f, 0.13f, bottom, bottom + 0.12f, WHITE, LAYER_STONE_BASE, faces);          // 지대석
            AddBox(-half, half, -0.05f, 0.05f, bottom + 0.12f, bottom + 0.44f, SHADE_TINT, LAYER_STONE_BASE, faces);   // 판
            AddBox(-half, half, -0.08f, 0.08f, -0.2f, -0.05f, CARVED_TINT, LAYER_STONE_BASE, _lod == 0 ? Faces.All : Faces.Front | Faces.Back | Faces.Top);   // 돌란대
            for (int end = -1; end <= 1; end += 2)
            {
                float x = end * half;
                AddBox(x - 0.11f, x + 0.11f, -0.11f, 0.11f, bottom + 0.005f, 0.04f, CARVED_TINT, LAYER_STONE_BASE);      // 엄주
                if (_lod == 1) AddBox(x - 0.085f, x + 0.085f, -0.085f, 0.085f, 0.04f, 0.2f, CARVED_TINT, LAYER_STONE_BASE, Faces.Sides | Faces.Top);
                if (_lod == 0) AddLathe(x, 0.0f, 0.0f, 1.0f, 1.0f, new[] { 0.09f, 0.04f, 0.12f, 0.1f, 0.09f, 0.17f, 0.0f, 0.23f }, CARVED_TINT, LAYER_STONE_BASE);   // 연봉
            }
            if (_lod >= 2) return;

            for (int i = -1; i <= 1; i++)
            {
                float x = i * half * 0.5f;
                AddBox(x - 0.09f, x + 0.09f, -0.075f, 0.075f, bottom + 0.44f, bottom + 0.52f, CARVED_TINT, LAYER_STONE_BASE);    // 하엽
                AddBox(x - 0.045f, x + 0.045f, -0.05f, 0.05f, bottom + 0.52f, -0.27f, CARVED_TINT, LAYER_STONE_BASE);
                AddBox(x - 0.11f, x + 0.11f, -0.075f, 0.075f, -0.27f, -0.2f, CARVED_TINT, LAYER_STONE_BASE);
            }
        }

        /// <summary>어계: 넓은 돌계단의 가운데에 비스듬한 판돌을 놓고 양옆에 소맷돌을 댄다. +y 쪽이 높다</summary>
        private void BuildRoyalStairs(PieceKind kind)
        {
            float half = kind.Width * 0.5f;
            float halfDepth = kind.Depth * 0.5f;
            float run = kind.StairRun, rise = kind.StairRise;
            int steps = kind.StepCount;
            float low = -kind.Thickness;

            for (int i = 0; i < steps; i++)
            {
                float top = -(i + 1) * rise;
                float y1 = halfDepth - i * run, y0 = y1 - run;
                float front = Math.Max(low, top - rise);
                AddBox(-half, half, y0, y1, front, top, WHITE, LAYER_STONE_BASE, Faces.Front | Faces.Ends);
                AddFace(P(-half, y0, top), P(half, y0, top), P(half, y1, top), P(-half, y1, top), WHITE, AXIS_Z, AXIS_X, LAYER_PAVING, 0.0f, 0.0f);
                if (front > low) AddBox(-half, half, y0, y1, low, front, WHITE, LAYER_STONE_BASE, Faces.Ends);
            }
            AddBox(-half, half, -halfDepth, halfDepth, low, -rise, WHITE, LAYER_STONE_BASE, Faces.Back);

            // 판돌과 소맷돌은 단의 모서리를 잇는 선을 따라 눕는다
            AddSlope(-SLAB_HALF, SLAB_HALF, halfDepth, -rise * steps, SLAB_LIFT, CARVED_TINT);
            for (int side = -1; side <= 1; side += 2)
            {
                float x0 = side < 0 ? -half - 0.02f : half - 0.24f;
                AddSlope(x0, x0 + 0.26f, halfDepth, -rise * steps, STONE_LIFT, CARVED_TINT);
                if (_lod < 2) AddSlope(side * SLAB_HALF - 0.08f, side * SLAB_HALF + 0.08f, halfDepth, -rise * steps, SLAB_LIFT + 0.07f, WHITE);
            }
            if (_lod > 0) return;

            // 답도의 새김. 둥근 무늬 둘을 돋운다
            for (int i = 0; i < 2; i++)
            {
                float y = halfDepth * (i == 0 ? -0.45f : 0.45f);
                float z = (y - halfDepth) * rise / run + SLAB_LIFT;
                AddMedallion(y, z, rise / run, 0.34f, 0.025f);
                AddMedallion(y, z + 0.025f, rise / run, 0.17f, 0.02f);
            }
        }

        /// <summary>
        /// 계단을 따라 비스듬히 누운 돌. 윗면은 높은 끝(y = halfDepth)에서 lift, 낮은 끝에서 drop + lift 이다
        /// </summary>
        /// <param name="drop">낮은 끝의 높이 (음수)</param>
        private void AddSlope(float x0, float x1, float halfDepth, float drop, float lift, Vertex3f color)
        {
            const float UNDER = 0.5f;     // 옆면이 윗면에서 내려가는 길이. 단 사이의 틈을 가린다
            float high = lift, low = drop + lift;

            AddSheet(P(x0, -halfDepth, low), P(x1, -halfDepth, low), P(x1, halfDepth, high), P(x0, halfDepth, high), color, LAYER_STONE_BASE, AXIS_Z, AXIS_Y);
            AddSheet(P(x0, -halfDepth, low - UNDER), P(x0, halfDepth, high - UNDER), P(x0, halfDepth, high), P(x0, -halfDepth, low), color, LAYER_STONE_BASE, P(-1, 0, 0), AXIS_Z);
            AddSheet(P(x1, -halfDepth, low - UNDER), P(x1, halfDepth, high - UNDER), P(x1, halfDepth, high), P(x1, -halfDepth, low), color, LAYER_STONE_BASE, P(1, 0, 0), AXIS_Z);
            AddSheet(P(x0, -halfDepth, low - UNDER), P(x1, -halfDepth, low - UNDER), P(x1, -halfDepth, low), P(x0, -halfDepth, low), color, LAYER_STONE_BASE, P(0, -1, 0), AXIS_Z);
            AddSheet(P(x0, halfDepth, high - UNDER), P(x1, halfDepth, high - UNDER), P(x1, halfDepth, high), P(x0, halfDepth, high), color, LAYER_STONE_BASE, AXIS_Y, AXIS_Z);
        }

        /// <summary>판돌 위에 돋운 팔각의 무늬</summary>
        /// <param name="slope">판돌의 기울기</param>
        private void AddMedallion(float y, float z, float slope, float radius, float height)
        {
            const int SIDES = 8;
            Vertex3f center = P(0.0f, y, z + height);
            for (int i = 0; i < SIDES; i++)
            {
                double a = Math.PI * 2.0 * i / SIDES, b = Math.PI * 2.0 * (i + 1) / SIDES;
                float ax = (float)Math.Cos(a) * radius, ay = (float)Math.Sin(a) * radius;
                float bx = (float)Math.Cos(b) * radius, by = (float)Math.Sin(b) * radius;
                Vertex3f p = P(ax, y + ay, z + ay * slope + height), q = P(bx, y + by, z + by * slope + height);
                AddSheet(center, center, q, p, CARVED_TINT, LAYER_STONE_BASE, AXIS_Z, AXIS_Y);
                AddSheet(P(ax, y + ay, z + ay * slope - 0.005f), P(bx, y + by, z + by * slope - 0.005f), q, p, SHADE_TINT, LAYER_STONE_BASE,
                    P(ax + bx, ay + by, 0.0f), AXIS_Z);
            }
        }

        /// <summary>품계석: 받침돌 위에 머리를 둥글린 비</summary>
        private void BuildRankStone(PieceKind kind)
        {
            float bottom = -kind.Thickness;

            if (_lod == 3)
            {
                AddPanel(-0.19f, 0.19f, 0.0f, bottom, 0.0f, CARVED_TINT, LAYER_STONE_BASE);
                return;
            }
            AddBox(-0.28f, 0.28f, -0.2f, 0.2f, bottom, bottom + 0.14f, SHADE_TINT, LAYER_STONE_BASE);
            AddBox(-0.18f, 0.18f, -0.09f, 0.09f, bottom + 0.14f, -0.12f, CARVED_TINT, LAYER_STONE_BASE);
            AddBox(-0.14f, 0.14f, -0.085f, 0.085f, -0.12f, -0.04f, CARVED_TINT, LAYER_STONE_BASE);
            AddBox(-0.08f, 0.08f, -0.08f, 0.08f, -0.04f, 0.0f, CARVED_TINT, LAYER_STONE_BASE);
        }
    }
}
