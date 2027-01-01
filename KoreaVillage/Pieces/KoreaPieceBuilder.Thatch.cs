using Structures;
using OpenGL;
using System;

namespace KoreaVillage
{
    // 초가지붕의 메시. 볏짚을 두껍게 덮어 위로 볼록하고, 모퉁이가 둥글다
    //
    // 용마루에서 처마로 내려가는 선(Ray)을 둘레로 돌려 놓고, 이웃한 두 선 사이를 면으로 채운다
    //   s : 용마루(0)에서 처마(THATCH_LENGTH)까지 내려간 정도. 겉면과 밑면의 높이는 s 만으로 정해진다
    // 밑면은 기와지붕의 밑면과 같은 높이라서 도리, 대들보, 서까래를 그대로 쓴다
    public sealed partial class KoreaPieceBuilder
    {
        private const float THATCH_LENGTH = KoreaPieces.KAN + 0.75f;  // 용마루에서 처마 끝까지의 수평 거리 (m)
        private const float THATCH_RIDGE = 2.02f;                   // 기둥 위에서 볏짚 꼭대기까지의 높이 (m)
        private const float THATCH_EAVE = 0.1f;                     // 기둥 위에서 처마 끝 윗면까지의 높이 (m)
        private const float THATCH_CUT = 0.12f;                     // 처마 끝을 안으로 비스듬히 자른 길이 (m)
        private const float THATCH_CAP = 0.3f;                      // 용마름이 덮는 폭의 절반 (m)
        private const float THATCH_HIP_START = -0.3f;               // 끝지붕에서 용마루가 끝나는 x (m)
        private const int THATCH_ROUND = 4;                         // 모퉁이의 둥근 정도. 2 이면 원, 클수록 네모에 가깝다

        private static readonly int[] THATCH_SEGMENTS = { 6, 4, 2, 2 };     // LOD 마다 처마 쪽으로 나누는 수
        private static readonly int[] THATCH_FANS = { 8, 4, 2, 2 };         // LOD 마다 둥근 모퉁이(90도)를 나누는 수. 짝수여야 모퉁이 끝이 남는다
        private static readonly float[] ROPE_LINES = { 0.75f, 1.35f, 1.95f, 2.5f, 3.0f };   // 가로 새끼줄이 지나는 s

        private static readonly Vertex3f ROPE = new Vertex3f(0.80f, 0.74f, 0.62f);          // 새끼줄. 볏짚 색에 곱한다
        private static readonly Vertex3f CAP = new Vertex3f(0.90f, 0.87f, 0.80f);           // 용마름. 볏짚 색에 곱한다

        /// <summary>용마루에서 처마로 내려가는 선 하나</summary>
        private struct Ray
        {
            public Vertex3f Origin;     // s = 0 인 자리 (높이는 쓰지 않는다)
            public Vertex3f Flow;       // s 가 1 커질 때 옮겨 가는 거리 (수평)
            public Vertex3f Gradient;   // 이 선 위에서 s 가 가장 빨리 커지는 방향 (수평). 법선을 구하는 데 쓴다
            public float End;           // 끝나는 s. THATCH_LENGTH 이면 처마이다
        }

        /// <summary>초가지붕 한 칸. 막힌 끝은 흙벽 박공이다</summary>
        private void BuildThatchRoof(PieceKind kind)
        {
            float half = kind.Width * 0.5f;
            float wall = kind.Depth * 0.5f;
            float support = -kind.Rise;
            _lift = (x, y) => 0.0f;

            for (int side = -1; side <= 1; side += 2)
            {
                AddThatchPlane(P(-half, 0.0f, 0.0f), P(half, 0.0f, 0.0f), P(0.0f, side, 0.0f), THATCH_LENGTH, THATCH_LENGTH, support);
                AddPurlin(-half, half, side * wall, false, support);
                AddPurlin(-half, half, side * MIDDLE_PURLIN, false, support + MIDDLE_PURLIN_Z);
                float outer = IsOpen(side) ? half : half - 0.03f;       // 막힌 끝에서는 박공 안쪽에 둔다
                AddFrame(side < 0 ? -outer : outer - BEAM_HALF, side < 0 ? -outer + BEAM_HALF : outer, false, support);
                if (!IsOpen(side)) AddThatchGable(side * half, side, wall, support);
            }
            AddPurlin(-half, half, 0.0f, false, support + RIDGE_PURLIN_Z);
        }

