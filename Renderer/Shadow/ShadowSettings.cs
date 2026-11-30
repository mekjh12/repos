using System;

namespace Renderer
{
    /// <summary>
    /// 캐스케이드 섀도맵 설정. 
    /// 값은 Validate 로 검증한다.
    /// </summary>
    public sealed class ShadowSettings
    {
        /// <summary>
        /// 디퍼드 셰이더의 블렌딩 로직이 가정하는 최대 캐스케이드 수
        /// </summary>
        public const int MaxCascades = 4;

        /// <summary>
        /// 구간을 나누는 거리 (m). 캐스케이드 k가 시선 방향으로 끝나는 거리 bₖ(m).
        /// </summary>
        public float[] Splits { get; set; } = { 40f, 120f, 350f, 1000f }; // b₁ = Splits[0], b₂ = Splits[1], ...

        /// <summary>
        /// 인접 캐스케이드가 겹치는 비율 (0 초과 ~ 0.5 이하)
        /// </summary>
        public float Overlap { get; set; } = 0.1f;  // aₖ = bₖ₋₁ - Overlap * (bₖ₋₁ - bₖ₋₂), b₋₁ = 0

        /// <summary>
        /// 섀도맵 한 변의 텍셀 수. 2048이 적당하다. 2의 거듭제곱이어야 한다.
        /// </summary>
        public int Resolution { get; set; } = 2048; // 텍셀 크기 T 를 float 로 정확히 표현하기 위해

        /// <summary>
        /// 태양 고도가 이 값(도) 이하이면 그림자를 끈다.
        /// </summary>
        public float MinSunElevationDegrees { get; set; } = 2f; // 낮은 고도에서 그림자가 무한히 길어지는 것을 막는다

        /// <summary>
        /// 비교 깊이를 빛 쪽으로 당기는 거리 (텍셀 수 × 텍셀 크기, m).
        /// </summary>
        public float DepthBiasTexels { get; set; } = 1.0f;

        /// <summary>
        /// 캐스케이드 수
        /// </summary>
        public int CascadeCount => Splits?.Length ?? 0;

        /// <summary>
        /// 태양 쪽으로 깊이 범위를 늘리는 거리 (m)
        /// </summary>
        // 카메라 절두체 밖의 산봉우리 같은 캐스터가 잘리지 않도록 한다. 0 이면 절두체 조각 범위만 쓴다.
        // 지형 깊이 패스는 TCS 의 셀 컬링이 광원 near 평면을 그대로 쓰므로 0 이면 태양 쪽 산이 사라진다.
        public float CasterExtension { get; set; } = 1000f;

        /// <summary>
        /// 샘플 위치를 표면 법선 쪽으로 이 만큼 밀어 셀프 섀도(acne)를 줄인다.
        /// </summary>
        // 법선 방향 오프셋 (텍셀 수). 
        // 실제 거리 = 이 값 × 해당 캐스케이드의 텍셀 크기. (8.3.4 깊이 오프셋을 읽기 전까지의 임시 방식)
        public float NormalOffsetTexels { get; set; } = 1.5f;

        // 캐스케이드 가장자리에 남기는 여유 텍셀 수 (한쪽 기준).
        // 텍셀 스냅으로 중심이 최대 1텍셀 움직이는 것과 PCF 커널 반경을 흡수한다.
        public int BorderTexels { get; set; } = 2;

        /// <summary>
        /// 설정이 올바르지 않으면 ArgumentException 을 던진다
        /// </summary>
        public void Validate()
        {
            if (Splits == null || Splits.Length < 1 || Splits.Length > MaxCascades)
                throw new ArgumentException($"Splits 는 1~{MaxCascades}개여야 합니다.");

            float prev = 0f;
            for (int i = 0; i < Splits.Length; i++)
            {
                if (!(Splits[i] > prev))
                    throw new ArgumentException($"Splits 는 0 보다 크고 오름차순이어야 합니다 (인덱스 {i}).");
                prev = Splits[i];
            }

            if (!(Overlap > 0f && Overlap <= 0.5f))
                throw new ArgumentException("Overlap 은 0 초과 0.5 이하여야 합니다.");

            if (Resolution < 256 || (Resolution & (Resolution - 1)) != 0)
                throw new ArgumentException("Resolution 은 256 이상의 2의 거듭제곱이어야 합니다.");

            if (BorderTexels < 0 || BorderTexels * 8 > Resolution)
                throw new ArgumentException("BorderTexels 가 범위를 벗어났습니다.");

            if (CasterExtension < 0f)
                throw new ArgumentException("CasterExtension 은 0 이상이어야 합니다.");

            if (NormalOffsetTexels < 0f || DepthBiasTexels < 0f)
                throw new ArgumentException("NormalOffsetTexels / DepthBiasTexels 는 0 이상이어야 합니다.");

            if (MinSunElevationDegrees < 0f || MinSunElevationDegrees >= 90f)
                throw new ArgumentException("MinSunElevationDegrees 는 0 이상 90 미만이어야 합니다.");
        }
    }
}