using Common;
using OpenGL;
using System.IO;
using Structures;

namespace Landscape
{
    /// <summary>
    /// # 강의 수면 셰이더 (RiverShader)
    /// `River.vert`, `River.frag`. 디퍼드로 그린 화면 위에 존마다 한 번씩 그린다
    ///
    /// - 카메라, 조명, 대기는 디퍼드가 올린 UBO 를 그대로 읽는다
    /// - 물의 색은 `inc_water.glsl`, 물결과 거품의 세기, 젖은 모래의 높이는 `River.frag` 의 유니폼 기본값이다
    /// </summary>
    public sealed class RiverShader : ShaderProgramBase
    {
        private const string VERTEX_FILE = @"Landscape\Shader\River.vert";        // 버텍스 셰이더 (프로젝트 폴더 기준)
        private const string FRAGMENT_FILE = @"Landscape\Shader\River.frag";      // 프래그먼트 셰이더 (프로젝트 폴더 기준)
        private const int DEPTH_UNIT = 0;           // G-버퍼 깊이의 텍스처 유닛
        private const int SCENE_UNIT = 1;           // 베낀 화면의 텍스처 유닛
        private const int RIPPLE_UNIT = 2;          // 잔물결의 텍스처 유닛
        private const int SKY_UNIT = 3;             // 하늘 LUT 의 텍스처 유닛
        private const int AIR_UNIT = 4;             // 공기의 색 표의 텍스처 유닛
        private const int REFLECT_UNIT = 5;         // 비친 풍경의 텍스처 유닛

        private int _locDepth;                      // gDepth 위치
        private int _locScene;                      // uScene 위치
        private int _locRipple;                     // uRipple 위치
        private int _locSky;                        // uSkyLut 위치
        private int _locAir;                        // uAirLut 위치
        private int _locReflect;                    // uReflect 위치
        private int _locIsReflected;                // uIsReflected 위치
        private int _locScreenSize;                 // uScreenSize 위치
        private int _locTime;                       // uTime 위치
        private int _locDrift;                      // uDrift 위치
        private int _locZoneEye;                    // uZoneEye 위치
        private int _locZoneBlend;                  // uZoneBlend 위치
        private int _locGroundWindow;               // uGroundWindow 위치
        private int _locGroundPreviousWindow;       // uGroundPreviousWindow 위치
        private int _locGroundBlend;                // uGroundBlend 위치
        private int _locHullCount;                  // uHullCount 위치
        private int[] _locHullPlaces;               // uHullPlace 의 칸마다의 위치
        private int[] _locHullShapes;               // uHullShape 의 칸마다의 위치

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        public RiverShader(string projectPath)
        {
            _name = nameof(RiverShader);
            _vertFilename = Path.Combine(projectPath, VERTEX_FILE);
            _fragFilename = Path.Combine(projectPath, FRAGMENT_FILE);

            InitCompileShader();
        }

        /// <summary>읽을 텍스처를 붙인다. `Bind` 한 뒤에 부른다.</summary>
        /// <param name="depth">G-버퍼의 선형 깊이</param>
        /// <param name="scene">물을 그리기 전의 화면</param>
        /// <param name="ripple">잔물결과 거품의 무늬 (`RiverRipple`)</param>
        /// <param name="skyLut">하늘 LUT (`SkyLutShader.LutTexture`)</param>
        /// <param name="airLut">공기의 색 표 (`SkyLutShader.AirTexture`)</param>
        /// <param name="reflection">비친 풍경. 0 이면 하늘만 비춘다</param>
        public void LoadTextures(uint depth, uint scene, uint ripple, uint skyLut, uint airLut, uint reflection)
        {
            LoadTexture(_locDepth, DEPTH_UNIT, depth);
            LoadTexture(_locScene, SCENE_UNIT, scene);
            LoadTexture(_locRipple, RIPPLE_UNIT, ripple);
            LoadTexture(_locSky, SKY_UNIT, skyLut);
            LoadTexture(_locAir, AIR_UNIT, airLut);
            LoadTexture(_locReflect, REFLECT_UNIT, reflection);
            LoadUniformBool(_locIsReflected, reflection != 0);
            Gl.ActiveTexture(TextureUnit.Texture0);
        }

