using OpenGL;
using System;

namespace Light
{
    /// <summary>
    /// # 광원이 덮는 범위 (LightExtent)
    /// 광원의 공이 화면의 어디를 덮는지 구한다 (FGED2 8.2, 9.4). GL 을 쓰지 않는다
    ///
    /// ## 좌표
    /// `center` 는 시점 공간이다: x = 오른쪽, y = 위, z = 앞 (m)
    /// `focal` 은 투영 행렬의 `1 / tan(fovy / 2)`, `aspect` 는 너비 / 높이
    /// </summary>
    public static class LightExtent
    {
        /// <summary>
        /// 공이 시야에 조금이라도 들어오는가. 옆, 위아래, 앞의 평면으로 가린다
        /// </summary>
        public static bool IsSphereInView(Vertex3f center, float radius, float focal, float aspect, float near)
        {
            if (center.z + radius < near) return false;

            float fx = focal / aspect;
            if (Math.Abs(center.x) * fx - center.z > radius * (float)Math.Sqrt(fx * fx + 1f)) return false;
            return Math.Abs(center.y) * focal - center.z <= radius * (float)Math.Sqrt(focal * focal + 1f);
        }

        /// <summary>
        /// 공을 감싸는 화면의 사각형 (NDC: x = x0, y = y0, z = x1, w = y1). 덮는 곳이 없으면 false
        /// > 눈이 공 안에 있으면 화면 전체이다
        /// </summary>
        public static bool TryGetScreenRect(Vertex3f center, float radius, float focal, float aspect, out Vertex4f rect)
        {
            rect = new Vertex4f(-1f, -1f, 1f, 1f);
            if (center.z < -radius) return false;

            float distanceSquared = center.x * center.x + center.y * center.y + center.z * center.z;
            if (distanceSquared <= radius * radius) return true;

            GetAxisRange(center.x, center.z, radius, focal / aspect, out float x0, out float x1);
            GetAxisRange(center.y, center.z, radius, focal, out float y0, out float y1);
            rect = new Vertex4f(x0, y0, x1, y1);
            return x0 < x1 && y0 < y1;
        }

        /// <summary>시점 공간의 깊이를 투영한 뒤의 깊이 (NDC) 로 바꾼다. `CreateProjectionMatrix` 와 같은 식이다.</summary>
        public static float GetNdcDepth(float viewZ, float near, float far)
        {
            float depth = (far / (far - near) * viewZ - near * far / (far - near)) / viewZ;
            return Math.Max(-1f, Math.Min(1f, depth));
        }

        /// <summary>한 축에서 눈을 지나 공에 접하는 두 직선으로 화면의 구간을 구한다. 접점이 눈 뒤에 있는 쪽은 화면 끝까지이다</summary>
        private static void GetAxisRange(float side, float depth, float radius, float focal, out float min, out float max)
        {
            min = -1f;
            max = 1f;

            float lengthSquared = side * side + depth * depth;
            float tangentSquared = lengthSquared - radius * radius;
            if (tangentSquared <= 0f) return;

            float length = (float)Math.Sqrt(lengthSquared);
            float cos = (float)Math.Sqrt(tangentSquared) / length;
            for (int sign = -1; sign <= 1; sign += 2)
            {
                float sin = radius / length * sign;
                float x = side * cos + depth * sin;
                float z = depth * cos - side * sin;
                if (z <= 1e-4f) continue;

                float edge = x / z * focal;
                if (sign > 0) max = Math.Min(max, edge);
                else min = Math.Max(min, edge);
            }
        }
    }
}
