using OpenGL;
using System;

namespace BillBoard
{
    /// <summary>
    /// 방향 ↔ 칸 계산. Shader/ImpostorCommon.glsl 과 공식이 같아야 한다.
    ///
    /// 좌표계: Z 가 위쪽.
    ///   방향 dir = 바운딩 구 중심 → 카메라 (단위 벡터)
    ///          = (cos p · cos y,  cos p · sin y,  sin p)    y = 수평 각도, p = 수직 각도
    ///
    ///   칸 (h, v):  y = 360° × h / YawCount
    ///               p = PitchMin + (PitchMax − PitchMin) × v / (PitchCount − 1)
    ///
    ///   칸 안의 이미지 축 (gluLookAt 과 같음, 위쪽 벡터 = +Z):
    ///     f     = −dir                       (카메라가 보는 방향)
    ///     right = normalize(f × Z)           (이미지 +u)
    ///     up    = right × f                  (이미지 +v)
    /// </summary>
    public static class ImpostorLayout
    {
        private const float DEG2RAD = (float)(Math.PI / 180.0);
        private const float RAD2DEG = (float)(180.0 / Math.PI);

        public static float YawDeg(ImpostorSettings s, int h) => 360f * h / s.YawCount;

        public static float PitchDeg(ImpostorSettings s, int v)
            => s.PitchCount <= 1
                ? s.PitchMinDeg
                : s.PitchMinDeg + (s.PitchMaxDeg - s.PitchMinDeg) * v / (s.PitchCount - 1);

        /// <summary>칸 번호 (행 우선: v 행의 h 번째).</summary>
        public static int FrameIndex(ImpostorSettings s, int h, int v) => v * s.YawCount + h;

        /// <summary>칸의 왼쪽 아래 픽셀 (GL 텍스처 좌표, 아래가 0).</summary>
        public static void FrameOrigin(ImpostorSettings s, int h, int v, out int x, out int y)
        {
            x = h * s.FrameSize;
            y = v * s.FrameSize;
        }

        /// <summary>수평·수직 각도 [deg] → 중심에서 카메라로 가는 단위 벡터.</summary>
        public static Vertex3f Direction(float yawDeg, float pitchDeg)
        {
            float y = yawDeg * DEG2RAD, p = pitchDeg * DEG2RAD;
            float cp = (float)Math.Cos(p);
            return new Vertex3f(cp * (float)Math.Cos(y), cp * (float)Math.Sin(y), (float)Math.Sin(p));
        }

        public static Vertex3f FrameDirection(ImpostorSettings s, int h, int v)
            => Direction(YawDeg(s, h), PitchDeg(s, v));

        /// <summary>칸 이미지의 오른쪽(+u)·위쪽(+v) 월드 축. 런타임 사각형 방향과 같아야 한다.</summary>
        public static void FrameBasis(Vertex3f dir, out Vertex3f right, out Vertex3f up)
        {
            Vertex3f f = new Vertex3f(-dir.x, -dir.y, -dir.z);
            right = Normalize(Cross(f, new Vertex3f(0f, 0f, 1f)));
            up = Cross(right, f);
        }

        /// <summary>
        /// 방향 → 칸 좌표 (실수). fh ∈ [0, YawCount) 는 끝에서 처음으로 이어지고,
        /// fv ∈ [0, PitchCount − 1] 은 범위 밖이면 끝 칸에 고정된다.
        /// </summary>
        public static void DirectionToFrame(ImpostorSettings s, Vertex3f dir, out float fh, out float fv)
        {
            float yaw = (float)Math.Atan2(dir.y, dir.x) * RAD2DEG;
            if (yaw < 0f) yaw += 360f;
            fh = yaw / 360f * s.YawCount;
            if (fh >= s.YawCount) fh -= s.YawCount;

            float len = Length(dir);
            float pitch = (float)Math.Asin(Clamp(len > 1e-6f ? dir.z / len : 0f, -1f, 1f)) * RAD2DEG;
            float range = s.PitchMaxDeg - s.PitchMinDeg;
            fv = s.PitchCount <= 1 || range <= 0f
                ? 0f
                : Clamp((pitch - s.PitchMinDeg) / range * (s.PitchCount - 1), 0f, s.PitchCount - 1);
        }

        // ── 작은 벡터 도우미 (라이브러리 버전 차이를 피하려고 직접 구현) ──
        internal static Vertex3f Cross(Vertex3f a, Vertex3f b)
            => new Vertex3f(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);

        internal static float Dot(Vertex3f a, Vertex3f b) => a.x * b.x + a.y * b.y + a.z * b.z;

        internal static float Length(Vertex3f v) => (float)Math.Sqrt(Dot(v, v));

        internal static Vertex3f Normalize(Vertex3f v)
        {
            float len = Length(v);
            return len > 1e-8f ? new Vertex3f(v.x / len, v.y / len, v.z / len) : new Vertex3f(1f, 0f, 0f);
        }

        internal static float Clamp(float x, float lo, float hi) => x < lo ? lo : (x > hi ? hi : x);
    }
}
