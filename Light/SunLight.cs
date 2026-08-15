using OpenGL;
using ZetaExt;

namespace Lights
{
    /// <summary>
    /// 태양의 방위각과 고도각을 관리하는 클래스
    /// </summary>
    public class SunLight
    {
        private SolarAngles _angles;
        private Vertex3f _direction;    // 태양에서 지표면을 향하는 벡터

        public struct SolarAngles
        {
            public float azimuth;    // 방위각 (0-360도)
            public float elevation;  // 고도각 (0-90도)

            /// <summary>
            /// 생성자
            /// </summary>
            /// <param name="azimuth">방위각 (0-360도)</param>
            /// <param name="elevation">고도각 (0-90도)</param>
            public SolarAngles(float azimuth, float elevation)
            {
                this.azimuth = azimuth;
                this.elevation = elevation;
            }
        }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="azimuth">방위각 (0-360도)</param>
        /// <param name="elevation">고도각 (0-90도)</param>

        public SunLight(float azimuth, float elevation)
        {
            _angles = new SolarAngles(azimuth, elevation);
            UpdateDirection();
        }

        /// <summary>
        /// 태양에서 지표면을 향하는 단위벡터
        /// </summary>
        public Vertex3f Direction => _direction;

        /// <summary>
        /// 방위각(0-360도) 
        /// </summary>
        public float Azimuth => _angles.azimuth;

        /// <summary>
        /// 고도각(0-90도)
        /// </summary>
        public float Elevation => _angles.elevation;

        public void SetSolarAngles(SolarAngles angles)
        {
            _angles = angles;
            UpdateDirection();
        }

        /// <summary>
        /// 방위각만 변경(0-360도)
        /// </summary>
        /// <param name="azimuth"></param>
        public void SetAzimuth(float azimuth)
        {
            // 0-360도 범위로 정규화
            azimuth = azimuth % 360f;
            if (azimuth < 0) azimuth += 360f;

            _angles.azimuth = azimuth;
            UpdateDirection();
        }


        /// <summary>
        /// 
        /// </summary>
        /// <param name="deltaAzimuth"></param>
        public void SetDeltaAzimuth(float deltaAzimuth)
        {
            // 0-360도 범위로 정규화
            _angles.azimuth = (_angles.azimuth + deltaAzimuth) % 360f;
            if (_angles.azimuth < 0) _angles.azimuth += 360f;
            UpdateDirection();
        }

        /// <summary>
        /// 고도각만 변경(0-90도)
        /// </summary>
        /// <param name="elevation"></param>
        public void SetElevation(float elevation)
        {
            // 0-90도 범위로 제한
            elevation = elevation.Clamp(0f, 90f);

            _angles.elevation = elevation;
            UpdateDirection();
        }

        public void SetDeltaElevation(float deltaElevation)
        {
            // 0-90도 범위로 제한
            _angles.elevation += deltaElevation;
            _angles.elevation = _angles.elevation.Clamp(0f, 90f);
            UpdateDirection();
        }


        /// <summary>
        /// 태양에서 지표면을 향하는 벡터
        /// </summary>
        private void UpdateDirection()
        {
            float rad_azimuth = _angles.azimuth.ToRadian();
            float rad_elevation = _angles.elevation.ToRadian();

            // 관찰자 위치에서 태양을 향하는 벡터 계산
            Vertex3f sunDirection = new Vertex3f(
                MathF.Cos(rad_elevation) * MathF.Cos(rad_azimuth),
                MathF.Cos(rad_elevation) * MathF.Sin(rad_azimuth),
                MathF.Sin(rad_elevation)
            ).Normalized;

            // 태양에서 지표면을 향하는 벡터는 이의 반대 방향
            _direction = -sunDirection;
        }
    }
}
