using Common;
using OpenGL;
using System;

namespace Terrain
{
    public class TerrainCullComputeShader : ShaderProgramBase, IComputeShader
    {
        private const string COMP = @"\Terrain\GpuShader\terrain_cull.comp";

        private int _locActiveCount = -1;
        private int[] _locFrustumPlanes = new int[6];

        public TerrainCullComputeShader(string projectPath) : base()
        {
            _name = GetType().Name;
            ComputeFileName = projectPath + COMP;
            InitCompileShader();
        }

        protected override void BindAttributes() { }  // Compute는 애트리뷰트 불필요

        protected override void GetAllUniformLocations()
        {
            _locActiveCount = GetUniformLocation("uActiveCount");
            for (int i = 0; i < 6; i++)
                _locFrustumPlanes[i] = GetUniformLocation($"uFrustumPlanes[{i}]");
        }

        /// <summary>활성 AABB 개수 업로드</summary>
        public void LoadActiveCount(int count)
            => Gl.Uniform1(_locActiveCount, count);

        /// <summary>프러스텀 6평면 업로드</summary>
        public void LoadFrustumPlanes(Plane[] planes)
        {
            if (planes.Length != 6)
                throw new ArgumentException("프러스텀 평면은 반드시 6개여야 합니다.");
            for (int i = 0; i < 6; i++)
                Gl.Uniform4f(_locFrustumPlanes[i], 1, planes[i].Vertex4f);
        }
    }
}
