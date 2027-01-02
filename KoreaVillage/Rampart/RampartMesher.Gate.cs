using OpenGL;
using System;
using System.Collections.Generic;

namespace KoreaVillage
{
    // 나무 문: 두 기둥과 인방, 윗가로대, 그 사이의 살. 양옆은 목책의 말뚝이 잇는다. 문짝은 없다
    public sealed partial class RampartMesher
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const float POST_HALF = 0.225f;         // 기둥의 굵기의 절반 (m)
        private const float LINTEL_LOW = 3.3f;          // 땅에서 인방의 밑까지. 말 탄 사람이 지나간다 (m)
        private const float LINTEL_HIGH = 3.62f;        // 인방의 위 (m)
        private const float BEAM_LOW = 4.05f;           // 윗가로대의 밑 (m)
        private const float BEAM_HIGH = 4.2f;           // 윗가로대의 위 (m)
        private const float POST_TOP = 4.45f;           // 기둥의 끝 (m)
        private const float BAR_TOP = 4.6f;             // 살의 끝 (m)
        private const float BAR_SPACING = 0.5f;         // 살의 간격 (m)
        private const float BAR_RADIUS = 0.05f;         // 살의 반지름 (m)

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>나무 문마다 토막 하나를 더한다.</summary>
        private static void SplitGates(RampartShape shape, List<Chunk> output)
        {
            Rampart rampart = shape.Rampart;
            for (int i = 0; i < rampart.PointCount; i++)
            {
                RampartPoint point = rampart.GetPoint(i);
                if (!RampartShape.IsWoodGate(point) || (rampart.GetLegBefore(i) < 0 && rampart.GetLegAfter(i) < 0)) continue;
                float ground = point.Top - rampart.Profile.Height;
                output.Add(new Chunk
                {
                    Profile = rampart.Profile, IsOuterLeft = rampart.IsOuterLeft, Gate = point, X = point.X, Y = point.Y,
                    Radius = point.GateHalf + 1.0f, MinZ = ground - 2.0f, MaxZ = ground + BAR_TOP + 0.5f
                });
            }
        }

        /// <summary>나무 문</summary>
        private void BuildWoodGate(Chunk chunk)
        {
            RampartPoint gate = chunk.Gate;
            float ground = gate.Top - chunk.Profile.Height, bottom = ground - 1.0f;
            float lift = _lift(gate.X, gate.Y, ground);
            RampartRun.GetOut(gate.GateX, gate.GateY, chunk.IsOuterLeft, out float outX, out float outY);
            Vertex3f outward = new Vertex3f(outX, outY, 0.0f);
            Func<float, float, float, Spot> at = (along, offset, z) =>
                ToSpot(gate.X + (double)gate.GateX * along + (double)outX * offset, gate.Y + (double)gate.GateY * along + (double)outY * offset, z, lift);

            const float POST = RampartShape.WOOD_GATE_OPENING + POST_HALF;      // 기둥의 가운데
            for (int side = -1; side <= 1; side += 2)
            {
                float middle = side * POST;
                AddBlock(at, gate, outward, middle - POST_HALF, middle + POST_HALF, POST_HALF, bottom, ground + POST_TOP, BARK);
            }
            AddBlock(at, gate, outward, -POST - 0.45f, POST + 0.45f, 0.19f, ground + LINTEL_LOW, ground + LINTEL_HIGH, BARK);
            AddBlock(at, gate, outward, -POST - 0.55f, POST + 0.55f, 0.11f, ground + BEAM_LOW, ground + BEAM_HIGH, BARK);
            if (_lod == 2) return;

            // 인방 위의 살
            int bars = (int)((RampartShape.WOOD_GATE_OPENING * 2.0f) / BAR_SPACING);
            for (int i = 0; i < bars; i++)
            {
                float along = (i - (bars - 1) * 0.5f) * BAR_SPACING;
                AddBlock(at, gate, outward, along - BAR_RADIUS, along + BAR_RADIUS, BAR_RADIUS, ground + LINTEL_HIGH, ground + BAR_TOP, CUT);
            }

            // 기둥과 성벽 사이: 말뚝과 싸리
            float from = POST + POST_HALF, to = gate.GateHalf, height = chunk.Profile.Height, weave = ground + WEAVE_HEIGHT;
            for (int side = -1; side <= 1; side += 2)
            {
                int count = Math.Max(1, (int)Math.Round((to - from) / STAKE_SPACING));
                for (int i = 0; i < count; i++) AddStake(at(side * (from + (to - from) * (i + 0.5f) / count), 0.0f, ground + height), bottom, outward);
                for (int face = -1; face <= 1; face += 2)
                {
                    float offset = face * WEAVE_OFFSET;
                    Spot low0 = at(side * from, offset, ground - 0.6f), low1 = at(side * to, offset, ground - 0.6f);
                    Spot high1 = at(side * to, offset, weave), high0 = at(side * from, offset, weave);
                    low0.Base = low1.Base = high0.Base = high1.Base = weave;
                    AddWall(low0, low1, high1, high0, face > 0 ? outward : new Vertex3f(-outward.x, -outward.y, 0.0f), BRUSH, PLAIN);
                }
            }
        }

        /// <summary>문의 방향에 맞춘 네모 토막: 네 옆면과 위아래</summary>
        /// <param name="a0">문을 따라 시작하는 자리 (m)</param>
        /// <param name="a1">끝나는 자리 (m)</param>
        /// <param name="half">두께의 절반 (m)</param>
        private void AddBlock(Func<float, float, float, Spot> at, RampartPoint gate, Vertex3f outward, float a0, float a1, float half, float z0, float z1, Vertex3f color)
        {
            Vertex3f along = new Vertex3f(gate.GateX, gate.GateY, 0.0f), back = new Vertex3f(-along.x, -along.y, 0.0f), inward = new Vertex3f(-outward.x, -outward.y, 0.0f);
            AddWall(at(a0, half, z0), at(a1, half, z0), at(a1, half, z1), at(a0, half, z1), outward, WOOD, color);
            AddWall(at(a0, -half, z0), at(a1, -half, z0), at(a1, -half, z1), at(a0, -half, z1), inward, WOOD, color);
            AddWall(at(a0, -half, z0), at(a0, half, z0), at(a0, half, z1), at(a0, -half, z1), back, WOOD, color);
            AddWall(at(a1, -half, z0), at(a1, half, z0), at(a1, half, z1), at(a1, -half, z1), along, WOOD, color);
            AddFloor(at(a0, -half, z1), at(a1, -half, z1), at(a1, half, z1), at(a0, half, z1), along, WOOD, color);
            AddFloor(at(a0, -half, z0), at(a1, -half, z0), at(a1, half, z0), at(a0, half, z0), along, WOOD, color, true);
        }
    }
}
