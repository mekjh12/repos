using OpenGL;
using System.Runtime.InteropServices;

namespace Common
{
    /// <summary>
    /// 대기 산란(O'Neil, GPU Gems 2 "Accurate Atmospheric Scattering") 셰이더 상수.
    /// 하늘 LUT 계산과 디퍼드 셰이딩이 UBO 로 함께 쓴다.
    /// <para>
    /// 메모리 배치는 GLSL std140 UBO 와 1:1 로 맞춰져 있다 (총 96바이트 = 16바이트 × 6).
    /// 필드의 순서·개수를 바꾸면 셰이더의 uniform 블록 선언도 같이 바꿔야 한다.
    /// </para>
    /// 거리 단위는 모두 미터(m)이고, 월드는 Z-up 이다.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct AtmosphereData
    {
        /// <summary>
        /// 파장별 레일리 산란 보정값 1/λ⁴ (xyz = R, G, B, w 는 사용 안 함).
        /// λ 는 μm 단위이며 보통 (0.650, 0.570, 0.475). 파장이 짧을수록(파랑) 값이 커서 하늘이 푸르게 보인다.
        /// </summary>
        public Vertex4f InvWavelength;

        /// <summary>
        /// 지구 중심의 월드 좌표 (xyz, w 는 사용 안 함).
        /// 지표면이 z=0 이면 (0, 0, -지구반지름) 이다. 카메라 높이·광선-구 교차 계산의 기준점.
        /// </summary>
        public Vertex4f EarthCenter;

        /// <summary>지구(행성) 반지름 (m). 대기의 안쪽 경계.</summary>
        public float InnerRadius;

        /// <summary>대기 최상층 반지름 (m). 보통 InnerRadius 의 1.025배 (O'Neil 다항식의 전제).</summary>
        public float OuterRadius;

        /// <summary>레일리 산란 상수 Kr × 태양 밝기 ESun. 공기 분자에 의한 푸른 산란의 세기.</summary>
        public float KrESun;

        /// <summary>미(Mie) 산란 상수 Km × 태양 밝기 ESun. 에어로졸에 의한 태양 주변 헤일로의 세기.</summary>
        public float KmESun;

        /// <summary>Kr × 4π. 레일리 광학 깊이(감쇠) 계산에 쓴다.</summary>
        public float Kr4PI;

        /// <summary>Km × 4π. 미 광학 깊이(감쇠) 계산에 쓴다.</summary>
        public float Km4PI;

        /// <summary>1 / (OuterRadius - InnerRadius). 고도를 0~1 의 대기 비율로 바꾸는 배율.</summary>
        public float Scale;

        /// <summary>
        /// 대기 밀도의 평균 높이 비율 (보통 0.25).
        /// 밀도가 e^(-h / ScaleDepth) 로 지수 감소한다고 가정할 때의 스케일 높이.
        /// </summary>
        public float ScaleDepth;

        /// <summary>Scale / ScaleDepth. 셰이더에서 매 샘플 나눗셈을 피하려고 미리 계산해 둔 값.</summary>
        public float ScaleOverScaleDepth;

        /// <summary>시선·태양 방향 광선 적분의 샘플 수 (float). 클수록 정확하고 느리다.</summary>
        public float SamplesF;

        /// <summary>
        /// 미 산란 위상함수의 비대칭 계수 g (-1 ~ 1).
        /// 음수면 태양 방향으로 강하게 뭉치고, 절댓값이 1에 가까울수록 태양 주변 헤일로가 좁고 밝다.
        /// </summary>
        public float G;

        /// <summary>g². 위상함수에서 매 픽셀 제곱 계산을 피하려는 미리 계산한 값.</summary>
        public float G2;

        /// <summary>
        /// 톤매핑 노출값. 1 - exp(-Exposure × color) 형태로 HDR 을 압축한다.
        /// 클수록 밝아지고 채널이 포화되기 쉽다.
        /// </summary>
        public float Exposure;

        /// <summary>std140 16바이트 정렬용 패딩. 값은 사용하지 않는다.</summary>
        public float _pad;

        /// <summary>std140 16바이트 정렬용 패딩. 값은 사용하지 않는다.</summary>
        public float _pad1;

        /// <summary>std140 16바이트 정렬용 패딩. 값은 사용하지 않는다.</summary>
        public float _pad2;
    }
}