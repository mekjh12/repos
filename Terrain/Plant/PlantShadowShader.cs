using OpenGL;

namespace Terrain.Plant
{
    /// <summary>
    /// # 포기 그림자 셰이더 (PlantShadowShader)
    /// `plant_shadow.vert`, `plant_shadow.frag`. 화면에 그린 포기를 섀도맵에 그린다
    /// </summary>
    public sealed class PlantShadowShader : PlantPoseShader
    {
        private const string VERTEX_FILE = @"\Terrain\Plant\plant_shadow.vert";        // 정점 셰이더 (프로젝트 폴더 기준)
        private const string FRAGMENT_FILE = @"\Terrain\Plant\plant_shadow.frag";      // 픽셀 셰이더 (프로젝트 폴더 기준)

        private int _locLightViewProj;              // uLightViewProj 위치

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        public PlantShadowShader(string projectPath)
        {
            _name = nameof(PlantShadowShader);
            VertFileName = projectPath + VERTEX_FILE;
            FragFileName = projectPath + FRAGMENT_FILE;

            InitCompileShader();
        }

        /// <summary>그림자를 그릴 광원</summary>
        /// <param name="lightViewProj">광원의 투영 x 뷰 행렬</param>
        public void LoadLight(Matrix4x4f lightViewProj) => LoadUniformMatrix4(_locLightViewProj, lightViewProj);

        protected override void GetAllUniformLocations()
        {
            base.GetAllUniformLocations();
            _locLightViewProj = GetUniformLocation("uLightViewProj");
        }
    }
}