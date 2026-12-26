using System.Xml.Linq;

namespace Terrain.Plant
{
    /// <summary>
    /// # 포기 그리기 셰이더 (PlantDrawShader)
    /// `plant.vert`, `plant.frag`. 고른 포기를 G-버퍼에 그린다. 올릴 값은 `PlantPoseShader` 에 있다
    /// </summary>
    public sealed class PlantDrawShader : PlantPoseShader
    {
        private const string VERTEX_FILE = @"\Terrain\Plant\plant.vert";        // 정점 셰이더 (프로젝트 폴더 기준)
        private const string FRAGMENT_FILE = @"\Terrain\Plant\plant.frag";      // 픽셀 셰이더 (프로젝트 폴더 기준)

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        public PlantDrawShader(string projectPath)
        {
            _name = nameof(PlantDrawShader);
            VertFileName = projectPath + VERTEX_FILE;
            FragFileName = projectPath + FRAGMENT_FILE;

            InitCompileShader();
        }
    }
}