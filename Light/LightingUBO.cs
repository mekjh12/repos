using OpenGL;
using System.Runtime.InteropServices;

namespace Light
{
    /// <summary>
    /// Uniform Buffer Object (UBO) 전달용 구조체 [std140 정렬 명세 준수 - 총 48 Bytes]
    /// </summary>
    [StructLayout(LayoutKind.Sequential, Pack = 16)]
    public struct LightingUBO
    {
        /// <summary>
        /// [Offset  0] 환경광 (Ambient Light)
        /// - RGB : 환경광 색상 (Ambient Color)
        /// - A   : 환경광 강도 (Ambient Intensity)
        /// </summary>
        public Vertex4f AmbientData;

        /// <summary>
        /// [Offset 16] 태양광 방향 (Sun Light Direction)
        /// - XYZ : 태양 → 지표면 방향 벡터 (Direction Vector)
        /// - W   : 미사용 (std140 16-byte 정렬 패딩)
        /// </summary>
        public Vertex4f SunLightDirection;

        /// <summary>
        /// [Offset 32] 태양광 색상 및 강도 (Sun Light Properties)
        /// - RGB : 태양광 색상 (Sun Light Color)
        /// - A   : 태양광 강도 (Sun Light Intensity)
        /// </summary>
        public Vertex4f SunLightColor;
    }
}