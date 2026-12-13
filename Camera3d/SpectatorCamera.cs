using Common.Abstractions;

namespace Camera3d
{
    /// <summary>
    /// 객관적인 제3자 시점을 제공하는 관찰자 카메라 클래스입니다.
    /// 메인 카메라와는 독립적으로 시점과 각도를 제어할 수 있습니다.
    /// </summary>
    /// <remarks>
    /// 사용 예시:
    /// - 게임의 리플레이/관전 모드
    /// - 시뮬레이션의 관찰자 시점
    /// - 교육용 보조 시점
    /// </remarks>
    public class SpectatorCamera : Camera
    {
        public SpectatorCamera(string name, float x, float y, float z, float yaw = 0.0f, float pitch = 0.0f)
            : base(name, x, y, z)
        {
            CameraYaw = yaw;
            CameraPitch = pitch;
            UpdateCameraVectors();
        }

        public override void UpdateCameraVectors() => SetBasis(DirectionFromAngles());
    }
}