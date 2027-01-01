using Structures;
using OpenGL;
using System;

namespace KoreaVillage
{
    // 마당 살림과 마을 시설의 메시. 둥근 것은 옆모습(Profile)을 한 바퀴 돌려 만든다 (AddLathe)
    public sealed partial class KoreaPieceBuilder
    {
        private static readonly int[] LATHE_SIDES = { 14, 8, 6, 5 };                    // LOD 마다 둥근 것을 나누는 수

        private static readonly Vertex3f WATER = new Vertex3f(0.03f, 0.05f, 0.06f);     // 우물 물
        private static readonly Vertex3f FACE_RED = new Vertex3f(1.25f, 0.55f, 0.42f);  // 천하대장군의 붉은 칠. 나무 색에 곱한다
        private static readonly Vertex3f FACE_PALE = new Vertex3f(1.30f, 1.25f, 1.10f); // 지하여장군의 옅은 칠
        private static readonly Vertex3f INK = new Vertex3f(0.12f, 0.12f, 0.14f);       // 먹. 회벽 색에 곱한다

        // 항아리의 옆모습. 짝수 번째는 반지름, 홀수 번째는 높이이고 가장 넓은 곳과 키가 1 이다
        private static readonly float[] JAR = { 0.55f, 0.0f, 0.80f, 0.16f, 0.98f, 0.42f, 0.99f, 0.58f, 0.86f, 0.74f, 0.68f, 0.82f, 0.66f, 0.85f, 0.82f, 0.86f, 0.82f, 0.90f, 0.42f, 0.95f, 0.16f, 0.96f, 0.16f, 1.0f, 0.0f, 1.0f };
        private static readonly float[] JAR_FAR = { 0.60f, 0.0f, 0.98f, 0.5f, 0.70f, 0.86f, 0.0f, 0.97f };

        /// <summary>장독대: 막돌을 두른 낮은 단에 크고 작은 항아리 일곱</summary>
        private void BuildJarStand(PieceKind kind)
        {
            const float BASE = 0.16f;
            float halfX = kind.Width * 0.5f, halfY = kind.Depth * 0.5f;
            float bottom = -kind.Thickness;
            float floor = bottom + BASE;
            AddBox(-halfX, halfX, -halfY, halfY, bottom, floor, WHITE, LAYER_FIELD_STONE, _lod < 3 ? Faces.Sides | Faces.Top : Faces.Sides);

            // 뒤(+y)에 큰 것, 앞에 작은 것
            AddJar(-0.62f, 0.30f, floor, 0.33f, 0.84f);
            AddJar(0.08f, 0.32f, floor, 0.31f, 0.78f);
            AddJar(0.70f, 0.30f, floor, 0.27f, 0.66f);
            AddJar(-0.72f, -0.34f, floor, 0.22f, 0.46f);
            AddJar(-0.22f, -0.36f, floor, 0.24f, 0.52f);
            AddJar(0.28f, -0.38f, floor, 0.19f, 0.36f);
            AddJar(0.72f, -0.36f, floor, 0.21f, 0.42f);
        }

        private void AddJar(float x, float y, float z, float radius, float height)
        {
            AddLathe(x, y, z, radius, height, _lod < 2 ? JAR : JAR_FAR, WHITE, LAYER_ONGGI);
        }

        /// <summary>우물: 막돌을 둥글게 쌓고 나무 귀틀을 우물 정(井) 자로 얹었다</summary>
        private void BuildWell(PieceKind kind)
        {
            const float FRAME = 0.14f;
            float half = kind.Width * 0.5f;
            float bottom = -kind.Thickness;
            float rim = -FRAME;
            float outer = half - 0.04f, inner = half - 0.28f;

            AddLathe(0.0f, 0.0f, 0.0f, 1.0f, 1.0f, new[] { outer, bottom, outer - 0.03f, rim, inner, rim, inner, bottom + 0.1f }, WHITE, LAYER_FIELD_STONE);
            AddLathe(0.0f, 0.0f, 0.0f, 1.0f, 1.0f, new[] { inner, bottom + 0.25f, 0.0f, bottom + 0.25f }, WATER, NO_LAYER);
            if (_lod == 3) return;
            for (int side = -1; side <= 1; side += 2)
            {
                float a = side * (inner + 0.08f);
                AddWood(-half, half, a - 0.07f, a + 0.07f, rim, 0.0f, WOOD_LIGHT);
                AddWood(a - 0.07f, a + 0.07f, -half, half, rim + 0.02f, 0.02f - FRAME * 0.3f, WOOD_LIGHT);
            }
        }

