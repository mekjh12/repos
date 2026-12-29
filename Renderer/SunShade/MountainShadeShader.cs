using Common;
using OpenGL;

namespace Renderer
{
    /// <summary>
    /// 해가 산에 가리는 높이를 구하는 컴퓨트 셰이더 (`mountainShade.comp`).
    /// - 한 번 부를 때마다 보는 거리가 두 배가 된다. 차례는 `SunShadeRenderer` 가 정한다
    /// </summary>
    internal sealed class MountainShadeShader : ShaderProgramBase
    {
        private const string COMPUTE_FILE = @"\Renderer\SunShade\mountainShade.comp";   // 컴퓨트 셰이더 (프로젝트 폴더 기준)
        private const int LOCAL_SIZE = 8;       // mountainShade.comp 의 local_size 와 같은 값

        private int _locSource;         // uSource 위치
        private int _locIsFirst;        // uIsFirst 위치
        private int _locMove;           // uMove 위치
        private int _locDrop;           // uDrop 위치
        private int _locReach;          // uReach 위치

        public MountainShadeShader(string projectPath) : base()
        {
            _name = nameof(MountainShadeShader);
            ComputeFileName = projectPath + COMPUTE_FILE;
            InitCompileShader();
        }

        /// <summary>한 번 겹친다. `Bind` 한 뒤에 부른다.</summary>
        /// <param name="source">읽을 텍스처. 첫 번째는 땅의 높이, 그다음은 앞에서 구한 것</param>
        /// <param name="target">쓸 텍스처 (RG32F)</param>
        /// <param name="size">지도 한 변의 텍셀 수</param>
        /// <param name="isFirst">첫 번째인가</param>
        /// <param name="move">해 쪽으로 가는 거리 (지도 한 변의 비율)</param>
        /// <param name="drop">그만큼 가는 동안 햇빛이 올라가는 높이 (m)</param>
        /// <param name="reach">해 쪽으로 가는 거리 (m)</param>
        public void Dispatch(uint source, uint target, int size, bool isFirst, Vertex2f move, float drop, float reach)
        {
            LoadUniform1i(_locSource, 0);
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, source);
            LoadUniform1i(_locIsFirst, isFirst ? 1 : 0);
            LoadUniform2f(_locMove, move);
            LoadUniform1f(_locDrop, drop);
            LoadUniform1f(_locReach, reach);

            Gl.BindImageTexture(0, target, 0, false, 0, BufferAccess.WriteOnly, InternalFormat.Rg32f);
            uint groups = (uint)(size / LOCAL_SIZE);
            Gl.DispatchCompute(groups, groups, 1);
        }

        protected override void BindAttributes()
        {
        }

        protected override void GetAllUniformLocations()
        {
            _locSource = GetUniformLocation("uSource");
            _locIsFirst = GetUniformLocation("uIsFirst");
            _locMove = GetUniformLocation("uMove");
            _locDrop = GetUniformLocation("uDrop");
            _locReach = GetUniformLocation("uReach");
        }
    }
}