        /// <summary>초가의 끝 칸. +x 쪽이 바깥이고 모퉁이가 둥글게 돈다</summary>
        private void BuildThatchEnd(PieceKind kind)
        {
            float half = kind.Width * 0.5f;
            float wall = kind.Depth * 0.5f;
            float support = -kind.Rise;
            float squeeze = THATCH_LENGTH / (half + THATCH_LENGTH - wall - THATCH_HIP_START);     // 옆면은 용마루가 짧아지지 않게 앞뒤보다 가파르다
            Vertex3f start = P(THATCH_HIP_START, 0.0f, 0.0f);
            _lift = (x, y) => 0.0f;

            for (int side = -1; side <= 1; side += 2)
            {
                AddThatchPlane(P(-half, 0.0f, 0.0f), start, P(0.0f, side, 0.0f), THATCH_LENGTH, THATCH_LENGTH, support);
                AddThatchFan(start, P(0.0f, side, 0.0f), AXIS_X, squeeze, support);
                AddPurlin(-half, half, side * wall, false, support);
                AddPurlin(-half, 0.5f, side * MIDDLE_PURLIN, false, support + MIDDLE_PURLIN_Z);
            }
            AddPurlin(-wall, wall, half, true, support);
            AddPurlin(-MIDDLE_PURLIN, MIDDLE_PURLIN, 0.4f, true, support + MIDDLE_PURLIN_Z);
            AddPurlin(-half, THATCH_HIP_START, 0.0f, false, support + RIDGE_PURLIN_Z);
            AddFrame(-half, -half + BEAM_HALF, false, support);
        }

        /// <summary>초가의 ㄱ자 모퉁이. -x 쪽과 -y 쪽에 지붕이 이어진다</summary>
        private void BuildThatchCorner(PieceKind kind)
        {
            float half = kind.Width * 0.5f;
            float support = -kind.Rise;
            Vertex3f center = P(0.0f, 0.0f, 0.0f);
            _lift = (x, y) => 0.0f;

            AddThatchFan(center, AXIS_Y, AXIS_X, 1.0f, support);
            for (int i = 0; i < 2; i++)
            {
                Vertex3f flow = i == 0 ? AXIS_Y : AXIS_X;
                Vertex3f start = Scale(i == 0 ? AXIS_X : AXIS_Y, -half);
                bool isAlongY = i == 1;

                AddThatchPlane(start, center, flow, THATCH_LENGTH, THATCH_LENGTH, support);         // 바깥 면
                // 안쪽 면은 회첨에서 끝난다. 용마름이 좁아지기 시작하는 곳에서 한 번 나눈다
                Vertex3f middle = Scale(start, THATCH_CAP / half);
                AddThatchPlane(start, middle, Scale(flow, -1.0f), half, THATCH_CAP, support);
                AddThatchPlane(middle, center, Scale(flow, -1.0f), THATCH_CAP, 0.0f, support);
                AddPurlin(-half, half, half, isAlongY, support);
                AddPurlin(-half, 0.1f, 0.0f, isAlongY, support + RIDGE_PURLIN_Z);
                AddPurlin(-half, MIDDLE_PURLIN, MIDDLE_PURLIN, isAlongY, support + MIDDLE_PURLIN_Z);
                AddPurlin(-half, -MIDDLE_PURLIN, -MIDDLE_PURLIN, isAlongY, support + MIDDLE_PURLIN_Z);
                AddFrame(-half, -half + BEAM_HALF, isAlongY, support);
                AddMainBeam(-BEAM_HALF, BEAM_HALF, isAlongY, support);
            }
            AddKingPost(support, RIDGE_PURLIN_Z);
        }