        /// <summary>평상: 다리가 달린 넓은 널마루. 올라설 수 있다</summary>
        private void BuildLowTable(PieceKind kind)
        {
            const float TOP = 0.05f;
            const float LEG = 0.05f;
            float halfX = kind.Width * 0.5f, halfY = kind.Depth * 0.5f;
            float bottom = -kind.Thickness;

            AddBox(-halfX, halfX, -halfY, halfY, -TOP, 0.0f, WOOD_LIGHT, LAYER_GATE_PLANK, Faces.All, AXIS_Y);
            if (_lod == 3) return;
            for (int side = -1; side <= 1; side += 2)
            {
                float y = side * (halfY - 0.08f);
                AddWood(-halfX + 0.04f, halfX - 0.04f, y - 0.03f, y + 0.03f, -TOP - 0.1f, -TOP, WOOD);
                for (int i = -1; i <= 1; i++)
                {
                    float x = i * (halfX - 0.1f);
                    AddWood(x - LEG, x + LEG, y - LEG, y + LEG, bottom, -TOP, WOOD, _lod == 0 ? Faces.All : Faces.Sides);
                }
            }
            for (int i = -1; i <= 1 && _lod < 2; i++)
                AddWood(i * (halfX - 0.1f) - 0.03f, i * (halfX - 0.1f) + 0.03f, -halfY + 0.08f, halfY - 0.08f, -TOP - 0.09f, -TOP, WOOD);
        }

        /// <summary>장작더미: 말뚝 사이에 장작을 쌓고 거적을 덮었다</summary>
        private void BuildFirewood(PieceKind kind)
        {
            const float COVER = 0.16f;
            float half = kind.Width * 0.5f;
            float depth = kind.Depth * 0.5f;
            float bottom = -kind.Thickness;
            float stack = half - 0.08f;

            AddBox(-stack, stack, -depth + 0.04f, depth - 0.04f, bottom, -COVER, WHITE, LAYER_LOG_END, Faces.Front | Faces.Back);
            AddBox(-stack, stack, -depth + 0.04f, depth - 0.04f, bottom, -COVER, WOOD_LIGHT, LAYER_WOOD, Faces.Ends, AXIS_Y);
            for (int side = -1; side <= 1; side += 2)
            {
                AddSheet(P(-half, 0.0f, 0.0f), P(half, 0.0f, 0.0f), P(half, side * (depth + 0.06f), -COVER - 0.05f), P(-half, side * (depth + 0.06f), -COVER - 0.05f),
                    Shade(WHITE, 0.92f), LAYER_THATCH, AXIS_Z, P(0.0f, -side, 0.0f), null, 0.0f);
                AddSheet(P(side * (half - 0.01f), -depth, -COVER - 0.04f), P(side * (half - 0.01f), depth, -COVER - 0.04f), P(side * (half - 0.01f), 0.0f, 0.0f), P(side * (half - 0.01f), 0.0f, 0.0f),
                    Shade(WHITE, 0.7f), LAYER_THATCH, P(side, 0.0f, 0.0f), AXIS_Z);
                for (int k = -1; k <= 1 && _lod < 2; k += 2)
                    AddWood(side * (half - 0.04f) - 0.035f, side * (half - 0.04f) + 0.035f, k * (depth - 0.1f) - 0.035f, k * (depth - 0.1f) + 0.035f, bottom, -COVER - 0.03f, WOOD, Faces.Sides);
            }
        }

