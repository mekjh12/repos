using Common;
using OpenGL;

namespace Terrain.Grass
{
    /// <summary>
    /// 풀잎 뎁스 프리패스 셰이더 래퍼.
    /// <para>
    /// 버텍스는 <c>grass.vert</c> 를 그대로 쓰고, 프래그먼트는 <c>grass_depth.frag</c> (색 출력 없음).
    /// LOD·버킷 유니폼은 <see cref="GrassDrawShader"/> 와 같은 이름이므로
    /// <see cref="GrassDrawShader.LoadLod"/>, <see cref="GrassDrawShader.LoadGroup"/> 을
    /// 이 셰이더가 바인딩된 상태에서도 그대로 호출할 수 있도록 같은 위치를 받는다.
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

        /// <summary>버킷당 용량. 넘친 인스턴스를 버리는 데 쓴다.</summary>
        public void LoadMaxPerLod(uint maxPerLod)
        {
            if (_locMaxPerLod >= 0) Gl.Uniform1ui(_locMaxPerLod, 1, maxPerLod);
        }

        /// <summary>이번 드로우의 LOD 버킷 : 구역 시작 레코드와 마디 수.</summary>
        public void LoadLod(uint bladeBase, int segs)
        {
            if (_locBladeBase >= 0) Gl.Uniform1ui(_locBladeBase, 1, bladeBase);
            LoadUniform1i(_locSegs, segs);
        }

        /// <summary>묶음 크기와 버킷 번호.</summary>
        public void LoadGroup(uint group, int bucket)
        {
            if (_locGroup >= 0) Gl.Uniform1ui(_locGroup, 1, group);
            LoadUniform1i(_locBucket, bucket);
        }
    }
}