        /// <summary>용마루가 곧은 면 하나. 새끼줄, 용마름, 서까래까지 만든다</summary>
        /// <param name="from">용마루의 한쪽 끝</param>
        /// <param name="to">용마루의 다른 쪽 끝</param>
        /// <param name="flow">처마 쪽 (수평, 길이 1)</param>
        /// <param name="endFrom">from 에서 끝나는 s</param>
        /// <param name="endTo">to 에서 끝나는 s</param>
        private void AddThatchPlane(Vertex3f from, Vertex3f to, Vertex3f flow, float endFrom, float endTo, float support)
        {
            const float ROPE_STEP = 0.6f;
            const float RAFTER_STEP = 0.4f;
            Ray first = new Ray { Origin = from, Flow = flow, Gradient = flow, End = endFrom };
            Ray last = new Ray { Origin = to, Flow = flow, Gradient = flow, End = endTo };

            // 끝나는 s 가 달라지는 면(회첨)은 용마루 방향으로도 나눈다. 길게 두면 볼록한 겉면이 가운데에서 꺼진다
            int columns = Math.Abs(endFrom - endTo) > THATCH_CAP ? THATCH_FANS[_lod] : 1;
            for (int i = 0; i < columns; i++)
                AddThatchStrip(MixRay(first, last, i / (float)columns), MixRay(first, last, (i + 1) / (float)columns), null, support);
            if (_lod > 0) return;

            // 새끼줄과 서까래는 이웃한 지붕과 간격이 이어지도록 칸의 격자에 놓는다
            Vertex3f along = Normalize(Sub(to, from));
            float start = Dot(from, along);
            float length = Length(Sub(to, from));
            for (float c = FirstLine(start, ROPE_STEP); c < start + length; c += ROPE_STEP)
                AddThatchRope(MixRay(first, last, (c - start) / length), support);

            for (float c = FirstLine(start, RAFTER_STEP); c < start + length; c += RAFTER_STEP)
                AddThatchRafter(MixRay(first, last, (c - start) / length), support);
        }

        /// <summary>둥근 모퉁이(90도). a 방향에서 b 방향으로 돈다</summary>
        /// <param name="origin">모든 선이 모이는 용마루의 끝</param>
        /// <param name="a">앞이나 뒤로 흘러내리는 방향 (길이 1)</param>
        /// <param name="b">옆으로 흘러내리는 방향 (길이 1)</param>
        /// <param name="squeeze">b 방향의 길이를 줄이는 배율. 1 이면 두 방향의 길이가 같다</param>
        private void AddThatchFan(Vertex3f origin, Vertex3f a, Vertex3f b, float squeeze, float support)
        {
            int count = THATCH_FANS[_lod];
            Ray previous = MakeFanRay(origin, a, b, 0.0f, squeeze);
            float u = 0.0f;
            for (int i = 1; i <= count; i++)
            {
                Ray next = MakeFanRay(origin, a, b, i / (float)count, squeeze);
                float width = Length(Sub(next.Flow, previous.Flow)) * THATCH_LENGTH;
                AddThatchStrip(previous, next, u + width * 0.5f, support);
                if (_lod == 0)
                {
                    if (i % 2 == 0 && i < count) AddThatchRope(next, support);
                    AddThatchRafter(MixRay(previous, next, 0.5f), support);
                }
                u += width;
                previous = next;
            }
        }