        /// <summary>짚가리: 볏단을 둥글게 쌓고 이엉으로 지붕을 덮었다</summary>
        private void BuildHaystack(PieceKind kind)
        {
            float half = kind.Width * 0.5f;
            float bottom = -kind.Thickness;
            float[] body = _lod < 2
                ? new[] { half * 0.86f, bottom, half * 0.94f, bottom + 0.6f, half * 0.96f, bottom + 1.25f, half * 0.82f, bottom + 1.3f }
                : new[] { half * 0.88f, bottom, half * 0.95f, bottom + 1.25f };
            float[] cap = _lod < 2
                ? new[] { half, bottom + 1.1f, half * 0.99f, bottom + 1.2f, half * 0.78f, -0.95f, half * 0.45f, -0.45f, half * 0.16f, -0.16f, half * 0.1f, -0.1f, half * 0.13f, -0.02f, 0.0f, 0.0f }
                : new[] { half, bottom + 1.15f, half * 0.62f, -0.7f, 0.0f, 0.0f };

            AddLathe(0.0f, 0.0f, 0.0f, 1.0f, 1.0f, body, Shade(WHITE, 0.85f), LAYER_THATCH);
            AddLathe(0.0f, 0.0f, 0.0f, 1.0f, 1.0f, cap, WHITE, LAYER_THATCH);
            if (_lod > 0) return;

            // 지붕을 묶은 새끼줄 두 줄
            for (int k = 0; k < 2; k++)
            {
                float radius = half * (k == 0 ? 0.93f : 0.62f);
                float z = k == 0 ? bottom + 1.38f : -0.69f;
                int sides = LATHE_SIDES[0];
                for (int i = 0; i < sides; i++)
                {
                    double a0 = Math.PI * 2.0 * i / sides, a1 = Math.PI * 2.0 * (i + 1) / sides;
                    Vertex3f from = P(radius * (float)Math.Cos(a0), radius * (float)Math.Sin(a0), z), to = P(radius * (float)Math.Cos(a1), radius * (float)Math.Sin(a1), z);
                    AddRope(from, to, Normalize(P(from.x + to.x, from.y + to.y, -(from.x * from.x + from.y * from.y))));
                }
            }
        }

        /// <summary>굴뚝: 막돌 위에 황토로 쌓고 기와를 덮은 마당 굴뚝</summary>
        private void BuildChimney(PieceKind kind)
        {
            const float ROOF = 0.34f;
            float half = kind.Width * 0.5f;
            float bottom = -kind.Thickness;
            float body = half - 0.05f;
            float top = -ROOF - 0.16f;          // 연기 구멍의 아랫단

            AddBox(-half, half, -half, half, bottom, bottom + 0.55f, WHITE, LAYER_FIELD_STONE, _lod < 2 ? Faces.Sides | Faces.Top : Faces.Sides);
            AddBox(-body, body, -body, body, bottom + 0.55f, top, WHITE, LAYER_MUD, _lod < 2 ? Faces.Sides | Faces.Top : Faces.Sides);
            for (int k = 0; k < 3 && _lod < 2; k++)
            {
                float z = bottom + 0.95f + k * 0.42f;
                AddBox(-body - 0.015f, body + 0.015f, -body - 0.015f, body + 0.015f, z, z + 0.05f, WHITE, LAYER_RIDGE_TILE, Faces.Sides | Faces.Top | Faces.Bottom);     // 암키와를 한 켜씩 물린 줄
            }

            // 구멍 사이에 남은 네 모퉁이. 멀리서는 어두운 띠 하나로 둔다
            if (_lod >= 2) AddBox(-body + 0.02f, body - 0.02f, -body + 0.02f, body - 0.02f, top, -ROOF, Shade(WHITE, 0.35f), LAYER_MUD, Faces.Sides);
            else
            {
                AddBox(-body + 0.1f, body - 0.1f, -body + 0.1f, body - 0.1f, top, -ROOF, Shade(WHITE, 0.12f), LAYER_MUD, Faces.Sides);
                for (int i = 0; i < 4; i++)
                {
                    float x = (i & 1) == 0 ? -body : body - 0.13f, y = (i & 2) == 0 ? -body : body - 0.13f;
                    AddBox(x, x + 0.13f, y, y + 0.13f, top, -ROOF, WHITE, LAYER_MUD, Faces.Sides);
                }
            }
            AddSmallRoof(half + 0.1f, half + 0.12f, -ROOF, 0.0f);
        }

        /// <summary>장승: 천하대장군(-x)과 지하여장군(+x). 앞(-y)을 본다</summary>
        private void BuildGuardians(PieceKind kind)
        {
            float x = (kind.Width + kind.OpeningWidth) * 0.25f;     // 두 기둥의 가운데
            AddGuardian(-x, -kind.Thickness, 0.0f, true);
            AddGuardian(x, -kind.Thickness, -0.22f, false);
        }

