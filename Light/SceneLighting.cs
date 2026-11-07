using OpenGL;
using System;
using ZetaExt;

namespace Light
{
    // 편의용 데이터 클래스
    public class SceneLighting
    {
        public Vertex3f AmbientColor { get; set; }
        public float AmbientIntensity { get; set; } = 1.0f;

        /// <summary>
        /// 지표로부터 태양으로 향하는 단위벡터
        /// </summary>
        public Vertex3f SunDirection { get; set; }

        public Vertex3f SunColor { get; set; }
        public float SunIntensity { get; set; }

        public SceneLighting()
        {
            SunDirection = new Vertex3f(1.0f, 0.0f, 0.1f).Normalized;
            UpdateByElevation(6.0f);    // 기본값: 고도 6도 (일출 직후)
        }

        /// <summary>
        /// 태양 고도각(도)에 따라 태양색·강도·앰비언트를 갱신한다.
        /// FormTerrain2에서 태양 방향이 바뀔 때마다 호출한다.
        /// </summary>
        public void UpdateByElevation(float elevationDeg)
        {
            // 고도 -6° ~ +90° 범위를 0~1로 정규화
            float t = Math.Max(elevationDeg + 6f, 0f) / 96f;   // -6=0, 90=1
            t = Math.Min(t, 1.0f);

            // 지평선 근처(t=0): 주황빛 태양,  정오(t=1): 흰 태양
            SunColor = Lerp3(
                new Vertex3f(1.0f, 0.30f, 0.05f),   // 일출·일몰: 주황
                new Vertex3f(1.0f, 0.80f, 0.50f),   // 저고도:   노을
                new Vertex3f(1.0f, 0.97f, 0.90f),   // 정오:     따뜻한 흰빛
                t);

            // 강도: 지평선=0, 10도=1.0, 정오=1.3
            float tIntensity = Math.Min(Math.Max(elevationDeg, 0f) / 10f, 1.0f);
            SunIntensity = MathF.Lerp(0.0f, 1.3f, tIntensity);

            // 앰비언트: 낮=하늘 반사(파랑기), 노을=주황기, 밤=어둡게
            if (elevationDeg < 0f)
            {
                // 지평선 아래: 여명/황혼
                float night = Math.Max(-elevationDeg / 6f, 0f);   // 0~1 (어두워짐)
                AmbientColor = Lerp(
                    new Vertex3f(0.40f, 0.25f, 0.20f),   // 여명/황혼 주황빛
                    new Vertex3f(0.05f, 0.05f, 0.10f),   // 완전한 밤
                    night);
                AmbientIntensity = MathF.Lerp(0.25f, 0.05f, night);
            }
            else
            {
                float tAmb = Math.Min(t * 1.5f, 1.0f);
                AmbientColor = Lerp(
                    new Vertex3f(0.50f, 0.30f, 0.20f),   // 저고도: 주황기 앰비언트
                    new Vertex3f(0.45f, 0.52f, 0.65f),   // 정오:   하늘 반사 파랑
                    tAmb);
                AmbientIntensity = MathF.Lerp(0.20f, 0.40f, tAmb);
            }
        }

        // ── 헬퍼 ─────────────────────────────────────────────
        private static Vertex3f Lerp(Vertex3f a, Vertex3f b, float t)
            => new Vertex3f(
                MathF.FusedMultiplyAdd(b.x - a.x, t, a.x),
                MathF.FusedMultiplyAdd(b.y - a.y, t, a.y),
                MathF.FusedMultiplyAdd(b.z - a.z, t, a.z));

        // t=0→a, t=0.5→b, t=1→c 의 2구간 보간
        private static Vertex3f Lerp3(Vertex3f a, Vertex3f b, Vertex3f c, float t)
            => t < 0.5f
               ? Lerp(a, b, t * 2f)
               : Lerp(b, c, (t - 0.5f) * 2f);

        // UBO 구조체로 변환
        public LightingUBO ToUBO()
        {
            return new LightingUBO
            {
                AmbientData = new Vertex4f(
                    AmbientColor.x * AmbientIntensity,
                    AmbientColor.y * AmbientIntensity,
                    AmbientColor.z * AmbientIntensity,
                    AmbientIntensity
                ),
                SunLightDirection = new Vertex4f(
                    SunDirection.x,
                    SunDirection.y,
                    SunDirection.z,
                    0.0f                // 미사용
                ),
                SunLightColor = new Vertex4f(
                    SunColor.x,
                    SunColor.y,
                    SunColor.z,
                    SunIntensity
                )
            };
        }
    }
}
