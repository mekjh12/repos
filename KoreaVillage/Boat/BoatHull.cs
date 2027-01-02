using System;

namespace KoreaVillage
{
    /// <summary>
    /// # 나룻배의 몸통 치수 (BoatHull)
    /// 길이 방향의 단면 일곱 개. 모양(`BoatMesh`)과 충돌(`BoatField`)이 같은 표를 본다. 그래서 보이는 것과 막히는 것이 어긋나지 않는다
    ///
    /// - 배의 좌표: 원점은 한가운데의 수면, +X 는 이물, +Y 는 왼쪽, +Z 는 위 (m)
    /// - 이물은 뱃전이 낮아서 강가에서 걸어 오른다. 나머지 뱃전은 한 걸음(0.4 m)보다 높다
    /// </summary>
    internal static class BoatHull
    {
        /// <summary>단면의 수</summary>
        public const int COUNT = 7;

        /// <summary>뱃전의 두께 (m)</summary>
        public const float THICK = 0.08f;

        /// <summary>이물 끝의 X (m). 고물은 음수이다</summary>
        public const float END = 4.2f;

        /// <summary>배 안의 바닥 높이 (m). `BoatKind.FloorHeight` 와 같다</summary>
        public const float FLOOR = 0.10f;

        private const float FLARE = 0.18f;      // 밑판이 뱃전보다 좁은 정도 (한쪽, m)
        private const float PLANK = 0.08f;      // 밑판과 바닥 사이 (m)

        private static readonly float[] X = { -END, -3.4f, -2.0f, 0.0f, 2.0f, 3.2f, END };             // 단면의 자리 (고물 -> 이물)
        private static readonly float[] HALF = { 0.72f, 0.92f, 1.07f, 1.10f, 1.08f, 1.02f, 0.90f };    // 뱃전 위의 반너비
        private static readonly float[] LOW = { 0.04f, -0.18f, -0.25f, -0.25f, -0.25f, -0.17f, 0.12f };    // 밑판의 높이
        private static readonly float[] TOP = { 0.74f, 0.66f, 0.62f, 0.60f, 0.60f, 0.56f, 0.30f };     // 뱃전의 높이

        /// <summary>단면 i 의 자리</summary>
        public static float GetX(int i) => X[i];

        /// <summary>밑판의 높이</summary>
        public static float GetLow(float x) => Read(LOW, x);

        /// <summary>뱃전의 높이</summary>
        public static float GetTop(float x) => Read(TOP, x);

        /// <summary>배 안의 바닥 높이. 밑판이 들린 이물과 고물은 조금 높다</summary>
        public static float GetFloor(float x) => Math.Max(FLOOR, Read(LOW, x) + PLANK);

        /// <summary>바깥의 반너비</summary>
        /// <param name="t">밑판(0)에서 뱃전(1)까지</param>
        public static float GetOuterHalf(float x, float t) => Read(HALF, x) - FLARE * (1.0f - t);

        /// <summary>그 높이에서 배 안의 반너비</summary>
        public static float GetInnerHalf(float x, float z)
        {
            float low = Read(LOW, x);
            return GetOuterHalf(x, (z - low) / (Read(TOP, x) - low)) - THICK;
        }

        private static float Read(float[] values, float x)
        {
            if (x <= X[0]) return values[0];
            for (int i = 1; i < COUNT; i++)
            {
                if (x > X[i]) continue;
                float t = (x - X[i - 1]) / (X[i] - X[i - 1]);
                return values[i - 1] + (values[i] - values[i - 1]) * t;
            }
            return values[COUNT - 1];
        }
    }
}
