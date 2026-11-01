using OpenGL;
using Common;
using System;
using ZetaExt;
using Common.Abstractions;
namespace Camera3d
{
    /// <summary>
    /// 카메라 관련 행렬을 관리하는 UBO
    /// Binding Point: 0
    /// 포함: view, proj, vp, invVp, cameraPos
    /// </summary>
    public class CameraUBO : IDisposable
    {
        private const int BINDING_POINT = UboBindings.Camera;
        private uint _uboHandle;

        private const int MATRIX_SIZE = 64;
        private const int VEC3_SIZE = 16;
        private const int BUFFER_SIZE = MATRIX_SIZE * 5 + VEC3_SIZE; // view, proj, vp, invVp, cameraPos

        // 오프셋
        private const int OFFSET_VIEW = 0;
        private const int OFFSET_PROJ = 64;
        private const int OFFSET_VP = 128;
        private const int OFFSET_INV_VP = 192;
        private const int OFFSET_CAMERA_POS = 256;

        public uint UboHandle => _uboHandle;

        public CameraUBO()
        {
            _uboHandle = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.UniformBuffer, _uboHandle);
            Gl.BufferData(BufferTarget.UniformBuffer, BUFFER_SIZE, IntPtr.Zero, BufferUsage.DynamicDraw);
            Gl.BindBufferBase(BufferTarget.UniformBuffer, BINDING_POINT, _uboHandle);
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
        }

        public void UpdateCameraUbo(Camera camera)
        {
            UpdateViewProjMatrices(camera.ViewMatrix, camera.ProjectiveMatrix, camera.Position, camera.Time);
        }

        /// <summary>
        /// 카메라 행렬들과 위치, 시간을 한 번에 업데이트 (프레임당 1회 호출)
        /// </summary>
        public void UpdateViewProjMatrices(in Matrix4x4f view, in Matrix4x4f proj, in Vertex3f cameraPos, float time)
        {
            Gl.BindBuffer(BufferTarget.UniformBuffer, _uboHandle);

            Matrix4x4f vp = proj * view;
            Matrix4x4f invVp = vp.Inversed();

            // cameraPos(xyz) + time(w)를 vec4 한 슬롯에 패킹
            Vertex4f cameraPosTime = new Vertex4f(cameraPos.x, cameraPos.y, cameraPos.z, time);

            unsafe
            {
                Gl.BufferSubData(BufferTarget.UniformBuffer, (IntPtr)OFFSET_VIEW, MATRIX_SIZE, view);
                Gl.BufferSubData(BufferTarget.UniformBuffer, (IntPtr)OFFSET_PROJ, MATRIX_SIZE, proj);
                Gl.BufferSubData(BufferTarget.UniformBuffer, (IntPtr)OFFSET_VP, MATRIX_SIZE, vp);
                Gl.BufferSubData(BufferTarget.UniformBuffer, (IntPtr)OFFSET_INV_VP, MATRIX_SIZE, invVp);
                Gl.BufferSubData(BufferTarget.UniformBuffer, (IntPtr)OFFSET_CAMERA_POS, VEC3_SIZE, cameraPosTime); // 16바이트 전체
            }

            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
        }

        public void Rebind()
        {
            Gl.BindBufferBase(BufferTarget.UniformBuffer, BINDING_POINT, _uboHandle);
        }

        public void Dispose()
        {
            if (_uboHandle != 0)
            {
                Gl.DeleteBuffers(_uboHandle);
                _uboHandle = 0;
            }
        }
    }
}