        /// <summary>프레임마다 한 번 올리는 값</summary>
        /// <param name="ground">화면에 그려지는 땅. 창의 가장자리에서 수면이 사라진다</param>
        /// <param name="eye">카메라 위치 (월드)</param>
        /// <param name="width">화면 너비 (픽셀)</param>
        /// <param name="height">화면 높이 (픽셀)</param>
        /// <param name="time">시계 (초)</param>
        /// <param name="drift">바람이 잔물결을 민 정도 (무늬 한 장이 1)</param>
        public void LoadFrame(StructureGround ground, Vertex3f eye, int width, int height, float time, Vertex2f drift)
        {
            LoadUniform2f(_locScreenSize, new Vertex2f(width, height));
            LoadUniform1f(_locTime, time);
            LoadUniform2f(_locDrift, drift);
            LoadUniform4f(_locGroundWindow, ground.Window);
            LoadUniform4f(_locGroundPreviousWindow, ground.PreviousWindow);
            LoadUniform4f(_locGroundBlend, new Vertex4f(ground.Lerp, ground.BlendWidth, eye.x, eye.y));
        }

        /// <summary>그릴 존: 존 원점 기준 카메라 자리와 로딩 페이드</summary>
        public void LoadZone(float eyeX, float eyeY, float blend)
        {
            LoadUniform2f(_locZoneEye, new Vertex2f(eyeX, eyeY));
            LoadUniform1f(_locZoneBlend, blend);
        }

        /// <summary>물을 그리지 않을 배의 속. `Bind` 한 뒤에 부른다.</summary>
        /// <param name="hulls">이번 프레임의 배</param>
        /// <param name="eye">카메라 위치 (월드)</param>
        public void LoadHulls(RiverHulls hulls, Vertex3f eye) => hulls.Load(eye, _locHullCount, _locHullPlaces, _locHullShapes);

        protected override void BindAttributes()
        {
            BindAttribute(0, "aPosition");
            BindAttribute(1, "aFlow");
            BindAttribute(2, "aRapid");
        }

        protected override void GetAllUniformLocations()
        {
            _locDepth = GetUniformLocation("gDepth");
            _locScene = GetUniformLocation("uScene");
            _locRipple = GetUniformLocation("uRipple");
            _locSky = GetUniformLocation("uSkyLut");
            _locAir = GetUniformLocation("uAirLut");
            _locReflect = GetUniformLocation("uReflect");
            _locIsReflected = GetUniformLocation("uIsReflected");
            _locScreenSize = GetUniformLocation("uScreenSize");
            _locTime = GetUniformLocation("uTime");
            _locDrift = GetUniformLocation("uDrift");
            _locZoneEye = GetUniformLocation("uZoneEye");
            _locZoneBlend = GetUniformLocation("uZoneBlend");
            _locGroundWindow = GetUniformLocation("uGroundWindow");
            _locGroundPreviousWindow = GetUniformLocation("uGroundPreviousWindow");
            _locGroundBlend = GetUniformLocation("uGroundBlend");
            _locHullCount = GetUniformLocation("uHullCount");
            _locHullPlaces = new int[RiverHulls.CAPACITY];      // 생성자의 컴파일 중에 부르므로 여기서 만든다
            _locHullShapes = new int[RiverHulls.CAPACITY];
            for (int i = 0; i < RiverHulls.CAPACITY; i++)
            {
                _locHullPlaces[i] = GetUniformLocation($"uHullPlace[{i}]");
                _locHullShapes[i] = GetUniformLocation($"uHullShape[{i}]");
            }
        }

        private void LoadTexture(int location, int unit, uint texture)
        {
            LoadUniform1i(location, unit);
            Gl.ActiveTexture(TextureUnit.Texture0 + unit);
            Gl.BindTexture(TextureTarget.Texture2d, texture);
        }
    }
}
