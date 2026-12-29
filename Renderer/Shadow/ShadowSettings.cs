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
        /// 캐스케이드마다 섀도맵을 다시 쓰는 가장 긴 프레임 수. 1 = 매 프레임 다시 그린다. 배열이 짧으면 나머지는 1 이다
        /// </summary>
        // 보이는 범위가 그려 둔 상자를 벗어나거나 해가 움직이면 이 수를 채우지 않아도 바로 다시 그린다.
        // 상자 안의 물체가 바뀐 것(집을 놓음, 문을 엶)은 늦어도 이 프레임 수 뒤에 나타난다.
        public int[] HoldFrames { get; set; } = new int[0];

        /// <summary>
        /// 캐스케이드마다 상자를 넓게 잡는 비율. 다시 쓰는 동안 카메라가 움직일 여유이다. 그만큼 텍셀이 커진다. 배열이 짧으면 나머지는 0 이다
        /// </summary>
        public float[] HoldMargins { get; set; } = new float[0];

        /// <summary>
        /// 해가 이만큼(도) 움직여야 그림자의 방향을 바꾼다. 그동안은 그려 둔 섀도맵을 다시 쓴다
        /// </summary>
        public float SunHoldDegrees { get; set; } = 0.05f; // 높이 10 m 의 그림자 끝이 1 ~ 2 cm 움직이는 각도 (해의 고도 45도)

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

            if (HoldFrames == null || HoldMargins == null || SunHoldDegrees < 0f)
                throw new ArgumentException("HoldFrames, HoldMargins 는 null 이 아니고 SunHoldDegrees 는 0 이상이어야 합니다.");
        }
    }
}