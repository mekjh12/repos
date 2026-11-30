using OpenGL;
using Common;
using System;
using System.Runtime.InteropServices;
using ZetaExt;
using Common.Abstractions;
namespace Camera3d
{
    /// <summary>
    /// 카메라 관련 행렬을 관리하는 UBO
    /// Binding Point: 0
    /// 포함: view, proj, vp, invVp, cameraPos
    ///
    /// 업로드는 GC 할당이 없다: 한 번만 잡아 둔 비관리 메모리(_cpu)에 값을 채운 뒤 포인터로 한 번에 올린다.
    /// (이전에는 구조체를 object 오버로드에 넘겨 프레임당 Matrix4x4f 박싱이 4번 일어났다.)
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

        // CPU 쪽 스테이징 버퍼 (BUFFER_SIZE 바이트, 생성 시 한 번만 할당)
        private IntPtr _cpu;

        public uint UboHandle => _uboHandle;

        public CameraUBO()
        {
            _cpu = Marshal.AllocHGlobal(BUFFER_SIZE);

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
            if (_cpu == IntPtr.Zero) return;   // Dispose 이후

            Matrix4x4f vp = proj * view;
            Matrix4x4f invVp = vp.Inversed();

            unsafe
            {
                byte* dst = (byte*)_cpu;
                *(Matrix4x4f*)(dst + OFFSET_VIEW) = view;
                *(Matrix4x4f*)(dst + OFFSET_PROJ) = proj;
                *(Matrix4x4f*)(dst + OFFSET_VP) = vp;
                *(Matrix4x4f*)(dst + OFFSET_INV_VP) = invVp;

                // cameraPos(xyz) + time(w)를 vec4 한 슬롯에 패킹
                *(Vertex4f*)(dst + OFFSET_CAMERA_POS) = new Vertex4f(cameraPos.x, cameraPos.y, cameraPos.z, time);
            }

            // 한 번에 업로드 (이전: 5번)
            Gl.BindBuffer(BufferTarget.UniformBuffer, _uboHandle);
            Gl.BufferSubData(BufferTarget.UniformBuffer, IntPtr.Zero, (uint)BUFFER_SIZE, _cpu);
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

            if (_cpu != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_cpu);
                _cpu = IntPtr.Zero;
            }
        }
    }
}