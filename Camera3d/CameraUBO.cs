using OpenGL;
using Common;
using System;
using System.Runtime.InteropServices;
using Common.Abstractions;
using ZetaExt;

namespace Camera3d
{
    /// <summary>
    /// 카메라 관련 행렬을 관리하는 UBO
    /// Binding Point: UboBindings.Camera
    /// 포함: view, proj, vp, invVp, cameraPos(xyz) + time(w)
    ///
    /// 업로드는 GC 할당이 없다: 블록 구조체를 스택에 채운 뒤 포인터로 한 번에 올린다.
    /// </summary>
    public sealed class CameraUBO : IDisposable
    {
        private const int BINDING_POINT = UboBindings.Camera;

        // 셰이더의 std140 블록과 같은 순서 (mat4 4개 + vec4 1개 = 272바이트)
        [StructLayout(LayoutKind.Sequential)]
        private struct CameraBlock
        {
            public Matrix4x4f View;
            public Matrix4x4f Proj;
            public Matrix4x4f ViewProj;
            public Matrix4x4f InvViewProj;
            public Vertex4f CameraPosTime;
        }

        private uint _uboHandle;

        public uint UboHandle => _uboHandle;

        public unsafe CameraUBO()
        {
            _uboHandle = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.UniformBuffer, _uboHandle);
            Gl.BufferData(BufferTarget.UniformBuffer, (uint)sizeof(CameraBlock), IntPtr.Zero, BufferUsage.DynamicDraw);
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
        public unsafe void UpdateViewProjMatrices(in Matrix4x4f view, in Matrix4x4f proj, in Vertex3f cameraPos, float time)
        {
            if (_uboHandle == 0) return;   // Dispose 이후

            CameraBlock block;
            block.View = view;
            block.Proj = proj;
            block.ViewProj = proj * view;
            block.InvViewProj = block.ViewProj.Inversed();
            block.CameraPosTime = new Vertex4f(cameraPos.x, cameraPos.y, cameraPos.z, time);

            Gl.BindBuffer(BufferTarget.UniformBuffer, _uboHandle);
            Gl.BufferSubData(BufferTarget.UniformBuffer, IntPtr.Zero, (uint)sizeof(CameraBlock), (IntPtr)(&block));
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
        }

        public void Rebind()
        {
            Gl.BindBufferBase(BufferTarget.UniformBuffer, BINDING_POINT, _uboHandle);
        }

        public void Dispose()
        {
            if (_uboHandle == 0) return;
            Gl.DeleteBuffers(_uboHandle);
            _uboHandle = 0;
        }
    }
}