        /// <summary>이웃한 두 선 사이: 겉면, 밑면, 처마 끝, 용마름, 가로 새끼줄</summary>
        /// <param name="centerU">두 선의 가운데에 올 텍스처 가로 자리 (m). null 이면 위치에서 구해 옆 조각과 이어지게 한다</param>
        private void AddThatchStrip(Ray from, Ray to, float? centerU, float support)
        {
            int segments = THATCH_SEGMENTS[_lod];
            for (int i = 0; i < segments; i++)
            {
                float t0 = i / (float)segments, t1 = (i + 1) / (float)segments;
                AddThatchQuad(from, from.End * t0, from.End * t1, to, to.End * t0, to.End * t1, centerU, support);

                if (_lod >= 2) continue;
                float under0 = Math.Min(from.End, THATCH_LENGTH - THATCH_CUT), under1 = Math.Min(to.End, THATCH_LENGTH - THATCH_CUT);
                Vertex3f a = OnThatchUnder(from, under0 * t0, support), b = OnThatchUnder(to, under1 * t0, support);
                Vertex3f c = OnThatchUnder(to, under1 * t1, support), d = OnThatchUnder(from, under0 * t1, support);
                if (Length(Sub(c, a)) > MIN_SPAN && Length(Sub(d, b)) > MIN_SPAN)
                    AddSheet(a, b, c, d, Shade(WHITE, 0.72f), LAYER_MUD, P(0.0f, 0.0f, -1.0f), Sub(a, d));
            }

            bool isEave = from.End > THATCH_LENGTH - MIN_SPAN && to.End > THATCH_LENGTH - MIN_SPAN;
            if (isEave && _lod < 3)
            {
                Vertex3f a = OnThatch(from, THATCH_LENGTH, support), b = OnThatch(to, THATCH_LENGTH, support);
                Vertex3f c = OnThatchUnder(to, THATCH_LENGTH - THATCH_CUT, support), d = OnThatchUnder(from, THATCH_LENGTH - THATCH_CUT, support);
                AddSheet(a, b, c, d, Shade(WHITE, 0.8f), LAYER_THATCH, Add(from.Flow, P(0.0f, 0.0f, -0.3f)), AXIS_Z, centerU, 0.12f);
            }
            if (_lod >= 2) return;

            // 용마름: 용마루를 덮는 이엉. 결이 용마루를 따라간다
            float cap0 = Math.Min(THATCH_CAP, from.End), cap1 = Math.Min(THATCH_CAP, to.End);
            if (cap0 + cap1 > MIN_SPAN)
            {
                Vertex3f high = P(0.0f, 0.0f, 0.02f);
                Vertex3f top0 = P(from.Origin.x, from.Origin.y, 0.0f), top1 = P(to.Origin.x, to.Origin.y, 0.0f);
                Vertex3f low0 = Add(OnThatch(from, cap0, support), high), low1 = Add(OnThatch(to, cap1, support), high);
                AddSheet(top0, top1, low1, low0, CAP, LAYER_THATCH, AXIS_Z, Sub(low1, low0));
            }

            for (int i = 0; i < ROPE_LINES.Length && _lod == 0; i++)
            {
                // 회첨에서는 줄이 두 면의 만나는 곳까지만 간다
                float s = ROPE_LINES[i];
                float t = to.End >= s ? 1.0f : (from.End - s) / (from.End - to.End);
                if (from.End < s) continue;
                AddRope(OnThatch(from, s, support), OnThatch(MixRay(from, to, t), s, support), Normalize(from.Flow));
            }
        }

        /// <summary>겉면 한 토막. 꼭짓점마다 법선을 주어 둥글게 보이게 한다</summary>
        private void AddThatchQuad(Ray from, float s0, float s1, Ray to, float r0, float r1, float? centerU, float support)
        {
            uint first = (uint)VertexCount;
            AddThatchVertex(from, s0, to, r0, centerU, support);
            AddThatchVertex(to, r0, from, s0, centerU, support);
            AddThatchVertex(to, r1, from, s1, centerU, support);
            AddThatchVertex(from, s1, to, r1, centerU, support);

            _indices.Add(first);
            _indices.Add(first + 1);
            _indices.Add(first + 2);
            _indices.Add(first);
            _indices.Add(first + 2);
            _indices.Add(first + 3);
        }

