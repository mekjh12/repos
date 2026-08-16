using OpenGL;
using System.Numerics;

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
            // 기본값
            AmbientColor = new Vertex3f(0.5f, 0.5f, 0.6f);
            AmbientIntensity = 0.3f;

            SunDirection = new Vertex3f(1.3f, 0.0f, 0.1f).Normalized;
            SunColor = new Vertex3f(1.0f, 0.95f, 0.85f);
            SunIntensity = 1.2f;
        }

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
