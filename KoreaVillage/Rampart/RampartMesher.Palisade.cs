using OpenGL;
using Structures;
using System;

namespace KoreaVillage
{
    // 목책: 끝을 깎은 말뚝을 줄지어 세우고, 아래 절반은 싸리를 엮는다. 안쪽에 가로장을 댄다
    public sealed partial class RampartMesher
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const float STAKE_SPACING = 0.27f;      // 말뚝의 간격 (m)
        private const float STAKE_RADIUS = 0.125f;      // 말뚝의 반지름 (m)
        private const float STAKE_TIP = 0.28f;          // 깎은 끝의 높이 (m)
        private const float STAKE_JITTER = 0.08f;       // 말뚝마다 다른 높이의 절반 (m)
        private const float WEAVE_HEIGHT = 1.15f;       // 땅에서 싸리를 엮은 높이 (m)
        private const float WEAVE_OFFSET = 0.16f;       // 선에서 싸리까지 (m)
        private const float RAIL_DROP = 0.55f;          // 말뚝 끝에서 가로장까지 (m)
        private const float RAIL_SIZE = 0.11f;          // 가로장의 굵기 (m)
        private const float WOOD = PieceMesher.LAYER_WOOD;                      // 나무
        private const float BRUSH = KoreaPieceBuilder.LAYER_BRUSH;              // 싸리

        private static readonly Vertex3f BARK = new Vertex3f(0.80f, 0.72f, 0.62f);      // 말뚝에 곱하는 색
        private static readonly Vertex3f CUT = new Vertex3f(1.25f, 1.15f, 0.90f);       // 깎은 끝에 곱하는 색

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>목책의 마디 하나</summary>
        private void BuildPalisadeBay(RampartRun run, int i)
        {
            RampartRun.Station a = run.Stations[i], b = run.Stations[i + 1];
            float height = _chunk.Profile.Height;
            float liftA = GetLift(run, i), liftB = GetLift(run, i + 1);
            float lowA = Math.Min(a.OuterBottom, a.InnerBottom), lowB = Math.Min(b.OuterBottom, b.InnerBottom);
            Vertex3f outward = new Vertex3f(run.OutX, run.OutY, 0.0f), inward = new Vertex3f(-run.OutX, -run.OutY, 0.0f);
            Vertex3f along = new Vertex3f(run.DirX, run.DirY, 0.0f);

            if (_lod == 2)
            {
                // 먼 곳은 안팎의 두 면만
                AddWall(On(run, i, 0.0f, lowA, liftA), On(run, i + 1, 0.0f, lowB, liftB), On(run, i + 1, 0.0f, b.Top, liftB), On(run, i, 0.0f, a.Top, liftA), outward, WOOD, BARK);
                AddWall(On(run, i, -0.02f, lowA, liftA), On(run, i + 1, -0.02f, lowB, liftB), On(run, i + 1, -0.02f, b.Top, liftB), On(run, i, -0.02f, a.Top, liftA), inward, WOOD, BARK);
                return;
            }

            // 말뚝
            Spot from = On(run, i, 0.0f, a.Top, liftA), to = On(run, i + 1, 0.0f, b.Top, liftB);
            int count = Math.Max(1, (int)Math.Round((b.S - a.S) / STAKE_SPACING));
            for (int k = 0; k < count; k++)
            {
                float t = (k + 0.5f) / count;
                AddStake(Mix(from, to, t), lowA + (lowB - lowA) * t, outward);
            }

            // 싸리. 위를 기준으로 무늬를 맞춘다
            float weaveA = a.Top - height + WEAVE_HEIGHT, weaveB = b.Top - height + WEAVE_HEIGHT;
            for (int side = -1; side <= 1; side += 2)
            {
                float offset = side * WEAVE_OFFSET;
                Spot topA = On(run, i, offset, weaveA, liftA), topB = On(run, i + 1, offset, weaveB, liftB);
                Spot footA = Level(topA, a.Top - height - 0.6f), footB = Level(topB, b.Top - height - 0.6f);
                topA.Base = footA.Base = weaveA;
                topB.Base = footB.Base = weaveB;
                AddWall(footA, footB, topB, topA, side > 0 ? outward : inward, BRUSH, PLAIN);
            }
            AddFloor(On(run, i, -WEAVE_OFFSET, weaveA, liftA), On(run, i + 1, -WEAVE_OFFSET, weaveB, liftB),
                On(run, i + 1, WEAVE_OFFSET, weaveB, liftB), On(run, i, WEAVE_OFFSET, weaveA, liftA), along, BRUSH, PLAIN);

            // 안쪽의 가로장
            const float BACK = -STAKE_RADIUS - RAIL_SIZE * 0.5f;
            Spot railA = On(run, i, BACK, a.Top - RAIL_DROP, liftA), railB = On(run, i + 1, BACK, b.Top - RAIL_DROP, liftB);
            AddWall(Lower(railA, RAIL_SIZE), Lower(railB, RAIL_SIZE), railB, railA, inward, WOOD, BARK);
            if (_lod == 0)
            {
                Spot backA = On(run, i, -STAKE_RADIUS * 0.6f, a.Top - RAIL_DROP, liftA), backB = On(run, i + 1, -STAKE_RADIUS * 0.6f, b.Top - RAIL_DROP, liftB);
                AddFloor(railA, railB, backB, backA, along, WOOD, BARK);
                AddFloor(Lower(railA, RAIL_SIZE), Lower(railB, RAIL_SIZE), Lower(backB, RAIL_SIZE), Lower(backA, RAIL_SIZE), along, WOOD, BARK, true);
            }
        }

