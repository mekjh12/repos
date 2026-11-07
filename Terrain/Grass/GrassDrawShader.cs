using Common;
using OpenGL;

namespace Terrain.Grass
{
    /// <summary>
    /// 풀잎 드로우 셰이더 래퍼.
    /// 정점 버퍼 없이 gl_VertexID / gl_InstanceID 로 그린다 (인덱스 버퍼만 사용).
    /// 블레이드 속성은 컴퓨트가 SSBO(binding 13)에 넣어 둔 것을 읽는다.
    /// <para>
    /// LOD 버킷마다 한 번씩 드로우하며, 드로우 직전에 <see cref="LoadLod"/> 로
    /// 그 버킷의 구역 시작과 마디 수를 올린다.
    /// </para>
    /// </summary>
    public class GrassDrawShader : ShaderProgramBase
    {
        private const string VERT = @"\Terrain\Grass\grass.vert";
        private const string FRAG = @"\Terrain\Grass\grass.frag";

        private int _locMaxPerLod;
        private int _locBladeBase;
        private int _locSegs;
        private int _locGroup;
        private int _locBucket;
        private int _locDebugLod;

        // P6 셰이딩
        private int _locMidColor;
        private int _locTipColor;
        private int _locDryColor;
        private int _locAO;
        private int _locInherit;
        private int _locDryAmount;
        private int _locTranslucency;

        // V1 조명 맞추기
        private int _locNormalUp;

        public GrassDrawShader(string projectPath) : base()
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
            _locDebugLod = GetUniformLocation("uGrassDebugLod");

            _locMidColor = GetUniformLocation("uGrassMidColor");
            _locTipColor = GetUniformLocation("uGrassTipColor");
            _locDryColor = GetUniformLocation("uGrassDryColor");
            _locAO = GetUniformLocation("uGrassAO");
            _locInherit = GetUniformLocation("uGrassInherit");
            _locDryAmount = GetUniformLocation("uGrassDryAmount");
            _locTranslucency = GetUniformLocation("uGrassTranslucency");

            _locNormalUp = GetUniformLocation("uGrassNormalUp");
        }

        /// <summary>
        /// V1 : 풀잎 법선을 위쪽으로 섞는 비율 (프레임당 1회).
        /// 0 = 풀잎 법선 그대로, 1 = 완전히 위쪽. 뿌리 쪽은 이 값 그대로, 끝은 70% 만 적용된다.
        /// </summary>
        public void LoadNormalUp(float normalUp)
            => LoadUniform1f(_locNormalUp, normalUp);

        /// <summary>
        /// 풀잎 색·셰이딩 (프레임당 1회).
        /// </summary>
        /// <param name="midColor">몸통 색 (선형)</param>
        /// <param name="tipColor">끝 색</param>
        /// <param name="dryColor">마른 풀 색</param>
        /// <param name="ao">뿌리 AO 강도 (0 = 끔)</param>
        /// <param name="inherit">뿌리 지면색 상속 (0 = 끔)</param>
        /// <param name="dryAmount">마른 풀 비중 (0 = 전부 싱싱)</param>
        /// <param name="translucency">투과 세기 (0 = 역광 발광 끔)</param>
        public void LoadShading(Vertex3f midColor, Vertex3f tipColor, Vertex3f dryColor,
                                float ao, float inherit, float dryAmount, float translucency)
        {
            if (_locMidColor >= 0) Gl.Uniform3f(_locMidColor, 1, midColor);
            if (_locTipColor >= 0) Gl.Uniform3f(_locTipColor, 1, tipColor);
            if (_locDryColor >= 0) Gl.Uniform3f(_locDryColor, 1, dryColor);
            LoadUniform1f(_locAO, ao);
            LoadUniform1f(_locInherit, inherit);
            LoadUniform1f(_locDryAmount, dryAmount);
            LoadUniform1f(_locTranslucency, translucency);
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

        /// <summary>LOD 디버그 색 (초록 마디5 / 노랑 마디3 / 빨강 삼각형1).</summary>
        public void LoadDebugLod(bool enable)
            => LoadUniform1i(_locDebugLod, enable ? 1 : 0);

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