using Common;
using System;

namespace Terrain
{
    public class TestGpuDriven :
        GPUDrivenRendererBase<TerrainGPUCuller.AABB, TerrainCullComputeShader, TerrainRenderShader>
    {
        public TestGpuDriven(TerrainCullComputeShader computeShader, TerrainRenderShader renderShader) : 
            base(computeShader, renderShader)
        {
            InitBuffers();
        }

        protected override void InitBuffers()
        {

        }

        public override void Dispatch()
        {
            throw new NotImplementedException();
        }

        public override void Dispose()
        {
            throw new NotImplementedException();
        }

        public override void Draw()
        {
            throw new NotImplementedException();
        }

        public override void ResetPerFrameBuffers()
        {
            throw new NotImplementedException();
        }

        public override void Upload()
        {
            throw new NotImplementedException();
        }

        protected override void CreateDrawCmdBuffer(ref uint bufferId)
        {
            throw new NotImplementedException();
        }

    }
}