        /// <summary>겉면의 꼭짓점 하나. 텍스처는 가로가 폭 그대로, 세로가 용마루에서 볏짚을 따라 내려온 거리이다</summary>
        /// <param name="other">맞은편 선</param>
        /// <param name="otherS">맞은편 꼭짓점의 s</param>
        private void AddThatchVertex(Ray ray, float s, Ray other, float otherS, float? centerU, float support)
        {
            Vertex3f p = OnThatch(ray, s, support);
            float slope = (ThatchHeight(s + 0.01f) - ThatchHeight(Math.Max(0.0f, s - 0.01f))) / (s < 0.01f ? s + 0.01f : 0.02f);
            Vertex3f normal = Normalize(P(-slope * ray.Gradient.x, -slope * ray.Gradient.y, 1.0f));
            Vertex3f tangent = Normalize(P(-ray.Gradient.y, ray.Gradient.x, 0.0f));     // 밖에서 볼 때 오른쪽
            Vertex3f up = Cross(normal, tangent);

            float shiftU = 0.0f;
            if (centerU.HasValue)
            {
                Vertex3f across = Sub(p, OnThatch(other, otherS, support));
                float side = Dot(across, tangent) >= 0.0f ? 0.5f : -0.5f;
                shiftU = centerU.Value + side * Length(across) - Dot(p, tangent);
            }
            AddVertex(p, WHITE, normal, tangent, P(LAYER_THATCH, shiftU, GetThatchRun(s) + Dot(p, up)));
        }

        /// <summary>막힌 끝: 볏짚의 옆 마구리와 흙벽 박공</summary>
        /// <param name="x">끝의 x</param>
        /// <param name="end">+x 쪽이면 1, -x 쪽이면 -1</param>
        private void AddThatchGable(float x, int end, float wall, float support)
        {
            int segments = _lod < 2 ? THATCH_SEGMENTS[_lod] : 2;
            Vertex3f outward = P(end, 0.0f, 0.0f);
            for (int side = -1; side <= 1; side += 2)
            {
                Ray ray = new Ray { Origin = P(x, 0.0f, 0.0f), Flow = P(0.0f, side, 0.0f), Gradient = P(0.0f, side, 0.0f), End = THATCH_LENGTH };
                Vertex3f inner = P(-end * 0.02f, 0.0f, 0.0f);
                for (int i = 0; i < segments; i++)
                {
                    float s0 = THATCH_LENGTH * i / segments, s1 = THATCH_LENGTH * (i + 1) / segments;
                    float u0 = Math.Min(s0, THATCH_LENGTH - THATCH_CUT), u1 = Math.Min(s1, THATCH_LENGTH - THATCH_CUT);
                    AddSheet(OnThatch(ray, s0, support), OnThatch(ray, s1, support), OnThatchUnder(ray, u1, support), OnThatchUnder(ray, u0, support),
                        Shade(WHITE, 0.8f), LAYER_THATCH, outward, AXIS_Z);

                    // 박공은 벽 중심선 안쪽만, 볏짚 속까지 올린다
                    float g0 = Math.Min(wall, s0), g1 = Math.Min(wall, s1);
                    if (g1 - g0 < MIN_SPAN) continue;
                    Vertex3f high = P(0.0f, 0.0f, 0.05f);
                    AddSheet(Add(P(x, side * g0, support), inner), Add(P(x, side * g1, support), inner),
                        Add(Add(OnThatchUnder(ray, g1, support), high), inner), Add(Add(OnThatchUnder(ray, g0, support), high), inner), WHITE, LAYER_MUD, outward, AXIS_Z);
                }
            }
        }

        /// <summary>선을 따라 처마까지 내려가는 새끼줄. 처마 끝에서 아래로 감아 묶는다</summary>
        private void AddThatchRope(Ray ray, float support)
        {
            const int SEGMENTS = 6;
            Vertex3f side = Normalize(P(-ray.Flow.y, ray.Flow.x, 0.0f));
            if (ray.End <= THATCH_CAP) return;

            for (int i = 0; i < SEGMENTS; i++)
                AddRope(OnThatch(ray, Mix(THATCH_CAP, ray.End, i / (float)SEGMENTS), support), OnThatch(ray, Mix(THATCH_CAP, ray.End, (i + 1) / (float)SEGMENTS), support), side);
        }

