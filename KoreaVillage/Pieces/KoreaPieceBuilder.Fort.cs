using OpenGL;
using Structures;
using System;

namespace KoreaVillage
{
    // 궁문의 돌. 큰 성돌을 쌓은 육축, 부채꼴 돌을 돌린 홍예, 여장, 등성계단
    // 높이는 윗면이 0 이고 아래로 -Thickness 까지이다
    public sealed partial class KoreaPieceBuilder
    {
        private const float FORT_LIP = 0.14f;          // 맨 위 돌(미석)이 밖으로 나온 길이 (m)
        private const float FORT_CAP = 0.28f;          // 미석의 두께 (m)
        private const float FORT_FOOT = 0.5f;          // 지대석의 높이 (m)
        private const float ARCH_RING = 0.55f;         // 홍예석의 폭 (m)
        private const float ARCH_RAISE = 0.05f;        // 홍예석이 면에서 나온 길이 (m)

        private static readonly int[] ARCH_SEGMENTS = { 14, 10, 6, 4 };     // LOD 마다 무지개를 나누는 수
        private static readonly Vertex3f ARCH_SHADE = new Vertex3f(0.80f, 0.78f, 0.75f);    // 무지개 안쪽. 성돌에 곱하는 색
        private static readonly Vertex3f LOOPHOLE = new Vertex3f(0.06f, 0.06f, 0.06f);      // 총안의 속

        /// <summary>육축 한 칸</summary>
        private void BuildFortBase(PieceKind kind)
        {
            float halfX = kind.Width * 0.5f, halfY = kind.Depth * 0.5f, bottom = -kind.Thickness;

            AddBox(-halfX, halfX, -halfY, halfY, bottom, 0.0f, WHITE, LAYER_FORT_STONE, Faces.Sides);
            AddFortTop(halfX, halfY);
            AddFortTrim(halfX, halfY, bottom, 0.0f);
        }

        /// <summary>윗면. 박석을 깐다</summary>
        private void AddFortTop(float halfX, float halfY)
        {
            AddTop(halfX, halfY, WHITE, LAYER_PAVING);
        }

        /// <summary>네 변을 두른 미석과 지대석. 옆에 이은 육축 속에 묻히는 쪽은 보이지 않는다</summary>
        /// <param name="open">앞뒤의 지대석을 비우는 너비의 절반 (m). 막혀 있으면 0</param>
        private void AddFortTrim(float halfX, float halfY, float bottom, float open)
        {
            if (_lod == 3) return;

            const float TOP = -0.006f;      // 윗면과 겹쳐 지글거리지 않게 낮춘다
            Faces faces = _lod < 2 ? Faces.All : Faces.Sides | Faces.Top;
            for (int side = -1; side <= 1; side += 2)
            {
                float y0 = side < 0 ? -halfY - FORT_LIP : halfY, y1 = side < 0 ? -halfY : halfY + FORT_LIP;
                float x0 = side < 0 ? -halfX - FORT_LIP : halfX, x1 = side < 0 ? -halfX : halfX + FORT_LIP;
                AddBox(-halfX - FORT_LIP, halfX + FORT_LIP, y0, y1, -FORT_CAP, TOP, CARVED_TINT, LAYER_STONE_BASE, faces);
                AddBox(x0, x1, -halfY, halfY, -FORT_CAP, TOP, CARVED_TINT, LAYER_STONE_BASE, faces);
                if (_lod > 1) continue;

                float foot0 = side < 0 ? -halfY - 0.1f : halfY, foot1 = side < 0 ? -halfY : halfY + 0.1f;
                if (open <= 0.0f) AddBox(-halfX - 0.1f, halfX + 0.1f, foot0, foot1, bottom, bottom + FORT_FOOT, CARVED_TINT, LAYER_STONE_BASE, faces);
                else
                {
                    AddBox(-halfX - 0.1f, -open, foot0, foot1, bottom, bottom + FORT_FOOT, CARVED_TINT, LAYER_STONE_BASE, faces);
                    AddBox(open, halfX + 0.1f, foot0, foot1, bottom, bottom + FORT_FOOT, CARVED_TINT, LAYER_STONE_BASE, faces);
                }
                AddBox(side < 0 ? -halfX - 0.1f : halfX, side < 0 ? -halfX : halfX + 0.1f, -halfY, halfY, bottom, bottom + FORT_FOOT, CARVED_TINT, LAYER_STONE_BASE, faces);
            }
        }

