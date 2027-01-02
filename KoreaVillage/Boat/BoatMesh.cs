using OpenGL;
using Structures;
using System;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>
    /// # 나룻배의 모양 (BoatMesh)
    /// 바닥이 평평한 강배의 삼각형. 한 번 만들어 GPU 에 올리고 모든 배가 함께 쓴다
    ///
    /// - 원점은 한가운데의 수면, +X 는 이물, +Y 는 왼쪽, +Z 는 위 (m)
    /// - 고물은 좁고 높다. 이물은 넓고 낮아서 강가에서 걸어 오른다
    /// - 바닥판, 뱃전, 멍에, 노, 삿대
    ///
    /// ---
    /// > 나무는 구조물의 재질 그림을 함께 쓴다. 널 하나마다 밝기를 달리해 이음매를 보인다
    /// </summary>
    internal sealed class BoatMesh
    {
        private const float TEXTURE_SIZE = StructureShader.TEXTURE_SIZE;     // 재질 그림 한 변의 실제 길이 (m)
        private const float THICK = 0.08f;              // 뱃전의 두께 (m)
        private const float FLOOR = 0.10f;              // 배 안의 바닥 높이 (m). `BoatKind.FloorHeight` 와 같다
        private const int STRAKES = 3;                  // 뱃전을 이루는 널의 수
        private const int FLOOR_PLANKS = 8;             // 바닥의 널 수

        private static readonly float[] X = { -4.2f, -3.4f, -2.0f, 0.0f, 2.0f, 3.2f, 4.2f };           // 단면의 자리 (고물 -> 이물)
        private static readonly float[] HALF = { 0.72f, 0.92f, 1.07f, 1.10f, 1.08f, 1.02f, 0.90f };    // 뱃전 위의 반너비
        private static readonly float[] LOW = { 0.04f, -0.18f, -0.25f, -0.25f, -0.25f, -0.17f, 0.12f };    // 밑판의 높이
        private static readonly float[] TOP = { 0.74f, 0.64f, 0.60f, 0.58f, 0.58f, 0.50f, 0.36f };     // 뱃전의 높이

        private static readonly Vertex3f HULL_COLOR = new Vertex3f(0.62f, 0.55f, 0.48f);       // 바깥 널 (물에 젖어 어둡다)
        private static readonly Vertex3f INNER_COLOR = new Vertex3f(0.86f, 0.78f, 0.68f);      // 안쪽 널
        private static readonly Vertex3f FLOOR_COLOR = new Vertex3f(0.92f, 0.84f, 0.72f);      // 바닥의 널
        private static readonly Vertex3f CAP_COLOR = new Vertex3f(0.74f, 0.64f, 0.52f);        // 뱃전 윗면
        private static readonly Vertex3f BEAM_COLOR = new Vertex3f(0.66f, 0.57f, 0.47f);       // 멍에, 노, 삿대

        private readonly List<TetherVertex> _vertices = new List<TetherVertex>();       // 삼각형의 꼭짓점
        private readonly Random _random = new Random(7);                                // 널의 밝기를 흩는 난수

        private BoatMesh()
        {
            for (int i = 0; i + 1 < X.Length; i++)
            {
                AddSide(i, 1.0f);
                AddSide(i, -1.0f);
            }
            AddBottom();
            AddFloor();
            AddEnd(0, -1.0f);
            AddEnd(X.Length - 1, 1.0f);
            AddFittings();
        }

        /// <summary>나룻배의 모양을 만든다.</summary>
        /// <returns>삼각형의 꼭짓점 (셋씩)</returns>
        public static List<TetherVertex> Create() => new BoatMesh()._vertices;

        /// <summary>단면 i 와 i + 1 사이의 뱃전 한쪽: 바깥 널, 윗면, 안쪽 널</summary>
        private void AddSide(int i, float side)
        {
            int j = i + 1;
            Vertex3f outward = new Vertex3f(0.0f, side, -0.3f);
            for (int s = 0; s < STRAKES; s++)
            {
                float a = s / (float)STRAKES, b = (s + 1) / (float)STRAKES;
                AddQuad(GetOuter(i, side, a), GetOuter(j, side, a), GetOuter(j, side, b), GetOuter(i, side, b), outward, Shade(HULL_COLOR, 0.16f), s);
            }

            Vertex3f outerI = GetOuter(i, side, 1.0f), outerJ = GetOuter(j, side, 1.0f);
            Vertex3f innerI = GetInner(i, side, TOP[i]), innerJ = GetInner(j, side, TOP[j]);
            AddQuad(outerI, outerJ, innerJ, innerI, Vertex3f.UnitZ, CAP_COLOR, 0);

            float floorI = GetFloorHeight(i), floorJ = GetFloorHeight(j);
            Vertex3f inward = new Vertex3f(0.0f, -side, 0.3f);
            for (int s = 0; s < STRAKES - 1; s++)
            {
                float a = s / (float)(STRAKES - 1), b = (s + 1) / (float)(STRAKES - 1);
                AddQuad(GetInner(i, side, Mix(floorI, TOP[i], a)), GetInner(j, side, Mix(floorJ, TOP[j], a)),
                    GetInner(j, side, Mix(floorJ, TOP[j], b)), GetInner(i, side, Mix(floorI, TOP[i], b)), inward, Shade(INNER_COLOR, 0.14f), s);
            }
        }

        private void AddBottom()
        {
            for (int i = 0; i + 1 < X.Length; i++)
            {
                int j = i + 1;
                AddQuad(GetOuter(i, -1.0f, 0.0f), GetOuter(j, -1.0f, 0.0f), GetOuter(j, 1.0f, 0.0f), GetOuter(i, 1.0f, 0.0f),
                    new Vertex3f(0.0f, 0.0f, -1.0f), HULL_COLOR, 0);
            }
        }

        /// <summary>배 안의 바닥. 길이 방향의 널을 나란히 깐다</summary>
        private void AddFloor()
        {
            for (int p = 0; p < FLOOR_PLANKS; p++)
            {
                float a = p / (float)FLOOR_PLANKS * 2.0f - 1.0f, b = (p + 1) / (float)FLOOR_PLANKS * 2.0f - 1.0f;
                Vertex3f color = Shade(FLOOR_COLOR, 0.18f);
                for (int i = 0; i + 1 < X.Length; i++)
                {
                    int j = i + 1;
                    float zi = GetFloorHeight(i), zj = GetFloorHeight(j);
                    float wi = GetInnerHalf(i, zi), wj = GetInnerHalf(j, zj);
                    AddQuad(new Vertex3f(X[i], wi * a, zi), new Vertex3f(X[j], wj * a, zj), new Vertex3f(X[j], wj * b, zj), new Vertex3f(X[i], wi * b, zi),
                        Vertex3f.UnitZ, color, p);
                }
            }
        }

        /// <summary>고물과 이물을 막는 널: 바깥면, 윗면, 안쪽 면</summary>
        /// <param name="station">끝 단면</param>
        /// <param name="direction">바깥쪽 (-1 = 고물, 1 = 이물)</param>
        private void AddEnd(int station, float direction)
        {
            Vertex3f outward = new Vertex3f(direction, 0.0f, 0.0f);
            AddQuad(GetOuter(station, -1.0f, 0.0f), GetOuter(station, 1.0f, 0.0f), GetOuter(station, 1.0f, 1.0f), GetOuter(station, -1.0f, 1.0f),
                outward, Shade(HULL_COLOR, 0.10f), 1);

            float x = X[station], back = x - direction * THICK, top = TOP[station], floor = GetFloorHeight(station);
            float half = HALF[station];
            AddQuad(new Vertex3f(x, -half, top), new Vertex3f(x, half, top), new Vertex3f(back, half, top), new Vertex3f(back, -half, top), Vertex3f.UnitZ, CAP_COLOR, 2);

            float low = GetInnerHalf(station, floor), high = GetInnerHalf(station, top);
            AddQuad(new Vertex3f(back, -low, floor), new Vertex3f(back, low, floor), new Vertex3f(back, high, top), new Vertex3f(back, -high, top),
                outward * -1.0f, Shade(INNER_COLOR, 0.10f), 3);
        }

        /// <summary>멍에, 고물의 노, 바닥의 삿대</summary>
        private void AddFittings()
        {
            // 고물의 멍에. 양옆으로 조금 나온다
            AddBeam(new Vertex3f(-3.9f, -1.02f, 0.66f), new Vertex3f(-3.9f, 1.02f, 0.66f), 0.06f, BEAM_COLOR);

            // 노: 고물의 멍에에 걸치고 날은 뒤의 물에 잠긴다
            Vertex3f pivot = new Vertex3f(-3.9f, 0.16f, 0.76f);
            Vertex3f grip = new Vertex3f(-2.55f, 0.0f, 1.02f);
            Vertex3f neck = new Vertex3f(-5.5f, 0.36f, 0.14f);
            Vertex3f tip = new Vertex3f(-6.5f, 0.48f, -0.30f);
            AddBeam(grip, pivot, 0.035f, BEAM_COLOR);
            AddBeam(pivot, neck, 0.045f, BEAM_COLOR);
            AddBlade(neck, tip, 0.13f, 0.025f);

            // 삿대: 오른쪽 뱃전 안에 뉘어 둔다
            AddBeam(new Vertex3f(-2.2f, -0.78f, FLOOR + 0.04f), new Vertex3f(2.9f, -0.74f, FLOOR + 0.04f), 0.032f, BEAM_COLOR);
        }

        /// <summary>네모난 막대</summary>
        /// <param name="half">굵기의 절반 (m)</param>
        private void AddBeam(Vertex3f from, Vertex3f to, float half, Vertex3f color)
        {
            GetAxes(to - from, out Vertex3f side, out Vertex3f up);
            AddBox(from, to, side * half, up * half, color);
        }

        /// <summary>노의 날. 납작하고 넓다</summary>
        private void AddBlade(Vertex3f from, Vertex3f to, float halfWidth, float halfThick)
        {
            GetAxes(to - from, out Vertex3f side, out Vertex3f up);
            AddBox(from, to, side * halfWidth, up * halfThick, BEAM_COLOR);
        }

        private void AddBox(Vertex3f from, Vertex3f to, Vertex3f side, Vertex3f up, Vertex3f color)
        {
            Vertex3f a = from - side - up, b = from + side - up, c = from + side + up, d = from - side + up;
            Vertex3f e = to - side - up, f = to + side - up, g = to + side + up, h = to - side + up;
            AddQuad(a, e, f, b, up * -1.0f, color, 0);
            AddQuad(b, f, g, c, side, color, 1);
            AddQuad(c, g, h, d, up, color, 2);
            AddQuad(d, h, e, a, side * -1.0f, color, 3);
            AddQuad(a, b, c, d, from - to, color, 0);
            AddQuad(e, f, g, h, to - from, color, 0);
        }

        /// <summary>네 꼭짓점의 면. 법선은 outward 쪽을 향하게 잡는다</summary>
        /// <param name="plank">널의 번호. 그림을 읽는 자리를 널마다 옮긴다</param>
        private void AddQuad(Vertex3f a, Vertex3f b, Vertex3f c, Vertex3f d, Vertex3f outward, Vertex3f color, int plank)
        {
            Vertex3f normal = Cross(c - a, d - b);
            float length = (float)Math.Sqrt(Dot(normal, normal));
            normal = length > 1.0e-6f ? normal * (1.0f / length) : outward.Normalized;
            if (Dot(normal, outward) < 0.0f) normal = normal * -1.0f;

            Add(a, normal, color, plank);
            Add(b, normal, color, plank);
            Add(c, normal, color, plank);
            Add(a, normal, color, plank);
            Add(c, normal, color, plank);
            Add(d, normal, color, plank);
        }

        private void Add(Vertex3f position, Vertex3f normal, Vertex3f color, int plank)
        {
            // 결은 배의 길이 방향이다. 눕거나 선 면 모두 가로지르는 값은 Y 와 Z 를 합쳐 쓴다
            float u = (position.y + position.z + plank * 0.37f) / TEXTURE_SIZE;
            float v = position.x / TEXTURE_SIZE;
            _vertices.Add(new TetherVertex { Position = position, Normal = normal, Color = color, Texture = new Vertex3f(u, v, PieceMesher.LAYER_WOOD) });
        }

        private Vertex3f Shade(Vertex3f color, float variation) => color * (1.0f + ((float)_random.NextDouble() - 0.5f) * variation);

        /// <summary>바깥 널의 한 점. t 는 밑판(0)에서 뱃전(1)까지이다</summary>
        private static Vertex3f GetOuter(int i, float side, float t)
        {
            float half = Mix(HALF[i] - 0.18f, HALF[i], t);
            return new Vertex3f(X[i], side * half, Mix(LOW[i], TOP[i], t));
        }

        private static Vertex3f GetInner(int i, float side, float z) => new Vertex3f(X[i], side * GetInnerHalf(i, z), z);

        /// <summary>그 높이에서 배 안의 반너비</summary>
        private static float GetInnerHalf(int i, float z)
        {
            float t = (z - LOW[i]) / (TOP[i] - LOW[i]);
            return Mix(HALF[i] - 0.18f, HALF[i], t) - THICK;
        }

        /// <summary>배 안의 바닥 높이. 밑판이 들린 이물과 고물은 조금 높다</summary>
        private static float GetFloorHeight(int i) => Math.Max(FLOOR, LOW[i] + 0.08f);

        private static void GetAxes(Vertex3f along, out Vertex3f side, out Vertex3f up)
        {
            Vertex3f forward = along.Normalized;
            side = Cross(Vertex3f.UnitZ, forward);
            side = Dot(side, side) < 1.0e-6f ? Vertex3f.UnitY : side.Normalized;
            up = Cross(forward, side).Normalized;
        }

        private static float Mix(float a, float b, float t) => a + (b - a) * t;

        private static float Dot(Vertex3f a, Vertex3f b) => a.x * b.x + a.y * b.y + a.z * b.z;

        private static Vertex3f Cross(Vertex3f a, Vertex3f b) => new Vertex3f(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
    }
}
