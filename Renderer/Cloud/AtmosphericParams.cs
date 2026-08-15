using OpenGL;
using System;

namespace Renderer
{
    /// <summary>
    /// O'Neil 대기 산란 파라미터 (전역 설정)
    /// </summary>
    public static class AtmosphericParams
    {
        /// <summary>행성 표면 반지름 (m)</summary>
        public static float InnerRadius { get; set; } = 6_356_000f;

        /// <summary>대기 상단 반지름 (InnerRadius * 1.025 권장)</summary>
        public static float OuterRadius { get; set; } = 6_356_000f * 1.025f;

        /// <summary>Rayleigh 산란 상수</summary>
        public static float Kr { get; set; } = 0.0025f;

        /// <summary>Mie 산란 상수</summary>
        public static float Km { get; set; } = 0.0010f;

        /// <summary>태양 밝기</summary>
        public static float ESun { get; set; } = 1.0f;

        /// <summary>Mie 비대칭 계수</summary>
        public static float G { get; set; } = -0.990f;

        /// <summary>밀도 스케일 하이트 비율</summary>
        public static float ScaleDepth { get; set; } = 0.25f;

        /// <summary>HDR 노출 계수</summary>
        public static float Exposure { get; set; } = 1.0f;

        /// <summary>적분 샘플 수</summary>
        public static int Samples { get; set; } = 5;

        /// <summary>파장의 역수 (1/λ^4)</summary>
        public static Vertex3f InvWavelength { get; set; } = new Vertex3f(
            (float)(1.0 / Math.Pow(0.650, 4)),
            (float)(1.0 / Math.Pow(0.570, 4)),
            (float)(1.0 / Math.Pow(0.475, 4))
        );
    }
}