        /// <summary>홍예: 곧은 벽 위에 반원을 얹은 굴. 앞뒤에 부채꼴의 홍예석을 돌린다</summary>
        private void BuildFortArch(PieceKind kind)
        {
            float halfX = kind.Width * 0.5f, halfY = kind.Depth * 0.5f, bottom = -kind.Thickness;
            float radius = kind.OpeningWidth * 0.5f, spring = -kind.LintelHeight - radius;      // 반원이 시작하는 높이
            int count = ARCH_SEGMENTS[_lod];
            Func<int, float, Vertex3f> at = (i, r) =>
            {
                double angle = Math.PI * (1.0 - i / (double)count);      // 왼쪽에서 오른쪽으로
                return P((float)Math.Cos(angle) * r, 0.0f, spring + (float)Math.Sin(angle) * r);
            };

            AddBox(-halfX, halfX, -halfY, halfY, bottom, 0.0f, WHITE, LAYER_FORT_STONE, Faces.Ends);
            AddFortTop(halfX, halfY);
            AddFortTrim(halfX, halfY, bottom, radius + ARCH_RING);

            for (int side = -1; side <= 1; side += 2)
            {
                float y = side * halfY;
                Vertex3f normal = P(0.0f, side, 0.0f), tangent = P(-side, 0.0f, 0.0f);
                AddFace(P(-halfX, y, bottom), P(-radius, y, bottom), P(-radius, y, 0.0f), P(-halfX, y, 0.0f), WHITE, normal, tangent, LAYER_FORT_STONE, 0.0f, 0.0f);
                AddFace(P(radius, y, bottom), P(halfX, y, bottom), P(halfX, y, 0.0f), P(radius, y, 0.0f), WHITE, normal, tangent, LAYER_FORT_STONE, 0.0f, 0.0f);
                for (int i = 0; i < count; i++)
                {
                    Vertex3f a = at(i, radius), b = at(i + 1, radius);
                    AddFace(P(a.x, y, a.z), P(b.x, y, b.z), P(b.x, y, 0.0f), P(a.x, y, 0.0f), WHITE, normal, tangent, LAYER_FORT_STONE, 0.0f, 0.0f);
                }
                if (_lod < 3) AddArchRing(at, count, side, halfY, radius, spring, bottom);
            }

            // 굴의 안쪽
            for (int side = -1; side <= 1; side += 2)
                AddSheet(P(side * radius, -halfY, bottom), P(side * radius, halfY, bottom), P(side * radius, halfY, spring), P(side * radius, -halfY, spring), ARCH_SHADE, LAYER_FORT_STONE, P(-side, 0.0f, 0.0f), AXIS_Z);
            for (int i = 0; i < count; i++)
            {
                Vertex3f a = at(i, radius), b = at(i + 1, radius);
                Vertex3f inward = P(-(a.x + b.x), 0.0f, spring * 2.0f - a.z - b.z);
                float run = radius * (float)Math.PI * i / count;      // 반원을 따라 간 거리. 돌의 줄이 굴을 따라 이어진다
                AddFace(P(a.x, -halfY, a.z), P(a.x, halfY, a.z), P(b.x, halfY, b.z), P(b.x, -halfY, b.z), ARCH_SHADE, Normalize(inward), AXIS_Y, LAYER_FORT_STONE, 0.0f, run);
            }
        }

        /// <summary>한쪽 면의 홍예석과, 그 밑의 선단석</summary>
        private void AddArchRing(Func<int, float, Vertex3f> at, int count, int side, float halfY, float radius, float spring, float bottom)
        {
            float y = side * (halfY + ARCH_RAISE), flat = side * halfY;
            Vertex3f normal = P(0.0f, side, 0.0f);
            for (int i = 0; i < count; i++)
            {
                bool isKey = i == count / 2 || (count % 2 == 0 && i == count / 2 - 1);
                Vertex3f a = at(i, radius), b = at(i + 1, radius), c = at(i + 1, radius + ARCH_RING), d = at(i, radius + ARCH_RING);
                Vertex3f middle = P(a.x + b.x, 0.0f, a.z + b.z - spring * 2.0f);      // 바깥쪽. 돌의 결이 무지개를 가로지른다
                AddSheet(P(a.x, y, a.z), P(b.x, y, b.z), P(c.x, y, c.z), P(d.x, y, d.z), Shade(CARVED_TINT, isKey ? 1.06f : i % 2 == 0 ? 1.0f : 0.88f), LAYER_STONE_BASE, normal, middle, 0.3f, 0.02f);
                if (_lod > 1) continue;
                AddSheet(P(d.x, y, d.z), P(c.x, y, c.z), P(c.x, flat, c.z), P(d.x, flat, d.z), CARVED_TINT, LAYER_STONE_BASE, middle, normal);
                AddSheet(P(a.x, y, a.z), P(b.x, y, b.z), P(b.x, flat, b.z), P(a.x, flat, a.z), SHADE_TINT, LAYER_STONE_BASE, Scale(middle, -1.0f), normal);
            }
            for (int end = -1; end <= 1; end += 2)
            {
                float x0 = end < 0 ? -radius - ARCH_RING : radius, x1 = end < 0 ? -radius : radius + ARCH_RING;
                AddBox(x0, x1, side < 0 ? y : flat, side < 0 ? flat : y, bottom, spring, CARVED_TINT, LAYER_STONE_BASE, Faces.Sides);
            }
        }

