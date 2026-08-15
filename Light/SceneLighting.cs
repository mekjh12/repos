using OpenGL;
using System.Numerics;

namespace Light
{
    // 편의용 데이터 클래스
    public class SceneLighting
    {
        public Vertex3f AmbientColor { get; set; }
        public float AmbientIntensity { get; set; }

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
            AmbientIntensity = 1.0f;

            SunDirection = new Vertex3f(0.3f, 0.5f, -0.8f).Normalized;
            SunColor = new Vertex3f(1.0f, 0.95f, 0.85f);
            SunIntensity = 1.2f;
        }

        // UBO 구조체로 변환
        public LightingUBO ToUBO()
        {
            return new LightingUBO
            {
                ambientColor = new Vector3(
                    AmbientColor.x * AmbientIntensity,
                    AmbientColor.y * AmbientIntensity,
                    AmbientColor.z * AmbientIntensity
                ),
                lightDirection = new Vector3(
                    SunDirection.x,
                    SunDirection.y,
                    SunDirection.z
                ),
                lightColor = new Vector3(
                    SunColor.x * SunIntensity,
                    SunColor.y * SunIntensity,
                    SunColor.z * SunIntensity
                )
            };
        }

        public void Update(float duration, Vertex3f sunDirection)
        {
            // 시간에 따라 라이팅을 업데이트하는 로직을 여기에 추가할 수 있습니다.
            // 예: 낮과 밤의 전환, 날씨 변화 등

            // 태양 방향이 지표 아래로 향하지 않도록 보정
            if (sunDirection.z < 0) sunDirection = -sunDirection;

            SunDirection = sunDirection.Normalized;
        }

    }
}
