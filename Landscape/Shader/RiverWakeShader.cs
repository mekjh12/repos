using Common;
using OpenGL;
using System.IO;
using Structures;

namespace Landscape
{
    /// <summary>
    /// # 바위 둘레의 물살 셰이더 (RiverWakeShader)
    /// `RiverWake.vert`, `RiverWake.frag`. 바위 하나에 네모 하나를 수면에 놓는다
    ///
    /// - 카메라, 조명, 대기는 디퍼드가 올린 UBO 를 그대로 읽는다
    /// - 거품의 세기와 보이는 거리는 셰이더의 유니폼 기본값이다
    /// </summary>
    public sealed class RiverWakeShader : ShaderProgramBase
    {
        private const string VERTEX_FILE = @"Landscape\Shader\RiverWake.vert";        // 버텍스 셰이더 (프로젝트 폴더 기준)
        private const string FRAGMENT_FILE = @"Landscape\Shader\RiverWake.frag";      // 프래그먼트 셰이더 (프로젝트 폴더 기준)
        private const int DEPTH_UNIT = 0;           // G-버퍼 깊이의 텍스처 유닛
        private const int RIPPLE_UNIT = 1;          // 무늬의 텍스처 유닛
        private const int AIR_UNIT = 2;             // 공기의 색 표의 텍스처 유닛

        private int _locDepth;                      // gDepth 위치
        private int _locRipple;                     // uRipple 위치
        private int _locAir;                        // uAirLut 위치
        private int _locScreenSize;                 // uScreenSize 위치
        private int _locTime;                       // uTime 위치
        private int _locHullCount;                  // uHullCount 위치
        private int[] _locHullPlaces;               // uHullPlace 의 칸마다의 위치
        private int[] _locHullShapes;               // uHullShape 의 칸마다의 위치

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        public RiverWakeShader(string projectPath)
        {
            _name = nameof(RiverWakeShader);
            _vertFilename = Path.Combine(projectPath, VERTEX_FILE);
            _fragFilename = Path.Combine(projectPath, FRAGMENT_FILE);

            InitCompileShader();
        }

        /// <summary>프레임마다 한 번 올리는 것. `Bind` 한 뒤에 부른다.</summary>
        /// <param name="depth">G-버퍼의 선형 깊이</param>
        /// <param name="ripple">잔물결과 거품의 무늬 (`RiverRipple`)</param>
        /// <param name="airLut">공기의 색 표 (`SkyLutShader.AirTexture`)</param>
        /// <param name="width">화면 너비 (픽셀)</param>
        /// <param name="height">화면 높이 (픽셀)</param>
        /// <param name="time">시계 (초)</param>
        public void LoadFrame(uint depth, uint ripple, uint airLut, int width, int height, float time)
        {
            LoadTexture(_locDepth, DEPTH_UNIT, depth);
            LoadTexture(_locRipple, RIPPLE_UNIT, ripple);
            LoadTexture(_locAir, AIR_UNIT, airLut);
            Gl.ActiveTexture(TextureUnit.Texture0);
            LoadUniform2f(_locScreenSize, new Vertex2f(width, height));
            LoadUniform1f(_locTime, time);
        }

        /// <summary>물을 그리지 않을 배의 속. `Bind` 한 뒤에 부른다.</summary>
        /// <param name="hulls">이번 프레임의 배</param>
        /// <param name="eye">카메라 위치 (월드)</param>
        public void LoadHulls(RiverHulls hulls, Vertex3f eye) => hulls.Load(eye, _locHullCount, _locHullPlaces, _locHullShapes);

        protected override void BindAttributes()
        {
            BindAttribute(0, "aPlace");
            BindAttribute(1, "aStream");
        }

        protected override void GetAllUniformLocations()
        {
            _locDepth = GetUniformLocation("gDepth");
            _locRipple = GetUniformLocation("uRipple");
            _locAir = GetUniformLocation("uAirLut");
            _locScreenSize = GetUniformLocation("uScreenSize");
            _locTime = GetUniformLocation("uTime");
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
