using OpenGL;
using System.Runtime.InteropServices;

namespace Light
{
    /// <summary>
    /// Uniform Buffer Object (UBO) 전달용 구조체 [std140 정렬 명세 준수 - 총 96 Bytes]
    /// GLSL 의 LightingBlock 과 1:1 이다 (앞의 3개는 이전과 같은 자리·같은 뜻이라 기존 셰이더와 호환된다).
    /// 복사휘도 값은 모두 하늘 LUT 와 같은 선형 HDR 단위다.
    /// </summary>
    [StructLayout(LayoutKind.Sequential, Pack = 16)]
    public struct LightingUBO
    {
        /// <summary>
        /// [Offset  0] 하늘 앰비언트 (Ambient Light)
        /// - RGB : 색 (최대 채널 1 로 정규화)
        /// - A   : 크기 (색에 곱해서 쓴다. 알베도에 곱하면 반사 복사휘도)
        /// </summary>
        public Vertex4f AmbientData;

        /// <summary>
        /// [Offset 16] 태양 방향 (Sun Light Direction)
        /// - XYZ : 지표 → 태양 방향 단위벡터 (셰이더의 lightDir 과 같은 방향)
        /// - W   : 미사용 (std140 16-byte 정렬 패딩)
        /// </summary>
        public Vertex4f SunLightDirection;

        /// <summary>
        /// [Offset 32] 태양빛 (Sun Light Properties)
        /// - RGB : 색 (대기 투과율, 최대 채널 1 로 정규화)
        /// - A   : 크기 (ESun × 투과율 / π × 지평선 페이드. 알베도 × cosθ 에 곱한다)
        /// </summary>
        public Vertex4f SunLightColor;

        /// <summary>
        /// [Offset 48] 지면 반사 앰비언트 (아래를 향한 면이 받는 빛)
        /// - RGB : 복사휘도 계수 (크기까지 포함. 곱할 값 없음)
        /// - A   : 미사용
        /// </summary>
        public Vertex4f GroundAmbient;

        /// <summary>
        /// [Offset 64] 공통 파라미터
        /// - X : 노출 (하늘과 지면이 같이 쓴다. 고도에 따라 자동 조절)
        /// - Y : 공기의 짙기 (1/m). 0 = 공기 원근 끔 (inc_aerial.glsl)
        /// - Z : 1 / 안개의 두께 (1/m)
        /// - W : 안개가 깔린 바닥의 높이 (m)
        /// </summary>
        public Vertex4f SkyParams;

        /// <summary>
        /// [Offset 80] 밤하늘 바닥 복사휘도
        /// - RGB : 하늘 픽셀에 제곱합으로 섞는다 (밤에도 완전한 검정이 되지 않게)
        /// - A   : 감마 (2.2 = 감마 변환, 1 = 하지 않음)
        /// </summary>
        public Vertex4f NightSky;
    }
}