using OpenGL;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Structures;

namespace KoreaVillage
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
        public Vertex3f Color;          // 색. 재질이 있으면 그림의 색에 곱한다
        public Vertex3f Texture;        // 텍스처 좌표 (x, y) 와 재질 번호 (z). 번호가 음수이면 그림이 없다
    }

    /// <summary>
    /// # 말 등의 짐 모양 (PackLoadMesh)
    /// 길마(짐을 얹는 나무 안장)와 그 위에 실은 짐의 삼각형. 종류마다 한 번 만들어 GPU 에 올리고 모든 말이 함께 쓴다
    ///
    /// - 원점은 등의 윗면 한가운데, +X 는 앞, +Y 는 왼쪽, +Z 는 위 (m)
    /// - 짐은 양쪽에 하나씩 걸고 위에 하나를 얹는다. 너비는 1.36 m 로 대문(1.6 m)을 지나간다
    ///
    /// ---
    /// > 짚과 나무는 구조물의 재질 그림을 함께 쓴다. 그래서 짚가리나 초가지붕과 같은 빛깔이 된다
    /// > 볏짚 그림에는 0.4 m 마다 이엉의 켜가 있다. 볏단과 볏섬은 한 켜 안에서만 읽어 켜의 끝이 보이지 않게 한다
    /// </summary>
    internal sealed class PackLoadMesh
    {
        private const float SIDE_Y = 0.47f;                 // 옆에 건 짐의 가운데 (m)
        private const float SIDE_Z = -0.24f;                // 옆에 건 짐의 높이 (m)
        private const float TOP_Z = 0.30f;                  // 위에 얹은 짐의 높이 (m)
        private const float TWO_PI = (float)(Math.PI * 2.0);
        private const float TEXTURE_SIZE = StructureShader.TEXTURE_SIZE;     // 재질 그림 한 변의 실제 길이 (m)
        private const float BAND_WIDTH = 0.026f;            // 묶은 새끼줄의 폭 (m)
        private const float STRAW_GRAIN = 0.16f;            // 짚의 면마다 밝기를 흩는 정도. 줄기의 결은 그림에 있다
        private const float COURSE = 1.0f / 6.0f;           // 볏짚 그림에서 이엉 한 켜의 높이 (그림 한 변에 대한 비율)
        private const float COURSE_BEGIN = 0.030f;          // 켜의 위에서 이만큼 아래부터 읽는다. 윗켜의 끝이 걸치지 않는다
        private const float COURSE_LENGTH = 0.115f;         // 한 켜에서 읽는 길이

        private static readonly Vertex3f SADDLE_COLOR = new Vertex3f(0.85f, 0.80f, 0.76f);      // 길마의 나무 (그림에 곱하는 색)
        private static readonly Vertex3f PAD_COLOR = new Vertex3f(0.78f, 0.75f, 0.70f);         // 등에 댄 짚 언치 (곱하는 색)
        private static readonly Vertex3f BAND_COLOR = new Vertex3f(0.33f, 0.25f, 0.15f);        // 묶은 새끼줄
        private static readonly Vertex3f SACK_COLOR = new Vertex3f(0.92f, 0.90f, 0.84f);        // 볏섬의 짚 (곱하는 색)
        private static readonly Vertex3f STRAW_COLOR = new Vertex3f(1.05f, 1.02f, 0.92f);       // 볏단 (곱하는 색)
        private static readonly Vertex3f BARK_COLOR = new Vertex3f(0.66f, 0.66f, 0.68f);        // 장작의 껍질 (곱하는 색)
        private static readonly Vertex3f LOG_END_COLOR = new Vertex3f(0.50f, 0.38f, 0.24f);     // 장작의 마구리

        private readonly List<TetherVertex> _vertices = new List<TetherVertex>();       // 삼각형의 꼭짓점
        private readonly Random _random;                                                // 밝기와 자리를 흩는 난수
        private float _layer = PieceMeshBuilder.NO_LAYER;       // 다음 면의 재질 번호
        private float _sizeU;                                   // 다음 면의 그림의 가로 길이
        private float _shiftU;                                  // 다음 면의 그림의 가로 시작
        private float _v0;                                      // 다음 면의 결의 시작
        private float _v1;                                      // 다음 면의 결의 끝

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
            float[] v = { 0.29f, 0.22f, 0.145f, 0.08f, 0.02f, 0.08f, 0.145f, 0.22f, 0.29f };      // 등마루에서 양쪽으로 내려오는 짚
            for (int i = 0; i + 1 < y.Length; i++)
            {
                SetTexture(PieceMeshBuilder.LAYER_THATCH, HALF_LENGTH * 2.0f / TEXTURE_SIZE, v[i], v[i + 1]);
                Vertex3f a = new Vertex3f(HALF_LENGTH, y[i], z[i]), b = new Vertex3f(HALF_LENGTH, y[i + 1], z[i + 1]);
                Vertex3f c = new Vertex3f(-HALF_LENGTH, y[i + 1], z[i + 1]), d = new Vertex3f(-HALF_LENGTH, y[i], z[i]);
                Vertex3f normal = new Vertex3f(0.0f, z[i + 1] - z[i], y[i] - y[i + 1]).Normalized;
                Vertex3f color = Shade(PAD_COLOR, 0.12f);
                AddQuad(a, d, c, b, normal, normal, normal, normal, color);
            }

            SetTexture(PieceMeshBuilder.LAYER_WOOD, BEAM * 2.0f / TEXTURE_SIZE, 0.1f, 0.3f);
            for (int end = -1; end <= 1; end += 2)
                for (int side = -1; side <= 1; side += 2)
                    AddBeam(new Vertex3f(end * ARCH_X, -side * 0.05f, 0.17f), new Vertex3f(end * ARCH_X, side * 0.33f, -0.22f), BEAM, SADDLE_COLOR);
            for (int side = -1; side <= 1; side += 2)
            {
                AddBeam(new Vertex3f(-ARCH_X - 0.06f, side * 0.13f, 0.03f), new Vertex3f(ARCH_X + 0.06f, side * 0.13f, 0.03f), BEAM * 0.8f, SADDLE_COLOR);
                AddBeam(new Vertex3f(-ARCH_X - 0.06f, side * 0.30f, -0.17f), new Vertex3f(ARCH_X + 0.06f, side * 0.30f, -0.17f), BEAM * 0.8f, SADDLE_COLOR);
            }

            ClearTexture();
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

        /// <summary>볏섬: 짚으로 엮은 섬을 새끼줄로 묶었다. 줄 사이는 볼록하고 양 끝에 짚이 비어져 나온다</summary>
        private void AddSack(float y, float z)
        {
            const int SIDES = 16;
            const int BANDS = 5;                // 묶은 줄 사이의 수
            const float HALF = 0.37f;           // 길이의 절반 (m)
            const float WAIST = 0.185f;         // 묶인 곳의 반지름 (m)
            const float BULGE = 0.205f;         // 볼록한 곳의 반지름 (m)
            float step = HALF * 2.0f / BANDS;
            for (int i = 0; i < BANDS; i++)
            {
                float x0 = -HALF + i * step, x1 = x0 + step * 0.5f, x2 = x0 + step;
                float start = i == 0 ? WAIST * 0.72f : WAIST, stop = i == BANDS - 1 ? WAIST * 0.72f : WAIST;
                float v = GetCourse() + COURSE_LENGTH * 0.2f, half = COURSE_LENGTH * 0.3f;
                SetTexture(PieceMeshBuilder.LAYER_THATCH, BULGE * TWO_PI / TEXTURE_SIZE, v, v + half);
                AddTube(y, z, x0, x1, start, BULGE, SIDES, SACK_COLOR, STRAW_GRAIN);
                SetTexture(PieceMeshBuilder.LAYER_THATCH, BULGE * TWO_PI / TEXTURE_SIZE, v + half, v + half * 2.0f, _shiftU);
                AddTube(y, z, x1, x2, BULGE, stop, SIDES, SACK_COLOR, STRAW_GRAIN);
                if (i > 0) AddBand(y, z, x0, WAIST + 0.008f, 12);
            }
            for (int end = -1; end <= 1; end += 2)
            {
                AddStrawCap(y, z, end * HALF, WAIST * 0.72f, SIDES, end, SACK_COLOR * 0.62f);
                AddFray(y, z, end * (HALF - 0.01f), WAIST * 0.72f, end, 0.045f, 0.0f, SACK_COLOR);
            }
        }

        /// <summary>볏단: 가운데를 묶어 양 끝이 벌어진 짚. 뿌리 쪽은 가지런하고 이삭 쪽은 길게 풀렸다</summary>
        private void AddSheaf(float y, float z)
        {
            const int SIDES = 18;
            float[] x = { -0.44f, -0.28f, 0.0f, 0.20f, 0.36f };
            float[] radius = { 0.195f, 0.175f, 0.135f, 0.17f, 0.18f };
            float v = GetCourse(), length = x[x.Length - 1] - x[0];
            SetTexture(PieceMeshBuilder.LAYER_THATCH, 0.0f, 0.0f, 0.0f);
            for (int i = 0; i + 1 < x.Length; i++)
            {
                SetTexture(PieceMeshBuilder.LAYER_THATCH, 0.17f * TWO_PI / TEXTURE_SIZE,
                    v + COURSE_LENGTH * (x[i] - x[0]) / length, v + COURSE_LENGTH * (x[i + 1] - x[0]) / length, _shiftU);
                AddTube(y, z, x[i], x[i + 1], radius[i], radius[i + 1], SIDES, STRAW_COLOR, 0.0f);      // 이어진 줄기라서 조각마다 밝기를 달리하지 않는다
            }
            AddStrawCap(y, z, x[0], radius[0], SIDES, -1.0f, STRAW_COLOR * 0.55f);
            AddStrawCap(y, z, x[x.Length - 1], radius[radius.Length - 1], SIDES, 1.0f, STRAW_COLOR * 0.5f);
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
            const int BLADES = 36;
            float v = GetCourse(), step = radius * TWO_PI / TEXTURE_SIZE / BLADES;
            SetTexture(PieceMeshBuilder.LAYER_THATCH, 0.0f, 0.0f, 0.0f);
            Vertex3f center = new Vertex3f(x, y, z);
            for (int i = 0; i < BLADES; i++)
            {
                Vertex3f a = GetRing(i, BLADES), b = GetRing(i + 1, BLADES), middle = (a + b) * 0.5f;
                float reach = length * (1.0f + Next(0.45f));
                Vertex3f tip = center + middle * (radius * (1.0f + Next(0.08f)) + spread) + new Vertex3f(direction * reach, 0.0f, 0.0f);
                Vertex3f normal = middle.Normalized, shade = Shade(color, STRAW_GRAIN * 2.5f);
                Add(center + a * radius, normal, shade, i * step, v);
                Add(center + b * radius, normal, shade, (i + 1) * step, v);
                Add(tip, normal, shade, (i + 0.5f) * step, v + COURSE_LENGTH * Math.Min(1.0f, reach / 0.25f));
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
                Vertex3f bark = Shade(BARK_COLOR, 0.35f), end = Shade(LOG_END_COLOR, 0.25f);
                SetTexture(PieceMeshBuilder.LAYER_WOOD, radius * TWO_PI / TEXTURE_SIZE, 0.0f, half * 2.0f / TEXTURE_SIZE);
                AddTube(logY, logZ, shift - half, shift + half, radius, radius * 0.92f, SIDES, bark, 0.15f);
                ClearTexture();
                AddCap(logY, logZ, shift - half, radius, SIDES, -1.0f, end);
                AddCap(logY, logZ, shift + half, radius * 0.92f, SIDES, 1.0f, end);
            }
            AddBand(y, z, -0.2f, 0.192f, 10);
            AddBand(y, z, 0.2f, 0.192f, 10);
        }

        private void AddBand(float y, float z, float x, float radius, int sides)
        {
            ClearTexture();
            AddTube(y, z, x - BAND_WIDTH * 0.5f, x + BAND_WIDTH * 0.5f, radius, radius, sides, BAND_COLOR, 0.0f);
        }

        /// <summary>짚의 잘린 면. 볏짚 그림을 작게 읽어 촘촘해 보이게 한다</summary>
        private void AddStrawCap(float y, float z, float x, float radius, int sides, float direction, Vertex3f color)
        {
            SetTexture(PieceMeshBuilder.LAYER_THATCH, 0.0f, GetCourse() + COURSE_LENGTH * 0.5f, 0.0f);
            AddCap(y, z, x, radius, sides, direction, color);
        }

        /// <summary>X 축을 따라 놓인 통. 그림의 결은 X 축을 따라간다. 면마다 밝기를 variation 만큼 흩는다.</summary>
        private void AddTube(float y, float z, float x0, float x1, float radius0, float radius1, int sides, Vertex3f color, float variation)
        {
            Vertex3f center = new Vertex3f(0.0f, y, z);
            float tilt = (radius0 - radius1) / (x1 - x0);        // 굵기가 줄어드는 쪽으로 법선이 눕는다
            float sizeU = _sizeU, shiftU = _shiftU;
            _sizeU = sizeU / sides;
            for (int i = 0; i < sides; i++)
            {
                Vertex3f a = GetRing(i, sides), b = GetRing(i + 1, sides);
                Vertex3f normalA = new Vertex3f(tilt, a.y, a.z).Normalized, normalB = new Vertex3f(tilt, b.y, b.z).Normalized;
                Vertex3f start = center + new Vertex3f(x0, 0.0f, 0.0f), end = center + new Vertex3f(x1, 0.0f, 0.0f);
                _shiftU = shiftU + i * _sizeU;
                AddQuad(start + a * radius0, start + b * radius0, end + b * radius1, end + a * radius1, normalA, normalB, normalB, normalA, Shade(color, variation));
            }
            _sizeU = sizeU;
            _shiftU = shiftU;
        }

        /// <summary>통의 끝을 막는 둥근 면</summary>
        private void AddCap(float y, float z, float x, float radius, int sides, float direction, Vertex3f color)
        {
            Vertex3f center = new Vertex3f(x, y, z), normal = new Vertex3f(direction, 0.0f, 0.0f);
            float scale = Math.Min(COURSE_LENGTH * 0.5f, radius / TEXTURE_SIZE);
            for (int i = 0; i < sides; i++)
            {
                Vertex3f a = GetRing(i, sides), b = GetRing(i + 1, sides);
                Add(center, normal, color, _shiftU, _v0);
                Add(center + a * radius, normal, color, _shiftU + a.y * scale, _v0 + a.z * scale);
                Add(center + b * radius, normal, color, _shiftU + b.y * scale, _v0 + b.z * scale);
            }
        }

        /// <summary>두 점을 잇는 네모난 막대. 그림의 결은 막대를 따라간다.</summary>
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
                Vertex3f normal = (a + b).Normalized;
                AddQuad(from + a, from + b, to + b, to + a, normal, normal, normal, normal, Shade(color, 0.12f));
            }

            float v0 = _v0, v1 = _v1;
            _v1 = _v0 + _sizeU;
            Vertex3f back = axis * -1.0f;
            AddQuad(from + corners[0] * half, from + corners[1] * half, from + corners[2] * half, from + corners[3] * half, back, back, back, back, color);
            AddQuad(to + corners[0] * half, to + corners[1] * half, to + corners[2] * half, to + corners[3] * half, axis, axis, axis, axis, color);
            _v0 = v0;
            _v1 = v1;
        }

        /// <summary>네모. 그림의 가로는 a 에서 b 로, 세로(결)는 a 에서 d 로 간다.</summary>
        private void AddQuad(Vertex3f a, Vertex3f b, Vertex3f c, Vertex3f d, Vertex3f normalA, Vertex3f normalB, Vertex3f normalC, Vertex3f normalD, Vertex3f color)
        {
            Add(a, normalA, color, _shiftU, _v0);
            Add(b, normalB, color, _shiftU + _sizeU, _v0);
            Add(c, normalC, color, _shiftU + _sizeU, _v1);
            Add(a, normalA, color, _shiftU, _v0);
            Add(c, normalC, color, _shiftU + _sizeU, _v1);
            Add(d, normalD, color, _shiftU, _v1);
        }

        private void Add(Vertex3f position, Vertex3f normal, Vertex3f color, float u, float v)
        {
            _vertices.Add(new TetherVertex { Position = position, Normal = normal, Color = color, Texture = new Vertex3f(u, v, _layer) });
        }

        /// <summary>다음 면에 입힐 그림을 정한다. 가로로는 아무 데서나 시작한다.</summary>
        /// <param name="layer">재질 번호</param>
        /// <param name="sizeU">가로 길이 (그림 한 변에 대한 비율)</param>
        /// <param name="v0">결의 시작</param>
        /// <param name="v1">결의 끝</param>
        private void SetTexture(float layer, float sizeU, float v0, float v1)
        {
            SetTexture(layer, sizeU, v0, v1, (float)_random.NextDouble());
        }

        private void SetTexture(float layer, float sizeU, float v0, float v1, float shiftU)
        {
            _layer = layer;
            _sizeU = sizeU;
            _v0 = v0;
            _v1 = v1;
            _shiftU = shiftU;
        }

        private void ClearTexture()
        {
            SetTexture(PieceMeshBuilder.NO_LAYER, 0.0f, 0.0f, 0.0f, 0.0f);
        }

        /// <summary>볏짚 그림에서 아무 켜나 골라, 읽기 시작할 세로 자리를 돌려준다.</summary>
        private float GetCourse()
        {
            return _random.Next(6) * COURSE + COURSE_BEGIN;
        }

        /// <summary>밝기를 위아래로 variation 의 절반까지 흩는다.</summary>
        private Vertex3f Shade(Vertex3f color, float variation)
        {
            return variation > 0.0f ? color * (1.0f + Next(variation * 0.5f)) : color;
        }

        // -range ~ range 의 난수
        private float Next(float range)
        {
            return ((float)_random.NextDouble() * 2.0f - 1.0f) * range;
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