        /// <summary>장승 하나</summary>
        /// <param name="x">가운데의 x</param>
        /// <param name="top">머리 꼭대기의 높이</param>
        /// <param name="isGeneral">대장군인가. 관모를 쓰고 얼굴이 붉다</param>
        private void AddGuardian(float x, float bottom, float top, bool isGeneral)
        {
            const float RADIUS = 0.17f;
            Vertex3f face = isGeneral ? FACE_RED : FACE_PALE;
            float chin = top - 1.0f;            // 얼굴의 아랫단
            float brow = top - (isGeneral ? 0.42f : 0.34f);
            float crown = isGeneral ? top - 0.18f : top - 0.02f;     // 머리의 꼭대기. 대장군은 관모 속에서 끝난다

            AddLathe(x, 0.0f, 0.0f, 1.0f, 1.0f, new[] { RADIUS * 1.05f, bottom, RADIUS * 0.95f, chin - 0.12f, RADIUS * 0.82f, chin - 0.04f }, WOOD_LIGHT, LAYER_WOOD);
            AddLathe(x, 0.0f, 0.0f, 1.0f, 1.0f, new[] { RADIUS * 0.82f, chin - 0.04f, RADIUS * 1.05f, chin + 0.08f, RADIUS * 1.08f, brow, RADIUS * 0.9f, crown - 0.1f, RADIUS * 0.5f, crown, 0.0f, crown }, face, LAYER_WOOD);
            if (isGeneral)
            {
                // 관모
                AddLathe(x, 0.0f, 0.0f, 1.0f, 1.0f, new[] { RADIUS * 1.18f, top - 0.3f, RADIUS * 1.18f, top - 0.16f, RADIUS * 0.8f, top - 0.14f, RADIUS * 0.75f, top, 0.0f, top }, INK, LAYER_PLASTER);
                for (int side = -1; side <= 1 && _lod < 2; side += 2)
                    AddBox(side < 0 ? x - 0.36f : x + RADIUS, side < 0 ? x - RADIUS : x + 0.36f, -0.02f, 0.02f, top - 0.27f, top - 0.2f, INK, LAYER_PLASTER);
            }
            if (_lod >= 2) return;

            float front = -RADIUS * 1.04f;      // 얼굴 앞면의 y
            for (int side = -1; side <= 1; side += 2)
            {
                float eye = x + side * 0.075f;
                AddBox(eye - 0.05f, eye + 0.05f, front - 0.02f, front + 0.05f, brow - 0.12f, brow - 0.03f, WHITE, LAYER_PLASTER);                          // 부릅뜬 눈
                AddBox(eye - 0.02f, eye + 0.02f, front - 0.028f, front, brow - 0.095f, brow - 0.05f, INK, LAYER_PLASTER);
                AddWood(eye - 0.07f, eye + 0.07f, front - 0.04f, front + 0.04f, brow - 0.02f, brow + 0.03f, isGeneral ? Shade(WOOD, 0.4f) : WOOD);        // 눈썹
                if (!isGeneral) AddBox(eye + side * 0.03f - 0.025f, eye + side * 0.03f + 0.025f, front + 0.01f, front + 0.06f, brow - 0.24f, brow - 0.19f, RED, LAYER_WOOD);     // 연지
            }
            AddWood(x - 0.035f, x + 0.035f, front - 0.075f, front + 0.04f, brow - 0.27f, brow - 0.02f, face);                                              // 코
            AddBox(x - 0.1f, x + 0.1f, front - 0.015f, front + 0.05f, chin + 0.09f, chin + 0.2f, Shade(RED, 0.8f), LAYER_WOOD);                            // 입
            for (int i = 0; i < 4 && _lod == 0; i++)
            {
                float a = x - 0.085f + i * 0.045f;
                AddBox(a, a + 0.035f, front - 0.022f, front, chin + 0.125f, chin + 0.17f, WHITE, LAYER_PLASTER);      // 이
            }
        }

        /// <summary>솟대: 긴 장대 위에 나무 오리 두 마리</summary>
        private void BuildSpiritPole(PieceKind kind)
        {
            float bottom = -kind.Thickness;
            float top = -0.3f;
            AddLathe(0.0f, 0.0f, 0.0f, 1.0f, 1.0f, new[] { 0.065f, bottom, 0.04f, top }, WOOD_LIGHT, LAYER_WOOD);
            AddDuck(0.0f, top, 1.0f);
            if (_lod == 3) return;

            // 옆으로 뻗은 가지와 작은 오리
            float arm = top - 0.55f;
            AddWood(0.0f, 0.42f, -0.02f, 0.02f, arm, arm + 0.04f, WOOD_LIGHT);
            AddWood(0.38f, 0.42f, -0.02f, 0.02f, arm, arm + 0.18f, WOOD_LIGHT);
            AddDuck(0.4f, arm + 0.18f, 0.75f);
        }

