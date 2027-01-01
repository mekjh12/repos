using Common;
using OpenGL;
using System.IO;
using Structures;

namespace Landscape
{
    /// <summary>
    /// # 비친 풍경 찾기 셰이더 (WaterReflectShader)
    /// 가까운 수면은 `River.vert` + `WaterReflect.frag`, 먼 물은 `FarWater.vert` + `FarWaterReflect.frag`. 찾는 식은 `inc_water_trace.glsl` 하나이다
    ///
    /// - 카메라, 조명, 대기는 디퍼드가 올린 UBO 를 그대로 읽는다
    /// </summary>
    public sealed class WaterReflectShader : ShaderProgramBase
    {
        private const string FOLDER = @"Landscape\Shader";       // 셰이더 폴더 (프로젝트 폴더 기준)
        private const int DEPTH_UNIT = 0;           // G-버퍼 깊이의 텍스처 유닛
        private const int SCENE_UNIT = 1;           // 베낀 화면의 텍스처 유닛
        private const int NORMAL_UNIT = 2;          // G-버퍼 법선의 텍스처 유닛
        private const int SKY_UNIT = 3;             // 하늘 LUT 의 텍스처 유닛
        private const int PREVIOUS_CLOUD_UNIT = 4;  // 사라지는 구름 지도의 텍스처 유닛
        private const int CURRENT_CLOUD_UNIT = 5;   // 나타나는 구름 지도의 텍스처 유닛

        private int _locDepth;                      // gDepth 위치
        private int _locScene;                      // uScene 위치
        private int _locNormal;                     // gNormal 위치
        private int _locSky;                        // uSkyLut 위치
        private int _locScreenSize;                 // uScreenSize 위치
        private int _locZoneEye;                    // uZoneEye 위치
        private int _locPreviousCloud;              // uCloudMapPrev 위치
        private int _locCurrentCloud;               // uCloudMapCur 위치
        private int _locCloudBlend;                 // uCloudBlend 위치
        private int _locPreviousOffset;             // uCloudOffsetPrev 위치
        private int _locCurrentOffset;              // uCloudOffsetCur 위치
        private int _locCloudHeight;                // uCloudHeight 위치

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        /// <param name="isFar">먼 물인가. 아니면 가까운 수면이다</param>
        public WaterReflectShader(string projectPath, bool isFar)
        {
            _name = nameof(WaterReflectShader) + (isFar ? "Far" : "");
            _vertFilename = Path.Combine(projectPath, FOLDER, isFar ? "FarWater.vert" : "River.vert");
            _fragFilename = Path.Combine(projectPath, FOLDER, isFar ? "FarWaterReflect.frag" : "WaterReflect.frag");

            InitCompileShader();
        }

        /// <summary>프레임마다 한 번 올리는 것. `Bind` 한 뒤에 부른다.</summary>
        /// <param name="normal">G-버퍼의 법선</param>
        /// <param name="depth">G-버퍼의 선형 깊이</param>
        /// <param name="scene">물을 그리기 전의 화면</param>
        /// <param name="skyLut">하늘 LUT (`SkyLutShader.LutTexture`)</param>
        /// <param name="cloud">이번 프레임의 구름</param>
        /// <param name="width">전체 화면의 너비 (픽셀)</param>
        /// <param name="height">전체 화면의 높이 (픽셀)</param>
        public void LoadFrame(uint normal, uint depth, uint scene, uint skyLut, in CloudView cloud, int width, int height)
        {
            LoadTexture(_locDepth, DEPTH_UNIT, depth);
            LoadTexture(_locScene, SCENE_UNIT, scene);
            LoadTexture(_locNormal, NORMAL_UNIT, normal);
            LoadTexture(_locSky, SKY_UNIT, skyLut);
            LoadTexture(_locPreviousCloud, PREVIOUS_CLOUD_UNIT, cloud.PreviousMap);
            LoadTexture(_locCurrentCloud, CURRENT_CLOUD_UNIT, cloud.CurrentMap);
            Gl.ActiveTexture(TextureUnit.Texture0);
            LoadUniform1f(_locCloudBlend, cloud.Blend);
            LoadUniform3f(_locPreviousOffset, cloud.PreviousOffset);
            LoadUniform3f(_locCurrentOffset, cloud.CurrentOffset);
            LoadUniform1f(_locCloudHeight, cloud.Height);
            LoadUniform2f(_locScreenSize, new Vertex2f(width, height));
        }

        /// <summary>그릴 존: 존 원점 기준 카메라 자리. 먼 물은 쓰지 않는다</summary>
        public void LoadZone(float eyeX, float eyeY)
        {
            LoadUniform2f(_locZoneEye, new Vertex2f(eyeX, eyeY));
        }

        protected override void BindAttributes()
        {
            BindAttribute(0, "aPosition");
            BindAttribute(1, "aFlow");
        }

        protected override void GetAllUniformLocations()
        {
            _locDepth = GetUniformLocation("gDepth");
            _locScene = GetUniformLocation("uScene");
            _locNormal = GetUniformLocation("gNormal");
            _locSky = GetUniformLocation("uSkyLut");
            _locScreenSize = GetUniformLocation("uScreenSize");
            _locZoneEye = GetUniformLocation("uZoneEye");
            _locPreviousCloud = GetUniformLocation("uCloudMapPrev");
            _locCurrentCloud = GetUniformLocation("uCloudMapCur");
            _locCloudBlend = GetUniformLocation("uCloudBlend");
            _locPreviousOffset = GetUniformLocation("uCloudOffsetPrev");
            _locCurrentOffset = GetUniformLocation("uCloudOffsetCur");
            _locCloudHeight = GetUniformLocation("uCloudHeight");
        }

        private void LoadTexture(int location, int unit, uint texture)
        {
            if (!IsValidLocation(location)) return;
            LoadUniform1i(location, unit);
            Gl.ActiveTexture(TextureUnit.Texture0 + unit);
            Gl.BindTexture(TextureTarget.Texture2d, texture);
        }
    }
}
