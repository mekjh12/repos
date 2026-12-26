using System;

namespace Terrain.Edit
{
    /// <summary>터를 어떻게 바꾸는가.</summary>
    public enum PadMode
    {
        Level = 0,      // 한 높이로 고르기
        Restore = 1,    // 원래 땅으로 되돌리기
    }

    /// <summary>
    /// # 터 (TerrainPad)
    /// 땅을 고를 네모난 자리와, 그 둘레를 원래 땅에 잇는 비탈의 모양
    ///
    /// | 자리 | 높이 |
    /// |---|---|
    /// | 네모 안 | 모두 `Height` |
    /// | 네모 밖, 땅이 더 높은 쪽 | 깎은 비탈. 1 m 나갈 때마다 `CUT_SLOPE` 만큼 높아지다가 원래 땅을 만나면 끝난다 |
    /// | 네모 밖, 땅이 더 낮은 쪽 | 돋운 비탈. 1 m 나갈 때마다 `FILL_SLOPE` 만큼 낮아지다가 원래 땅을 만나면 끝난다 |
    /// | `SLOPE_REACH` 밖 | 바꾸지 않는다 |
    ///
    /// - 비탈이 길어지면 서서히 원래 땅으로 돌아간다. 가파른 산에서도 `SLOPE_REACH` 에서 반드시 끝난다
    ///
    /// > 같은 높이의 터를 이어서 닦으면 이음새 없이 이어진다
    /// </summary>
    public readonly struct TerrainPad
    {
        // ── 상수 ─────────────────────────────────────────────────────
        public const float SLOPE_REACH = 12f;       // 네모 밖으로 비탈이 나가는 최대 거리 (m)
        private const float CUT_SLOPE = 0.9f;       // 깎은 비탈의 기울기 (약 42도). 캐릭터가 구르기 시작하는 45도보다 완만하다
        private const float FILL_SLOPE = 0.6f;      // 돋운 비탈의 기울기 (약 31도)
        private const float FADE_START = 0.35f;     // 원래 땅으로 돌아가기 시작하는 곳 (SLOPE_REACH 에 대한 비율). 1 에 가까우면 가파른 산에서 끝에 벼랑이 생긴다
        private const float RESTORE_FADE = 2f;      // 되돌릴 때 네모 밖에서 섞는 폭 (m)

        // ── 멤버변수 ─────────────────────────────────────────────────
        private readonly float _cos;                // cos(방향)
        private readonly float _sin;                // sin(방향)

        // ── 속성 ─────────────────────────────────────────────────────
        /// <summary>고르기 / 되돌리기</summary>
        public PadMode Mode { get; }

        /// <summary>중심 X (월드, m)</summary>
        public float X { get; }

        /// <summary>중심 Y (월드, m)</summary>
        public float Y { get; }

        /// <summary>회전 전 가로 절반 (m)</summary>
        public float HalfX { get; }

        /// <summary>회전 전 세로 절반 (m)</summary>
        public float HalfY { get; }

        /// <summary>고를 높이 (월드, m). 되돌릴 때는 쓰지 않는다</summary>
        public float Height { get; }

        /// <summary>네모 밖으로 땅이 바뀌는 거리 (m)</summary>
        public float Reach => Mode == PadMode.Level ? SLOPE_REACH : RESTORE_FADE;

        /// <summary>중심에서 땅이 바뀌는 가장 먼 곳까지 (m)</summary>
        public float Radius => (float)Math.Sqrt(HalfX * HalfX + HalfY * HalfY) + Reach;

        // ── 생성자 ───────────────────────────────────────────────────
        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="mode">고르기 / 되돌리기</param>
        /// <param name="x">중심 X (월드)</param>
        /// <param name="y">중심 Y (월드)</param>
        /// <param name="yaw">방향 (라디안, 위에서 볼 때 반시계)</param>
        /// <param name="halfX">회전 전 가로 절반 (m)</param>
        /// <param name="halfY">회전 전 세로 절반 (m)</param>
        /// <param name="height">고를 높이 (월드, m)</param>
        public TerrainPad(PadMode mode, float x, float y, float yaw, float halfX, float halfY, float height)
        {
            Mode = mode;
            X = x;
            Y = y;
            HalfX = Math.Max(halfX, 0f);
            HalfY = Math.Max(halfY, 0f);
            Height = height;
            _cos = (float)Math.Cos(yaw);
            _sin = (float)Math.Sin(yaw);
        }

        // ── 공개함수 ─────────────────────────────────────────────────
        /// <summary>높이만 다른 같은 터.</summary>
        public TerrainPad WithHeight(float height)
        {
            return new TerrainPad(Mode, X, Y, (float)Math.Atan2(_sin, _cos), HalfX, HalfY, height);
        }

        /// <summary>네모에서 떨어진 거리 (m). 안이면 0.</summary>
        public float GetDistance(float worldX, float worldY)
        {
            float dx = worldX - X, dy = worldY - Y;
            float outX = Math.Max(Math.Abs(dx * _cos + dy * _sin) - HalfX, 0f);
            float outY = Math.Max(Math.Abs(-dx * _sin + dy * _cos) - HalfY, 0f);
            return (float)Math.Sqrt(outX * outX + outY * outY);
        }

        /// <summary>네모의 자리 (-1 ~ 1, -1 ~ 1) 를 월드 자리로 바꾼다.</summary>
        public void ToWorld(float u, float v, out float worldX, out float worldY)
        {
            float x = u * HalfX, y = v * HalfY;
            worldX = X + x * _cos - y * _sin;
            worldY = Y + x * _sin + y * _cos;
        }

        /// <summary>터를 닦은 뒤의 높이.</summary>
        /// <param name="distance">네모에서 떨어진 거리 (`GetDistance`)</param>
        /// <param name="current">지금 높이</param>
        /// <param name="original">한 번도 고치지 않은 높이</param>
        public float GetHeight(float distance, float current, float original)
        {
            if (distance >= Reach) return current;
            if (Mode == PadMode.Restore) return current + (original - current) * (1f - Smooth(distance / RESTORE_FADE));
            if (distance <= 0f) return Height;

            float slope = Math.Min(Math.Max(current, Height - distance * FILL_SLOPE), Height + distance * CUT_SLOPE);
            float fade = Math.Max(0f, (distance / SLOPE_REACH - FADE_START) / (1f - FADE_START));
            return current + (slope - current) * (1f - Smooth(fade));
        }

        // ── 정적함수 ─────────────────────────────────────────────────
        private static float Smooth(float t)
        {
            t = Math.Min(Math.Max(t, 0f), 1f);
            return t * t * (3f - 2f * t);
        }
    }
}