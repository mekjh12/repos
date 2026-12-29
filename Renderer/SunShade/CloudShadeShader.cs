using Common;
using OpenGL;

namespace Renderer
{
    /// <summary>
    /// 구름을 뚫고 나온 햇빛을 굽는 컴퓨트 셰이더 (`cloudShade.comp`).
    /// - 구름의 밀도는 하늘의 구름과 같은 식(`inc_cloud.glsl`)과 같은 값(CloudBlock)을 쓴다
    /// </summary>
    internal sealed class CloudShadeShader : ShaderProgramBase
    {
        private const string COMPUTE_FILE = @"\Renderer\SunShade\cloudShade.comp";      // 컴퓨트 셰이더 (프로젝트 폴더 기준)
        private const int LOCAL_SIZE = 8;       // cloudShade.comp 의 local_size 와 같은 값

        private int _locNoise;          // uLowFreqNoise 위치
        private int _locTime;           // uTime 위치
        private int _locSunDir;         // uSunDir 위치
        private int _locBottom;         // uCloudBottom 위치
        private int _locTop;            // uCloudTop 위치

        public CloudShadeShader(string projectPath) : base()
        {
            _name = nameof(CloudShadeShader);
            ComputeFileName = projectPath + COMPUTE_FILE;
            InitCompileShader();
        }

        /// <summary>한 장을 굽는다. `Bind` 하고 구름 UBO 를 묶은 뒤에 부른다.</summary>
        /// <param name="noise">구름의 저주파 노이즈 (3D 텍스처)</param>
        /// <param name="target">쓸 텍스처 (R8)</param>
        /// <param name="size">지도 한 변의 텍셀 수</param>
        /// <param name="sunDir">표면에서 태양으로 가는 방향 (정규화)</param>
        /// <param name="bottom">구름층 하단 고도 (m)</param>
        /// <param name="top">구름층 상단 고도 (m)</param>
        public void Dispatch(uint noise, uint target, int size, Vertex3f sunDir, float bottom, float top)
        {
            LoadUniform1i(_locNoise, 0);
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture3d, noise);
            LoadUniform1f(_locTime, 0.0f);      // 바람은 읽는 자리를 옮겨 맞춘다
            LoadUniform3f(_locSunDir, sunDir);
            LoadUniform1f(_locBottom, bottom);
            LoadUniform1f(_locTop, top);

            Gl.BindImageTexture(0, target, 0, false, 0, BufferAccess.WriteOnly, InternalFormat.R8);
            uint groups = (uint)(size / LOCAL_SIZE);
            Gl.DispatchCompute(groups, groups, 1);
            Gl.BindTexture(TextureTarget.Texture3d, 0);
        }

        protected override void BindAttributes()
        {
        }

        protected override void GetAllUniformLocations()
        {
            _locNoise = GetUniformLocation("uLowFreqNoise");
            _locTime = GetUniformLocation("uTime");
            _locSunDir = GetUniformLocation("uSunDir");
            _locBottom = GetUniformLocation("uCloudBottom");
            _locTop = GetUniformLocation("uCloudTop");
        }
    }
}
