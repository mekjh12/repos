using Common;
using OpenGL;

namespace Occlusion
{
    /// <summary>
    /// HiZ 컬링 특화 기반 클래스
    /// HierarchyZBuffer 참조와 HZB 텍스처 바인딩을 담당
    /// 
    /// 하위 클래스의 예:
    ///   TerrainGpuCuller    : 지형 타일 49개
    ///   InstanceGpuCuller   : 인스턴싱 오브젝트
    ///   PhysicsGpuCuller    : 물리 오브젝트
    /// </summary>
    public abstract class GpuHiZCullerBase : GpuIndirectDrawBase
    {
        // HiZ 전용 리소스
        protected HierarchyZBuffer _hiZBuffer;

        protected GpuHiZCullerBase(HierarchyZBuffer hiZBuffer)
        {
            _hiZBuffer = hiZBuffer;
        }

        /// <summary>
        /// HZB 레벨별 텍스처를 Compute Shader에 바인딩
        /// BindComputeShader() 내부에서 호출
        /// </summary>
        protected void BindHiZTextures()
        {
            for (int i = 0; i < _hiZBuffer.Levels; i++)
            {
                Gl.ActiveTexture(TextureUnit.Texture0 + i);
                Gl.BindTexture(TextureTarget.Texture2d, _hiZBuffer.HiZTexture[i]);
            }
        }

        public override void Dispose()
        {
            base.Dispose();
            // HiZ 전용 추가 해제가 필요하면 여기에
        }
    }
}