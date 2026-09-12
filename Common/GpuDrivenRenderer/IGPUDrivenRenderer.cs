using OpenGL;
using System;

namespace Common
{
    public interface IGPUDrivenRenderer : IDisposable
    {
        void Upload();
        void Dispatch();
        void Draw(uint cameraUbo);
        void ResetPerFrameBuffers();
    }
}