        /// <summary>나무 오리. +x 를 본다</summary>
        private void AddDuck(float x, float z, float size)
        {
            Vertex3f[] body = { P(-0.24f, 0.0f, 0.12f), P(-0.08f, 0.07f, 0.07f), P(0.1f, 0.06f, 0.08f), P(0.17f, 0.0f, 0.11f), P(0.1f, -0.06f, 0.08f), P(-0.08f, -0.07f, 0.07f) };
            Vertex3f at = P(x, 0.0f, z);
            Vertex3f under = P(x, 0.0f, z), over = Add(at, P(0.0f, 0.0f, 0.15f * size));
            for (int i = 0; i < body.Length; i++)
            {
                Vertex3f a = Add(at, Scale(body[i], size)), b = Add(at, Scale(body[(i + 1) % body.Length], size));
                Vertex3f outward = Sub(Scale(Add(a, b), 0.5f), at);
                AddSheet(over, a, b, over, WOOD_LIGHT, LAYER_WOOD, Add(outward, AXIS_Z), AXIS_X);
                AddSheet(under, a, b, under, WOOD, LAYER_WOOD, Sub(outward, AXIS_Z), AXIS_X);
            }
            float neck = x + 0.13f * size;
            AddWood(neck - 0.02f * size, neck + 0.025f * size, -0.02f * size, 0.02f * size, z + 0.08f * size, z + 0.26f * size, WOOD_LIGHT, Faces.Sides);
            AddWood(neck - 0.03f * size, neck + 0.05f * size, -0.03f * size, 0.03f * size, z + 0.24f * size, z + 0.3f * size, WOOD_LIGHT);
            AddWood(neck + 0.05f * size, neck + 0.15f * size, -0.015f * size, 0.015f * size, z + 0.25f * size, z + 0.275f * size, WOOD);
        }

        /// <summary>돌탑: 막돌을 원뿔로 쌓고 꼭대기에 선돌을 세웠다</summary>
        private void BuildStoneTower(PieceKind kind)
        {
            float half = kind.Width * 0.5f;
            float bottom = -kind.Thickness;
            float shoulder = -0.55f;
            float[] body;
            if (_lod >= 2) body = new[] { half, bottom, half * 0.36f, shoulder, 0.0f, shoulder + 0.08f };
            else
            {
                // 켜마다 조금씩 들쭉날쭉하게
                body = new[]
                {
                    half * 0.99f, bottom, half * 0.95f, bottom + 0.3f, half * 0.87f, bottom + 0.34f, half * 0.83f, bottom + 0.66f, half * 0.74f, bottom + 0.71f,
                    half * 0.70f, bottom + 1.02f, half * 0.60f, bottom + 1.08f, half * 0.54f, bottom + 1.4f, half * 0.45f, bottom + 1.46f, half * 0.36f, shoulder, 0.0f, shoulder + 0.05f
                };
            }
            AddLathe(0.0f, 0.0f, 0.0f, 1.0f, 1.0f, body, WHITE, LAYER_FIELD_STONE);

            Vertex3f light = Shade(WHITE, 0.95f);
            AddBox(-0.27f, 0.25f, -0.23f, 0.25f, shoulder - 0.02f, shoulder + 0.13f, light, LAYER_PAVING, Faces.Sides | Faces.Top);
            AddLathe(0.0f, 0.0f, 0.0f, 1.0f, 1.0f, new[] { 0.14f, shoulder + 0.13f, 0.15f, shoulder + 0.3f, 0.09f, -0.08f, 0.0f, 0.0f }, light, LAYER_PAVING);
        }

