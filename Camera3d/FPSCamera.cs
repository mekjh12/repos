using Common.Abstractions;
using OpenGL;

namespace Camera3d
{
    public class FPSCamera : Camera
    {
        public FPSCamera(string name, float x, float y, float z, float yaw, float pitch) : base(name, x, y, z)
        {
            CameraYaw = yaw;
            CameraPitch = pitch;
            UpdateCameraVectors();
        }

        /// <summary>역투영 행렬 (미구현: 단위 행렬 반환)</summary>
        public override Matrix4x4f ProjectiveRevMatrix => Matrix4x4f.Identity;

        public override void UpdateCameraVectors() => SetBasis(DirectionFromAngles());
    }
}