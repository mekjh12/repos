using OpenGL;

namespace Physics
{
    /// <summary>
    /// # 캡슐 기하 (CapsuleMath)
    /// 캡슐 충돌 함수가 함께 쓰는 선분 기하. 캡슐의 중심선은 `중심 + 축 × s` (-반길이 ≤ s ≤ 반길이, 축은 단위 벡터)
    ///
    /// ## 함수
    /// | 함수 | 설명 |
    /// |---|---|
    /// | `ClosestParam` | 점에 가장 가까운 선분 위 매개변수 s |
    /// | `SegmentSegment` | 두 선분 사이의 가장 가까운 두 점의 매개변수 |
    /// | `SegmentBox` | 상자 로컬 좌표에서 선분과 상자 사이의 가장 가까운 점쌍 (기울기 이분법) |
    ///
    /// ---
    /// > 벡터 연산을 쓰지 않고 성분으로 계산한다 (할당 없음, 별도 의존 없음)
    /// ! 선분이 상자를 뚫고 지나가면 선분 위 점과 상자 위 점이 같아진다. 안쪽 처리는 부르는 쪽이 한다
    /// </summary>
    internal static class CapsuleMath
    {
        const float PARALLEL_LIMIT = 1.0e-6f;   // 두 선분 방향이 평행하다고 볼 한계 (1 - cos²θ 가 이보다 작으면 평행)
        const int BOX_ITERATIONS = 28;          // 선분-상자 최근접점을 구하는 이분법 반복 횟수 (구간이 2^-28 배로 줄어든다)

        /// <summary>
        /// 점에 가장 가까운 선분 위의 매개변수 s 를 구한다. (선분 끝으로 고정된다.)
        /// </summary>
        /// <param name="center">선분 중심</param>
        /// <param name="axis">선분 방향 (단위 벡터)</param>
        /// <param name="halfLength">선분 반길이</param>
        /// <param name="point">점</param>
        public static float ClosestParam(Vertex3f center, Vertex3f axis, float halfLength, Vertex3f point)
        {
            float s = (point.x - center.x) * axis.x + (point.y - center.y) * axis.y + (point.z - center.z) * axis.z;
            return Clamp(s, -halfLength, halfLength);
        }

        /// <summary>
        /// 두 선분 사이의 가장 가까운 점쌍의 매개변수를 구한다.
        /// - 평행하면 첫 선분의 중심 쪽을 고른다
        /// </summary>
        /// <param name="c1">첫 선분 중심</param>
        /// <param name="a1">첫 선분 방향 (단위 벡터)</param>
        /// <param name="h1">첫 선분 반길이</param>
        /// <param name="c2">둘째 선분 중심</param>
        /// <param name="a2">둘째 선분 방향 (단위 벡터)</param>
        /// <param name="h2">둘째 선분 반길이</param>
        /// <param name="s1">첫 선분 위의 매개변수</param>
        /// <param name="s2">둘째 선분 위의 매개변수</param>
        public static void SegmentSegment(Vertex3f c1, Vertex3f a1, float h1, Vertex3f c2, Vertex3f a2, float h2, out float s1, out float s2)
        {
            float rx = c1.x - c2.x;
            float ry = c1.y - c2.y;
            float rz = c1.z - c2.z;

            float b = a1.x * a2.x + a1.y * a2.y + a1.z * a2.z;   // 방향끼리의 내적
            float c = a1.x * rx + a1.y * ry + a1.z * rz;
            float f = a2.x * rx + a2.y * ry + a2.z * rz;
            float denom = 1.0f - b * b;

            // 제한이 없을 때의 해를 구해 끝으로 고정하고, 둘째를 고정한 뒤 첫째를 다시 구한다.
            s1 = denom > PARALLEL_LIMIT ? Clamp((b * f - c) / denom, -h1, h1) : 0.0f;
            s2 = Clamp(f + b * s1, -h2, h2);
            s1 = Clamp(b * s2 - c, -h1, h1);
        }

        /// <summary>
        /// 상자(중심이 원점이고 축이 좌표축인 상자 로컬 좌표)와 선분 사이의 가장 가까운 점쌍을 구한다.
        /// - 선분 위 점 P(s) 에서 상자까지 거리의 제곱은 s 에 대해 볼록하고, 그 기울기는 (P - 상자 위 최근접점)·축 이다
        /// - 기울기가 0 이 되는 s 를 이분법으로 찾는다 (기울기는 s 가 커질수록 줄지 않는다)
        /// </summary>
        /// <param name="center">선분 중심 (상자 로컬)</param>
        /// <param name="axis">선분 방향 (상자 로컬, 단위 벡터)</param>
        /// <param name="halfLength">선분 반길이</param>
        /// <param name="half">상자 반 크기</param>
        /// <param name="s">가장 가까운 선분 위 점의 매개변수</param>
        /// <param name="onBox">그 점에서 가장 가까운 상자 위의 점 (선분 점이 상자 안이면 그 점 자신)</param>
        public static void SegmentBox(Vertex3f center, Vertex3f axis, float halfLength, Vertex3f half, out float s, out Vertex3f onBox)
        {
            float lo = -halfLength;
            float hi = halfLength;

            if (BoxSlope(center, axis, half, lo) >= 0.0f)
            {
                s = lo;                       // 거리가 처음부터 늘어난다 -> 아래쪽 끝이 가장 가깝다
            }
            else if (BoxSlope(center, axis, half, hi) <= 0.0f)
            {
                s = hi;                       // 끝까지 줄어든다 -> 위쪽 끝이 가장 가깝다
            }
            else
            {
                for (int i = 0; i < BOX_ITERATIONS; i++)
                {
                    float mid = (lo + hi) * 0.5f;
                    if (BoxSlope(center, axis, half, mid) < 0.0f) lo = mid; else hi = mid;
                }
                s = (lo + hi) * 0.5f;
            }

            onBox = new Vertex3f(
                Clamp(center.x + axis.x * s, -half.x, half.x),
                Clamp(center.y + axis.y * s, -half.y, half.y),
                Clamp(center.z + axis.z * s, -half.z, half.z));
        }

        /// <summary>
        /// 선분 위 s 지점에서 (상자까지 거리²)/2 의 기울기: (P - 상자 위 최근접점)·축
        /// </summary>
        private static float BoxSlope(Vertex3f center, Vertex3f axis, Vertex3f half, float s)
        {
            float px = center.x + axis.x * s;
            float py = center.y + axis.y * s;
            float pz = center.z + axis.z * s;

            return (px - Clamp(px, -half.x, half.x)) * axis.x
                 + (py - Clamp(py, -half.y, half.y)) * axis.y
                 + (pz - Clamp(pz, -half.z, half.z)) * axis.z;
        }

        /// <summary>
        /// 값을 [min, max] 범위로 고정한다.
        /// </summary>
        private static float Clamp(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}