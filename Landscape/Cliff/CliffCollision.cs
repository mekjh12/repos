using System;
using Structures;

namespace Landscape
{
    /// <summary>
    /// # 절벽 충돌 (CliffCollision)
    /// 캐릭터가 튀어나온 바위에 막히고, 턱을 딛고 서게 한다. 메시가 아니라 메시를 만든 식(`CliffShape`)에 바로 묻는다
    ///
    /// | 이름 | 답 |
    /// |---|---|
    /// | `GetSupportHeight` | 이 자리에서 디딜 수 있는 가장 높은 윗면 |
    /// | `PushOut` | 바위에 파묻힌 만큼 밀려난 자리 |
    ///
    /// > 메시는 0.64 m 칸으로 나눈 것이라 식의 겉면과 조금(대개 0.2 m 안) 다르다
    /// ! 메인 스레드 전용이다
    /// </summary>
    internal static class CliffCollision
    {
        private const float STEP = 0.2f;            // 윗면을 찾을 때 내려가는 간격 (m)
        private const float GRADIENT = 0.25f;       // 밀어낼 방향을 구할 때 살피는 거리 (m)
        private const float MAX_PUSH = 0.6f;        // 한 번에 밀어내는 가장 먼 거리 (m)

        /// <summary>maxTopZ 이하에서 디딜 수 있는 가장 높은 윗면. 땅보다 높은 것이 없으면 null.</summary>
        public static float? GetSupportHeight(CliffShape shape, float worldX, float worldY, float maxTopZ)
        {
            CliffShape.Column column = shape.FindColumn(worldX, worldY);
            if (!shape.TryGetRange(ref column, out float bottom, out float top)) return null;

            float last = Math.Min(maxTopZ, top);
            if (shape.GetDepth(ref column, last) > 0.0f) return null;      // 바위 속이다. 디딜 곳이 아니라 막히는 곳이다

            bottom = Math.Max(bottom, column.Ground - STEP);
            for (float z = last - STEP; z > bottom; z -= STEP)
            {
                if (shape.GetDepth(ref column, z) <= 0.0f)
                {
                    last = z;
                    continue;
                }
                float low = z, high = last;      // 겉면은 이 사이에 있다
                for (int i = 0; i < 4; i++)
                {
                    float middle = (low + high) * 0.5f;
                    if (shape.GetDepth(ref column, middle) > 0.0f) low = middle;
                    else high = middle;
                }
                return low > column.Ground ? low : (float?)null;
            }
            return null;
        }

        /// <summary>세운 원기둥을 바위 밖으로 한 번 민다. 닿지 않으면 false.</summary>
        /// <param name="bottomZ">살피는 가장 낮은 높이 (발 + 턱)</param>
        /// <param name="topZ">살피는 가장 높은 높이 (머리)</param>
        public static bool PushOut(CliffShape shape, ref float worldX, ref float worldY, float bottomZ, float topZ, float radius)
        {
            if (!shape.IsNearCliff(worldX, worldY)) return false;

            const int LEVELS = 3;
            float pushX = 0.0f, pushY = 0.0f, deepest = 0.0f;
            for (int i = 0; i < LEVELS; i++)
            {
                float z = bottomZ + 0.05f + (topZ - bottomZ - 0.05f) * i / (LEVELS - 1);
                float depth = shape.GetDepth(worldX, worldY, z) + radius;
                if (depth <= deepest) continue;

                float dx = shape.GetDepth(worldX + GRADIENT, worldY, z) - shape.GetDepth(worldX - GRADIENT, worldY, z);
                float dy = shape.GetDepth(worldX, worldY + GRADIENT, z) - shape.GetDepth(worldX, worldY - GRADIENT, z);
                float dz = shape.GetDepth(worldX, worldY, z + GRADIENT) - shape.GetDepth(worldX, worldY, z - GRADIENT);
                float flat = (float)Math.Sqrt(dx * dx + dy * dy);
                if (flat < 1.0e-4f || flat < Math.Abs(dz) * 0.35f) continue;       // 옆면이 아니라 바닥이나 천장이다

                deepest = depth;
                pushX = -dx / flat;
                pushY = -dy / flat;
            }
            if (deepest <= 1.0e-3f) return false;

            deepest = Math.Min(MAX_PUSH, deepest);
            worldX += pushX * deepest;
            worldY += pushY * deepest;
            return true;
        }
    }
}