        /// <summary>
        /// 끝을 깎은 말뚝 하나. 굵기와 높이, 색은 월드의 자리로 정하므로 LOD 가 바뀌어도 같다
        /// </summary>
        /// <param name="top">말뚝의 자리. 높이는 끝의 높이이다</param>
        /// <param name="bottom">밑 (월드)</param>
        /// <param name="front">첫 면이 향하는 쪽</param>
        private void AddStake(Spot top, float bottom, Vertex3f front)
        {
            double seed = Math.Floor((_chunk.X + top.X) * 7.0) * 12.9898 + Math.Floor((_chunk.Y + top.Y) * 7.0) * 78.233;
            double noise = Math.Sin(seed) * 43758.5453;
            float random = (float)(noise - Math.Floor(noise));
            float radius = STAKE_RADIUS * (0.9f + 0.2f * random);
            float apex = top.Z + STAKE_JITTER * (random * 2.0f - 1.0f), shoulder = apex - STAKE_TIP;
            float shade = 0.85f + 0.25f * (random * 7.0f % 1.0f);
            Vertex3f bark = new Vertex3f(BARK.x * shade, BARK.y * shade, BARK.z * shade);

            int sides = _lod == 0 ? 6 : 4;
            double start = Math.Atan2(front.y, front.x) - Math.PI / sides;
            Spot point = Level(top, apex);
            for (int k = 0; k < sides; k++)
            {
                double angle0 = start + k * Math.PI * 2.0 / sides, angle1 = start + (k + 1) * Math.PI * 2.0 / sides, middle = (angle0 + angle1) * 0.5;
                Spot c0 = Shift(top, new Vertex3f((float)Math.Cos(angle0), (float)Math.Sin(angle0), 0.0f), radius);
                Spot c1 = Shift(top, new Vertex3f((float)Math.Cos(angle1), (float)Math.Sin(angle1), 0.0f), radius);
                float nx = (float)Math.Cos(middle), ny = (float)Math.Sin(middle);
                AddWall(Level(c0, bottom), Level(c1, bottom), Level(c1, shoulder), Level(c0, shoulder), new Vertex3f(nx, ny, 0.0f), WOOD, bark);
                AddWall(Level(c0, shoulder), Level(c1, shoulder), point, point, Tilt(nx, ny, radius / STAKE_TIP), WOOD, CUT);
            }
        }
    }
}
