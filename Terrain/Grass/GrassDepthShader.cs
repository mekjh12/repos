using Common;
using OpenGL;

namespace Terrain.Grass
{
    /// <summary>
    /// 풀잎 뎁스 프리패스 셰이더 래퍼.
    /// <para>
    /// 정점 셰이더는 본 패스와 같은 grass.vert 를 쓰고, 프래그먼트는 빈 셰이더다.
    /// grass.vert 의 <c>invariant gl_Position</c> 덕분에 두 프로그램의 깊이가 비트 단위로 같아
    /// 본 패스를 GL_EQUAL 로 그릴 수 있다.
    /// </para>
    /// <para>
    /// 본 패스와 같은 LOD 유니폼(구역 시작·마디 수)을 같은 값으로 올려야 깊이가 일치한다.
    /// </para>
    /// </summary>
    public class GrassDepthShader : ShaderProgramBase
    {
        private const string VERT = @"\Terrain\Grass\grass.vert";
        private const string FRAG = @"\Terrain\Grass\grass_depth.frag";

        private int _locMaxPerLod;
        private int _locBladeBase;
        private int _locSegs;
        private int _locGroup;
        private int _locBucket;

        public GrassDepthShader(string projectPath) : base()
        {
            _name = GetType().Name;
            VertFileName = projectPath + VERT;
            FragFileName = projectPath + FRAG;
            InitCompileShader();
        }

        protected override void BindAttributes() { }

        protected override void GetAllUniformLocations()
        {
            _locMaxPerLod = GetUniformLocation("uGrassMaxPerLod");
            _locBladeBase = GetUniformLocation("uGrassBladeBase");
            _locSegs = GetUniformLocation("uGrassSegs");
            _locGroup = GetUniformLocation("uGrassGroup");
            _locBucket = GetUniformLocation("uGrassBucket");
        }

        /// <summary>버킷당 용량 (본 패스와 같은 값).</summary>
        public void LoadMaxPerLod(uint maxPerLod)
        {
            if (_locMaxPerLod >= 0) Gl.Uniform1ui(_locMaxPerLod, 1, maxPerLod);
        }

        /// <summary>이번 드로우의 LOD 버킷 (본 패스와 같은 값).</summary>
        public void LoadLod(uint bladeBase, int segs)
        {
            if (_locBladeBase >= 0) Gl.Uniform1ui(_locBladeBase, 1, bladeBase);
            LoadUniform1i(_locSegs, segs);
        }

        /// <summary>
        /// 이번 드로우의 묶음 크기와 버킷 번호. 정점 셰이더가 풀잎 번호를 계산하고
        /// 버킷 풀잎 수(grassBladeCount[bucket])와 비교해 마지막 묶음의 빈자리를 버린다.
        /// </summary>
        public void LoadGroup(uint group, int bucket)
        {
            if (_locGroup >= 0) Gl.Uniform1ui(_locGroup, 1, group);
            LoadUniform1i(_locBucket, bucket);
        }
    }
}