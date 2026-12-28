using OpenGL;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Structures
{
    /// <summary>
    /// 말 등에 싣는 짐의 종류
    /// </summary>
    public enum PackLoad
    {
        None = 0,       // 빈 등
        Rice,           // 볏섬. 헛간과 곳간에서 싣는다
        Straw,          // 볏단. 짚가리에서 싣는다
        Firewood,       // 장작. 장작더미에서 싣는다
        Count
    }

    /// <summary>
    /// 말뚝, 줄, 짐의 꼭짓점
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct TetherVertex
    {
        public Vertex3f Position;       // 자리
        public Vertex3f Normal;         // 법선
        public Vertex3f Color;          // 색
    }

    /// <summary>
    /// # 말 등의 짐 모양 (PackLoadMesh)
    /// 길마(짐을 얹는 나무 안장)와 그 위에 실은 짐의 삼각형. 종류마다 한 번 만들어 GPU 에 올리고 모든 말이 함께 쓴다
    ///
    /// - 원점은 등의 윗면 한가운데, +X 는 앞, +Y 는 왼쪽, +Z 는 위 (m)
    /// - 짐은 양쪽에 하나씩 걸고 위에 하나를 얹는다. 너비는 1.36 m 로 대문(1.6 m)을 지나간다
    ///
    /// ---
    /// > 텍스처 없이 꼭짓점의 색으로 그린다. 짚과 나무껍질은 면마다 밝기를 조금씩 달리한다
    /// </summary>
    internal sealed class PackLoadMesh
    {
        private const float SIDE_Y = 0.47f;                 // 옆에 건 짐의 가운데 (m)
        private const float SIDE_Z = -0.24f;                // 옆에 건 짐의 높이 (m)
        private const float TOP_Z = 0.30f;                  // 위에 얹은 짐의 높이 (m)
        private const float BAND_WIDTH = 0.026f;            // 묶은 새끼줄의 폭 (m)
        private const float STRAW_GRAIN = 0.55f;            // 짚 한 줄기마다 밝기를 흩는 정도

        private static readonly Vertex3f SADDLE_COLOR = new Vertex3f(0.42f, 0.31f, 0.21f);      // 길마의 나무
        private static readonly Vertex3f PAD_COLOR = new Vertex3f(0.55f, 0.46f, 0.30f);         // 등에 댄 짚 언치
        private static readonly Vertex3f BAND_COLOR = new Vertex3f(0.47f, 0.37f, 0.23f);        // 묶은 새끼줄
        private static readonly Vertex3f SACK_COLOR = new Vertex3f(0.66f, 0.55f, 0.34f);        // 볏섬의 짚
        private static readonly Vertex3f STRAW_COLOR = new Vertex3f(0.74f, 0.63f, 0.38f);       // 볏단
        private static readonly Vertex3f BARK_COLOR = new Vertex3f(0.36f, 0.28f, 0.20f);        // 장작의 껍질
        private static readonly Vertex3f LOG_END_COLOR = new Vertex3f(0.70f, 0.56f, 0.38f);     // 장작의 마구리

        private readonly List<TetherVertex> _vertices = new List<TetherVertex>();       // 삼각형의 꼭짓점
        private readonly Random _random;                                                // 밝기와 자리를 흩는 난수

        private PackLoadMesh(PackLoad load)
        {
            _random = new Random((int)load);
            AddSaddle();
            for (int side = -1; side <= 1; side += 2) AddBundle(load, side * SIDE_Y, SIDE_Z);
            AddBundle(load, 0.0f, TOP_Z);
        }

        /// <summary>짐의 모양을 만든다.</summary>
        /// <param name="load">짐의 종류 (`None` 은 안 된다)</param>
        /// <returns>삼각형의 꼭짓점 (셋씩)</returns>
        public static List<TetherVertex> Create(PackLoad load)
        {
            if (load <= PackLoad.None || load >= PackLoad.Count) throw new ArgumentOutOfRangeException(nameof(load));

            return new PackLoadMesh(load)._vertices;
        }

        /// <summary>길마: 등에 댄 짚 언치, 앞뒤의 갈라진 가지, 둘을 잇는 막대, 배에 두른 띠</summary>
        private void AddSaddle()
        {
            const float HALF_LENGTH = 0.27f;        // 언치의 길이의 절반 (m)
            const float ARCH_X = 0.21f;             // 가운데에서 앞뒤 가지까지의 거리 (m)
            const float BEAM = 0.028f;              // 가지와 막대의 굵기의 절반 (m)

            // 등의 단면을 따라 덮은 언치 (왼쪽 끝에서 오른쪽 끝으로)
            float[] y = { 0.34f, 0.31f, 0.24f, 0.13f, 0.0f, -0.13f, -0.24f, -0.31f, -0.34f };
            float[] z = { -0.44f, -0.27f, -0.10f, 0.01f, 0.05f, 0.01f, -0.10f, -0.27f, -0.44f };
            for (int i = 0; i + 1 < y.Length; i++)
            {
                Vertex3f a = new Vertex3f(HALF_LENGTH, y[i], z[i]), b = new Vertex3f(HALF_LENGTH, y[i + 1], z[i + 1]);
                Vertex3f c = new Vertex3f(-HALF_LENGTH, y[i + 1], z[i + 1]), d = new Vertex3f(-HALF_LENGTH, y[i], z[i]);
                Vertex3f normal = new Vertex3f(0.0f, z[i + 1] - z[i], y[i] - y[i + 1]).Normalized;
                Vertex3f color = Shade(PAD_COLOR, 0.12f);
                AddTriangle(a, b, c, normal, normal, normal, color);
                AddTriangle(a, c, d, normal, normal, normal, color);
            }

            for (int end = -1; end <= 1; end += 2)
                for (int side = -1; side <= 1; side += 2)
                    AddBeam(new Vertex3f(end * ARCH_X, -side * 0.05f, 0.17f), new Vertex3f(end * ARCH_X, side * 0.33f, -0.22f), BEAM, SADDLE_COLOR);
            for (int side = -1; side <= 1; side += 2)
            {
                AddBeam(new Vertex3f(-ARCH_X - 0.06f, side * 0.13f, 0.03f), new Vertex3f(ARCH_X + 0.06f, side * 0.13f, 0.03f), BEAM * 0.8f, SADDLE_COLOR);
                AddBeam(new Vertex3f(-ARCH_X - 0.06f, side * 0.30f, -0.17f), new Vertex3f(ARCH_X + 0.06f, side * 0.30f, -0.17f), BEAM * 0.8f, SADDLE_COLOR);
            }

            float[] girthY = { 0.335f, 0.33f, 0.24f, 0.0f, -0.24f, -0.33f, -0.335f };
            float[] girthZ = { -0.40f, -0.55f, -0.70f, -0.76f, -0.70f, -0.55f, -0.40f };
            for (int i = 0; i + 1 < girthY.Length; i++)
                AddBeam(new Vertex3f(0.0f, girthY[i], girthZ[i]), new Vertex3f(0.0f, girthY[i + 1], girthZ[i + 1]), 0.016f, BAND_COLOR);
        }

        /// <summary>짐 한 묶음</summary>
        private void AddBundle(PackLoad load, float y, float z)
        {
            if (load == PackLoad.Rice) AddSack(y, z);
            else if (load == PackLoad.Straw) AddSheaf(y, z);
            else AddLogs(y, z);
        }

        /// <summary>볏섬: 짚으로 엮은 섬을 새끼줄 다섯 줄로 묶었다. 줄 사이는 볼록하고 양 끝에 짚이 비어져 나온다</summary>
        private void AddSack(float y, float z)
        {
            const int SIDES = 20;
            const int BANDS = 5;                // 묶은 줄의 수
            const float HALF = 0.37f;           // 길이의 절반 (m)
            const float WAIST = 0.185f;         // 묶인 곳의 반지름 (m)
            const float BULGE = 0.205f;         // 볼록한 곳의 반지름 (m)
            float step = HALF * 2.0f / BANDS;
            for (int i = 0; i < BANDS; i++)
            {
                float x0 = -HALF + i * step, x1 = x0 + step * 0.5f, x2 = x0 + step;
                float start = i == 0 ? WAIST * 0.72f : WAIST, stop = i == BANDS - 1 ? WAIST * 0.72f : WAIST;
                AddTube(y, z, x0, x1, start, BULGE, SIDES, SACK_COLOR, STRAW_GRAIN);
                AddTube(y, z, x1, x2, BULGE, stop, SIDES, SACK_COLOR, STRAW_GRAIN);
                if (i > 0) AddBand(y, z, x0, WAIST + 0.008f, 12);
            }
            for (int end = -1; end <= 1; end += 2)
            {
                AddCap(y, z, end * HALF, WAIST * 0.72f, SIDES, end, Scale(SACK_COLOR, 0.7f));
                AddFray(y, z, end * (HALF - 0.01f), WAIST * 0.72f, end, 0.045f, 0.0f, SACK_COLOR);
            }
        }

        /// <summary>볏단: 가운데를 묶어 양 끝이 벌어진 짚. 뿌리 쪽은 가지런하고 이삭 쪽은 길게 풀렸다</summary>
        private void AddSheaf(float y, float z)
        {
            const int SIDES = 22;
            float[] x = { -0.44f, -0.28f, 0.0f, 0.20f, 0.36f };
            float[] radius = { 0.195f, 0.175f, 0.135f, 0.17f, 0.18f };
            for (int i = 0; i + 1 < x.Length; i++) AddTube(y, z, x[i], x[i + 1], radius[i], radius[i + 1], SIDES, STRAW_COLOR, STRAW_GRAIN * 1.2f);
            AddCap(y, z, x[0], radius[0], SIDES, -1.0f, Scale(STRAW_COLOR, 0.62f));
            AddCap(y, z, x[x.Length - 1], radius[radius.Length - 1], SIDES, 1.0f, Scale(STRAW_COLOR, 0.6f));
            AddFray(y, z, x[0], radius[0], -1.0f, 0.06f, 0.01f, STRAW_COLOR);
            AddFray(y, z, x[x.Length - 1] - 0.02f, radius[radius.Length - 1], 1.0f, 0.17f, 0.05f, STRAW_COLOR);
            AddFray(y, z, x[x.Length - 1] - 0.02f, radius[radius.Length - 1] * 0.6f, 1.0f, 0.2f, 0.02f, STRAW_COLOR);
            AddBand(y, z, 0.0f, 0.145f, 12);
        }

        /// <summary>끝에서 비어져 나온 짚. 가는 세모를 둘러 세운다</summary>
        /// <param name="direction">나온 쪽 (-1 = 뒤, 1 = 앞)</param>
        /// <param name="length">나온 길이 (m)</param>
        /// <param name="spread">끝이 바깥으로 벌어진 거리 (m)</param>
        private void AddFray(float y, float z, float x, float radius, float direction, float length, float spread, Vertex3f color)
        {
            const int BLADES = 30;
            Vertex3f center = new Vertex3f(x, y, z);
            for (int i = 0; i < BLADES; i++)
            {
                Vertex3f a = GetRing(i, BLADES), b = GetRing(i + 1, BLADES), middle = (a + b) * 0.5f;
                float reach = length * (1.0f + Next(0.45f));
                Vertex3f tip = center + middle * (radius * (1.0f + Next(0.08f)) + spread) + new Vertex3f(direction * reach, 0.0f, 0.0f);
                Vertex3f normal = middle.Normalized;
                AddTriangle(center + a * radius, center + b * radius, tip, normal, normal, normal, Shade(color, STRAW_GRAIN * 1.4f));
            }
        }

        /// <summary>장작: 일곱 개비를 새끼줄 두 줄로 묶었다</summary>
        private void AddLogs(float y, float z)
        {
            const int SIDES = 6;
            const float SPREAD = 0.125f;        // 가운데 개비에서 둘레 개비까지의 거리 (m)
            for (int i = 0; i < 7; i++)
            {
                double angle = i * Math.PI / 3.0;
                float logY = i == 6 ? y : y + (float)Math.Cos(angle) * SPREAD;
                float logZ = i == 6 ? z : z + (float)Math.Sin(angle) * SPREAD;
                float radius = 0.056f + Next(0.012f), shift = Next(0.05f), half = 0.40f + Next(0.03f);
                Vertex3f bark = Shade(BARK_COLOR, 0.25f), end = Shade(LOG_END_COLOR, 0.2f);
                AddTube(logY, logZ, shift - half, shift + half, radius, radius * 0.92f, SIDES, bark, 0.15f);
                AddCap(logY, logZ, shift - half, radius, SIDES, -1.0f, end);
                AddCap(logY, logZ, shift + half, radius * 0.92f, SIDES, 1.0f, end);
            }
            AddBand(y, z, -0.2f, 0.192f, 10);
            AddBand(y, z, 0.2f, 0.192f, 10);
        }

        private void AddBand(float y, float z, float x, float radius, int sides)
        {
            AddTube(y, z, x - BAND_WIDTH * 0.5f, x + BAND_WIDTH * 0.5f, radius, radius, sides, BAND_COLOR, 0.0f);
        }

        /// <summary>X 축을 따라 놓인 통. 면마다 밝기를 variation 만큼 흩는다.</summary>
        private void AddTube(float y, float z, float x0, float x1, float radius0, float radius1, int sides, Vertex3f color, float variation)
        {
            Vertex3f center = new Vertex3f(0.0f, y, z);
            float tilt = (radius0 - radius1) / (x1 - x0);        // 굵기가 줄어드는 쪽으로 법선이 눕는다
            for (int i = 0; i < sides; i++)
            {
                Vertex3f a = GetRing(i, sides), b = GetRing(i + 1, sides);
                Vertex3f normalA = new Vertex3f(tilt, a.y, a.z).Normalized, normalB = new Vertex3f(tilt, b.y, b.z).Normalized;
                Vertex3f a0 = center + a * radius0 + new Vertex3f(x0, 0.0f, 0.0f), b0 = center + b * radius0 + new Vertex3f(x0, 0.0f, 0.0f);
                Vertex3f a1 = center + a * radius1 + new Vertex3f(x1, 0.0f, 0.0f), b1 = center + b * radius1 + new Vertex3f(x1, 0.0f, 0.0f);
                Vertex3f shade = Shade(color, variation);
                AddTriangle(a0, b0, b1, normalA, normalB, normalB, shade);
                AddTriangle(a0, b1, a1, normalA, normalB, normalA, shade);
            }
        }

        /// <summary>통의 끝을 막는 둥근 면</summary>
        private void AddCap(float y, float z, float x, float radius, int sides, float direction, Vertex3f color)
        {
            Vertex3f center = new Vertex3f(x, y, z), normal = new Vertex3f(direction, 0.0f, 0.0f);
            for (int i = 0; i < sides; i++)
                AddTriangle(center, center + GetRing(i, sides) * radius, center + GetRing(i + 1, sides) * radius, normal, normal, normal, color);
        }

        /// <summary>두 점을 잇는 네모난 막대</summary>
        private void AddBeam(Vertex3f from, Vertex3f to, float half, Vertex3f color)
        {
            Vertex3f axis = (to - from).Normalized;
            Vertex3f side = Math.Abs(axis.x) > 0.9f ? new Vertex3f(0.0f, 1.0f, 0.0f) : new Vertex3f(1.0f, 0.0f, 0.0f);
            Vertex3f up = Cross(axis, side).Normalized;
            side = Cross(up, axis).Normalized;

            Vertex3f[] corners = { side + up, up - side, side * -1.0f - up, side - up };
            for (int i = 0; i < 4; i++)
            {
                Vertex3f a = corners[i] * half, b = corners[(i + 1) % 4] * half;
                Vertex3f normal = (a + b).Normalized, shade = Shade(color, 0.12f);
                AddTriangle(from + a, from + b, to + b, normal, normal, normal, shade);
                AddTriangle(from + a, to + b, to + a, normal, normal, normal, shade);
            }
            AddTriangle(from + corners[0] * half, from + corners[1] * half, from + corners[2] * half, axis * -1.0f, axis * -1.0f, axis * -1.0f, color);
            AddTriangle(from + corners[0] * half, from + corners[2] * half, from + corners[3] * half, axis * -1.0f, axis * -1.0f, axis * -1.0f, color);
            AddTriangle(to + corners[0] * half, to + corners[1] * half, to + corners[2] * half, axis, axis, axis, color);
            AddTriangle(to + corners[0] * half, to + corners[2] * half, to + corners[3] * half, axis, axis, axis, color);
        }

        private void AddTriangle(Vertex3f a, Vertex3f b, Vertex3f c, Vertex3f normalA, Vertex3f normalB, Vertex3f normalC, Vertex3f color)
        {
            _vertices.Add(new TetherVertex { Position = a, Normal = normalA, Color = color });
            _vertices.Add(new TetherVertex { Position = b, Normal = normalB, Color = color });
            _vertices.Add(new TetherVertex { Position = c, Normal = normalC, Color = color });
        }

        /// <summary>밝기를 위아래로 variation 의 절반까지 흩는다.</summary>
        private Vertex3f Shade(Vertex3f color, float variation)
        {
            return variation > 0.0f ? Scale(color, 1.0f + Next(variation * 0.5f)) : color;
        }

        // -range ~ range 의 난수
        private float Next(float range)
        {
            return ((float)_random.NextDouble() * 2.0f - 1.0f) * range;
        }

        private static Vertex3f Scale(Vertex3f color, float scale)
        {
            return color * scale;
        }

        private static Vertex3f GetRing(int index, int sides)
        {
            double angle = index * Math.PI * 2.0 / sides;
            return new Vertex3f(0.0f, (float)Math.Cos(angle), (float)Math.Sin(angle));
        }

        private static Vertex3f Cross(Vertex3f a, Vertex3f b)
        {
            return new Vertex3f(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
        }
    }
}