        /// <summary>새끼줄 한 토막. 볏짚 위에 얹힌 납작한 산 모양이다</summary>
        /// <param name="side">줄의 옆 방향 (길이 1)</param>
        private void AddRope(Vertex3f from, Vertex3f to, Vertex3f side)
        {
            const float WIDTH = 0.022f;
            const float HEIGHT = 0.03f;
            Vertex3f along = Sub(to, from);
            if (Length(along) < MIN_SPAN) return;

            Vertex3f normal = Normalize(Cross(along, side));
            if (normal.z < 0.0f) normal = Scale(normal, -1.0f);
            side = Normalize(Cross(normal, along));
            Vertex3f top = Scale(normal, HEIGHT);
            for (int sign = -1; sign <= 1; sign += 2)
            {
                Vertex3f edge = Scale(side, sign * WIDTH);
                AddSheet(Add(from, top), Add(to, top), Add(to, edge), Add(from, edge), ROPE, LAYER_THATCH, Add(top, edge), along);
            }
        }

        /// <summary>선 밑의 서까래 하나</summary>
        private void AddThatchRafter(Ray ray, float support)
        {
            Vertex3f along = Normalize(P(-ray.Flow.y, ray.Flow.x, 0.0f));
            Slope slope = new Slope { Origin = ray.Origin, Flow = ray.Flow, Along = along };
            AddSlopeRafter(slope, 0.0f, 0.0f, Math.Min(ray.End, THATCH_LENGTH - THATCH_CUT - 0.04f), support);
        }

        /// <summary>둥근 모퉁이의 선 하나. t 는 a 방향이 0, b 방향이 1</summary>
        private static Ray MakeFanRay(Vertex3f origin, Vertex3f a, Vertex3f b, float t, float squeeze)
        {
            // (x, y) = 두 방향으로 간 거리. (x^n + y^n)^(1/n) = 1 인 둥근 네모 위의 점을 고른다
            float x = (float)Math.Cos(t * Math.PI * 0.5);
            float y = (float)Math.Sin(t * Math.PI * 0.5);
            float length = (float)Math.Pow(Math.Pow(x, THATCH_ROUND) + Math.Pow(y, THATCH_ROUND), 1.0 / THATCH_ROUND);
            x /= length;
            y /= length;
            return new Ray
            {
                Origin = origin,
                Flow = Add(Scale(a, x), Scale(b, y / squeeze)),
                Gradient = Add(Scale(a, (float)Math.Pow(x, THATCH_ROUND - 1)), Scale(b, squeeze * (float)Math.Pow(y, THATCH_ROUND - 1))),
                End = THATCH_LENGTH
            };
        }

        private static Ray MixRay(Ray a, Ray b, float t)
        {
            return new Ray
            {
                Origin = Add(a.Origin, Scale(Sub(b.Origin, a.Origin), t)),
                Flow = Add(a.Flow, Scale(Sub(b.Flow, a.Flow), t)),
                Gradient = Add(a.Gradient, Scale(Sub(b.Gradient, a.Gradient), t)),
                End = Mix(a.End, b.End, t)
            };
        }

        private static Vertex3f OnThatch(Ray ray, float s, float support)
        {
            Vertex3f p = Add(ray.Origin, Scale(ray.Flow, s));
            return P(p.x, p.y, support + ThatchHeight(s));
        }

        private static Vertex3f OnThatchUnder(Ray ray, float s, float support)
        {
            Vertex3f p = Add(ray.Origin, Scale(ray.Flow, s));
            return P(p.x, p.y, support + RoofHeight(s / ROOF_LENGTH) - ROOF_SHEET);
        }

        /// <summary>기둥 윗면에서 잰 볏짚 겉면의 높이. 용마루가 둥글고 처마로 갈수록 가파르다</summary>
        private static float ThatchHeight(float s)
        {
            return THATCH_RIDGE - (THATCH_RIDGE - THATCH_EAVE) * (float)Math.Pow(s / THATCH_LENGTH, 1.35);
        }

        /// <summary>용마루에서 볏짚을 따라 s 까지 내려온 거리. 이엉 무늬의 세로 자리이다</summary>
        private static float GetThatchRun(float s)
        {
            const int STEPS = 8;
            float run = 0.0f;
            for (int i = 0; i < STEPS; i++)
            {
                float dz = ThatchHeight(s * i / STEPS) - ThatchHeight(s * (i + 1) / STEPS);
                float ds = s / STEPS;
                run += (float)Math.Sqrt(ds * ds + dz * dz);
            }
            return run;
        }
    }
}