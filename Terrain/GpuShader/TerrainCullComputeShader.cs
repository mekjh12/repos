using Common;
using OpenGL;
using System;

namespace Terrain
{
    public class TerrainCullComputeShader : ShaderProgramBase, IComputeShader
    {
        private const string COMP = @"\Terrain\GpuShader\cull_mid_terrain.comp";

        private int _locActiveCount = -1;
        private int _locViewProj = -1;
        private int _locView = -1;
        private int _locUseHiZ = -1;
        private int[] _locFrustumPlanes = new int[6];
        private int _locHiZMipCount = -1;
        private int _locHiZScreenSize = -1;
        private int _locDepthRange = -1;
        private int _locHizCullMode = -1;

        // uHiZMaps[16] 유니폼 로케이션 배열
        private int[] _locHiZMaps = new int[16];

        public TerrainCullComputeShader(string projectPath) : base()
        {
            _name = GetType().Name;
            ComputeFileName = projectPath + COMP;
            InitCompileShader();
        }

        protected override void BindAttributes() { }

        protected override void GetAllUniformLocations()
        {
            _locActiveCount = GetUniformLocation("uActiveCount");
            _locViewProj = GetUniformLocation("uViewProj");
            _locView = GetUniformLocation("uView");
            _locUseHiZ = GetUniformLocation("uUseHiZ");
            _locHiZMipCount = GetUniformLocation("uHiZMipCount");
            _locHiZScreenSize = GetUniformLocation("uHiZScreenSize");
            _locUseHiZ = GetUniformLocation("uUseHiZ");
            _locDepthRange = GetUniformLocation("uDepthRange");

            _locHizCullMode = GetUniformLocation("uHizCullMode");

            for (int i = 0; i < 6; i++)
                _locFrustumPlanes[i] = GetUniformLocation($"uFrustumPlanes[{i}]");

            // uHiZMaps 샘플러 배열 유니폼 로케이션 캐싱
            for (int i = 0; i < 16; i++)
                _locHiZMaps[i] = GetUniformLocation($"uHiZMaps[{i}]");
        }

        public void LoadHizCullMode(int mode) => Gl.Uniform1(_locHizCullMode, mode);

        public void LoadDepthRange(float range) => Gl.Uniform1(_locDepthRange, range);

        public void LoadHiZScreenSize(float w, float h)
            => Gl.Uniform2f(_locHiZScreenSize, 1, new Vertex2f(w, h));

        public void LoadHiZMipCount(int count)
            => Gl.Uniform1(_locHiZMipCount, count);

        public void LoadActiveCount(int count)
            => Gl.Uniform1(_locActiveCount, count);

        public void LoadFrustumPlanes(Plane[] planes)
        {
            if (planes.Length != 6)
                throw new ArgumentException("프러스텀 평면은 반드시 6개여야 합니다.", nameof(planes));
            for (int i = 0; i < 6; i++)
                Gl.Uniform4f(_locFrustumPlanes[i], 1, planes[i].Vertex4f);
        }

        /// <summary>
        /// 평면 6개를 직접 넘긴다 (xyz = 안쪽을 향한 법선, w = 오프셋). 섀도맵 캐스케이드 컬링용.
        /// </summary>
        public void LoadFrustumPlanes(Vertex4f[] planes)
        {
            if (planes == null || planes.Length < 6)
                throw new ArgumentException("평면은 6개 이상이어야 합니다.", nameof(planes));
            for (int i = 0; i < 6; i++)
                Gl.Uniform4f(_locFrustumPlanes[i], 1, planes[i]);
        }

        public void LoadViewProj(Matrix4x4f m)
            => Gl.UniformMatrix4f(_locViewProj, 1, false, m);

        public void LoadView(Matrix4x4f m)
            => Gl.UniformMatrix4f(_locView, 1, false, m);

        public void LoadUseHiZ(bool use)
            => Gl.Uniform1(_locUseHiZ, use ? 1 : 0);

        /// <summary>
        /// HiZ 밉맵 텍스처 단위들(TextureUnits)을 uHiZMaps[16] 유니폼 배열에 바인딩합니다.
        /// </summary>
        public void LoadHiZMaps(TextureUnit[] units)
        {
            if (units == null || units.Length == 0) return;

            int count = Math.Min(units.Length, 16);
            for (int i = 0; i < count; i++)
            {
                int slot = (int)units[i] - (int)TextureUnit.Texture0;
                Gl.Uniform1(_locHiZMaps[i], slot);
            }
        }

        /// <summary>
        /// 시작 TextureUnit 기반 연속 바인딩 헬퍼 (예: Texture0부터 count개)
        /// </summary>
        public void LoadHiZMaps(TextureUnit startUnit, int count)
        {
            int baseSlot = (int)startUnit - (int)TextureUnit.Texture0;
            int total = Math.Min(count, 16);
            for (int i = 0; i < total; i++)
            {
                Gl.Uniform1(_locHiZMaps[i], baseSlot + i);
            }
        }
    }
}