        /// <summary>돌계단: 장대석 네 단. +y 쪽이 높고, 윗단은 이어진 기단보다 한 단 낮다</summary>
        private void BuildStoneStairs(PieceKind kind)
        {
            float half = kind.Width * 0.5f;
            float halfDepth = kind.Depth * 0.5f;
            float run = KoreaPieces.STAIR_RUN;
            int steps = kind.StepCount;
            for (int i = 0; i < steps; i++)
            {
                float top = -(i + 1) * KoreaPieces.STAIR_RISE;
                float y1 = halfDepth - i * run, y0 = y1 - run;
                float low = i == steps - 1 ? -kind.Thickness : top - KoreaPieces.STAIR_RISE;
                AddBox(-half, half, y0, y1, low, top, WHITE, LAYER_STONE_BASE, Faces.Front | Faces.Ends);
                AddFace(P(-half, y0, top), P(half, y0, top), P(half, y1, top), P(-half, y1, top), WHITE, AXIS_Z, AXIS_X, LAYER_PAVING, 0.0f, 0.0f);

                // 아랫단 옆에서 이 단의 밑을 막는다
                if (i < steps - 1) AddBox(-half, half, y0, y1, -kind.Thickness, low, WHITE, LAYER_STONE_BASE, Faces.Ends);
            }
            AddBox(-half, half, -halfDepth, halfDepth, -kind.Thickness, -KoreaPieces.STAIR_RISE, WHITE, LAYER_STONE_BASE, Faces.Back);
        }

        /// <summary>옆모습을 세로축으로 한 바퀴 돌린 모양. 꼭짓점마다 법선을 주어 둥글게 보이게 한다</summary>
        /// <param name="x">축의 x</param>
        /// <param name="y">축의 y</param>
        /// <param name="z">옆모습의 높이 0 이 놓이는 높이</param>
        /// <param name="radius">옆모습의 반지름에 곱하는 값</param>
        /// <param name="height">옆모습의 높이에 곱하는 값</param>
        /// <param name="profile">반지름과 높이를 번갈아 적은 것</param>
        private void AddLathe(float x, float y, float z, float radius, float height, float[] profile, Vertex3f color, float layer)
        {
            int sides = LATHE_SIDES[_lod];
            float widest = 0.0f;
            for (int i = 0; i < profile.Length; i += 2) widest = Math.Max(widest, profile[i] * radius);

            float v = 0.0f;         // 옆모습을 따라 간 거리. 텍스처의 세로 자리이다 (위로 갈수록 작다)
            for (int i = 0; i + 3 < profile.Length; i += 2)
            {
                float r0 = profile[i] * radius, z0 = z + profile[i + 1] * height;
                float r1 = profile[i + 2] * radius, z1 = z + profile[i + 3] * height;
                float length = (float)Math.Sqrt((r1 - r0) * (r1 - r0) + (z1 - z0) * (z1 - z0));
                if (length < MIN_SPAN) continue;
                float outward = (z1 - z0) / length;     // 법선의 수평 성분
                float upward = (r0 - r1) / length;      // 법선의 수직 성분

                for (int k = 0; k < sides; k++)
                {
                    uint first = (uint)VertexCount;
                    AddLatheVertex(x, y, r0, z0, k, sides, outward, upward, widest, v, color, layer);
                    AddLatheVertex(x, y, r0, z0, k + 1, sides, outward, upward, widest, v, color, layer);
                    AddLatheVertex(x, y, r1, z1, k + 1, sides, outward, upward, widest, v - length, color, layer);
                    AddLatheVertex(x, y, r1, z1, k, sides, outward, upward, widest, v - length, color, layer);

                    _indices.Add(first);
                    _indices.Add(first + 1);
                    _indices.Add(first + 2);
                    _indices.Add(first);
                    _indices.Add(first + 2);
                    _indices.Add(first + 3);
                }
                v -= length;
            }
        }

        private void AddLatheVertex(float x, float y, float radius, float z, int k, int sides, float outward, float upward, float widest, float v, Vertex3f color, float layer)
        {
            double angle = Math.PI * 2.0 * k / sides;
            float cos = (float)Math.Cos(angle), sin = (float)Math.Sin(angle);
            Vertex3f p = P(x + radius * cos, y + radius * sin, z);
            Vertex3f normal = P(outward * cos, outward * sin, upward);
            Vertex3f tangent = P(-sin, cos, 0.0f);
            Vertex3f up = Cross(normal, tangent);
            float u = (float)angle * widest;
            AddVertex(p, color, normal, tangent, P(layer, u - Dot(p, tangent), v + Dot(p, up)));
        }
    }
}