        /// <summary>여장: 총안을 낸 담 한 타에 지붕돌을 덮는다. 타와 타 사이가 조금 벌어진다</summary>
        private void BuildParapet(PieceKind kind)
        {
            const float BODY = 0.19f;       // 몸체의 두께의 절반 (m)
            const float GAP = 0.06f;        // 타 사이의 틈의 절반 (m)
            const float CAP = 0.26f;        // 지붕돌의 높이 (m)
            float half = kind.Width * 0.5f, depth = kind.Depth * 0.5f, bottom = -kind.Thickness;

            if (_lod >= 2)
            {
                AddBox(-half, half, -BODY, BODY, bottom, -0.1f, WHITE, LAYER_FORT_STONE, _lod == 2 ? Faces.Sides | Faces.Top : Faces.Front | Faces.Back);
                return;
            }
            AddBox(-half, half, -BODY, BODY, bottom, bottom + 0.35f, WHITE, LAYER_FORT_STONE, Faces.Sides | Faces.Top);
            AddBox(-half + GAP, half - GAP, -BODY + 0.005f, BODY - 0.005f, bottom + 0.35f, -CAP, WHITE, LAYER_FORT_STONE, Faces.Sides);
            AddBox(-half + GAP * 0.4f, half - GAP * 0.4f, -depth, depth, -CAP, -CAP + 0.08f, CARVED_TINT, LAYER_STONE_BASE, Faces.Sides | Faces.Bottom);
            float x = half - GAP * 0.4f;
            for (int side = -1; side <= 1; side += 2)
            {
                AddSheet(P(-x, side * depth, -CAP + 0.08f), P(x, side * depth, -CAP + 0.08f), P(x, 0.0f, 0.0f), P(-x, 0.0f, 0.0f), CARVED_TINT, LAYER_STONE_BASE, AXIS_Z, P(0.0f, -side, 0.3f));
                AddSheet(P(side * x, -depth, -CAP + 0.08f), P(side * x, depth, -CAP + 0.08f), P(side * x, 0.0f, 0.0f), P(side * x, 0.0f, 0.0f), CARVED_TINT, LAYER_STONE_BASE, P(side, 0.0f, 0.0f), AXIS_Z);
                for (int i = -1; i <= 1; i++)
                    AddPanel(i * 0.72f - 0.09f, i * 0.72f + 0.09f, side * (BODY + 0.002f), bottom + 0.46f, bottom + 0.72f, LOOPHOLE, LAYER_PLASTER);      // 총안
            }
        }

        /// <summary>등성계단: 성돌 몸체에 돌 디딤판, 양옆에 비스듬한 소맷돌</summary>
        private void BuildFortStairs(PieceKind kind)
        {
            float half = kind.Width * 0.5f, halfDepth = kind.Depth * 0.5f, low = -kind.Thickness;
            float run = kind.StairRun, rise = kind.StairRise;
            int steps = kind.StepCount;

            for (int side = -1; side <= 1; side += 2)
                AddSheet(P(side * half, -halfDepth, low), P(side * half, halfDepth, low), P(side * half, halfDepth, 0.0f), P(side * half, -halfDepth, -rise * steps), WHITE, LAYER_FORT_STONE, P(side, 0.0f, 0.0f), AXIS_Z);
            AddBox(-half, half, -halfDepth, halfDepth, low, -rise, WHITE, LAYER_FORT_STONE, Faces.Back);
            if (_lod >= 2)
            {
                AddSheet(P(-half, -halfDepth, -rise * steps), P(half, -halfDepth, -rise * steps), P(half, halfDepth, 0.0f), P(-half, halfDepth, 0.0f), SHADE_TINT, LAYER_STONE_BASE, AXIS_Z, AXIS_Y);
                return;
            }
            for (int i = 0; i < steps; i++)
            {
                float top = -(i + 1) * rise, y1 = halfDepth - i * run, y0 = y1 - run;
                AddBox(-half, half, y0, y1, Math.Max(low, top - rise), top, WHITE, LAYER_STONE_BASE, Faces.Front);
                AddFace(P(-half, y0, top), P(half, y0, top), P(half, y1, top), P(-half, y1, top), WHITE, AXIS_Z, AXIS_X, LAYER_PAVING, 0.0f, 0.0f);
            }
            for (int side = -1; side <= 1; side += 2)
            {
                float x0 = side < 0 ? -half - 0.02f : half - 0.24f;
                AddSlope(x0, x0 + 0.26f, halfDepth, -rise * steps, 0.3f, CARVED_TINT);
            }
        }
    }
}
