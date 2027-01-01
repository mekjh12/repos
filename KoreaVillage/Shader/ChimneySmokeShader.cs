using Common;
using Landscape;
using OpenGL;
using System.IO;
using Structures;

namespace KoreaVillage
{
    /// <summary>
    /// # 굴뚝 연기 셰이더 (ChimneySmokeShader)
    /// `ChimneySmoke.vert`, `ChimneySmoke.frag`. 굴뚝 하나를 인스턴스 하나로 그린다
    ///
    /// - 조명과 대기는 디퍼드가 올린 UBO (`LightingBlock`, `AtmosphereBlock`)를 그대로 읽는다
    /// - 연기의 모양(빠르기, 높이, 짙기, 색)은 버텍스 셰이더의 유니폼 기본값이다
    /// </summary>
    public sealed class ChimneySmokeShader : ShaderProgramBase
    {
        public const int CHIMNEY_LOCATION = 0;      // aChimney 의 자리
        private const string VERTEX_FILE = @"KoreaVillage\Shader\ChimneySmoke.vert";      // 버텍스 셰이더 (프로젝트 폴더 기준)
        private const string FRAGMENT_FILE = @"KoreaVillage\Shader\ChimneySmoke.frag";    // 프래그먼트 셰이더 (프로젝트 폴더 기준)
        private const int DEPTH_UNIT = 0;           // G-버퍼 깊이의 텍스처 유닛
        private const int NOISE_UNIT = 1;           // 무늬의 텍스처 유닛
        private const int AIR_UNIT = 2;             // 공기의 색 표의 텍스처 유닛
        private const int FOG_MAP_UNIT = 3;         // 안개의 바닥 지도의 텍스처 유닛
        private const int FOG_NOISE_UNIT = 4;       // 안개의 무늬의 텍스처 유닛

        private int _locDepth;              // gDepth 위치
        private int _locNoise;              // uSmokeNoise 위치
        private int _locAir;                // uAirLut 위치
        private int _locScreenSize;         // uScreenSize 위치
        private int _locWindFlow;           // uWindFlow 위치
        private int _locDrift;              // uDrift 위치
        private int _locFogMap;             // uFogMap 위치
        private int _locFogNoise;           // uFogNoise 위치
        private int _locIsFogged;           // uIsFogged 위치

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        public ChimneySmokeShader(string projectPath)
        {
            _name = nameof(ChimneySmokeShader);
            _vertFilename = Path.Combine(projectPath, VERTEX_FILE);
            _fragFilename = Path.Combine(projectPath, FRAGMENT_FILE);

            InitCompileShader();
        }

        /// <summary>읽을 텍스처를 붙인다. `Bind` 한 뒤에 부른다.</summary>
        /// <param name="depth">G-버퍼의 선형 깊이</param>
        /// <param name="noise">연기의 무늬</param>
        /// <param name="airLut">공기의 색 표 (`SkyLutShader.AirTexture`)</param>
        public void LoadTextures(uint depth, uint noise, uint airLut)
        {
            LoadTexture(_locDepth, DEPTH_UNIT, depth);
            LoadTexture(_locNoise, NOISE_UNIT, noise);
            LoadTexture(_locAir, AIR_UNIT, airLut);
            Gl.ActiveTexture(TextureUnit.Texture0);
        }

        /// <summary>안개. 끼어 있지 않으면 연기는 안개를 재지 않는다</summary>
        /// <param name="fog">안개. 없으면 null</param>
        public void LoadFog(FogRenderer fog)
        {
            bool isFogged = fog != null && fog.IsVisible;
            LoadUniformBool(_locIsFogged, isFogged);
            LoadTexture(_locFogMap, FOG_MAP_UNIT, isFogged ? fog.MapTexture : 0);
            LoadTexture(_locFogNoise, FOG_NOISE_UNIT, isFogged ? fog.NoiseTexture : 0);
            Gl.ActiveTexture(TextureUnit.Texture0);
        }

        /// <summary>그리는 화면의 크기 (픽셀)</summary>
        public void LoadScreenSize(int width, int height) => LoadUniform2f(_locScreenSize, new Vertex2f(width, height));

        /// <summary>바람</summary>
        /// <param name="flow">`Wind.Flow`</param>
        /// <param name="drift">연기가 바람에 실려 가는 빠르기 (m/s)</param>
        public void LoadWind(Vertex4f flow, float drift)
        {
            LoadUniform4f(_locWindFlow, flow);
            LoadUniform1f(_locDrift, drift);
        }

        protected override void BindAttributes()
        {
            BindAttribute(CHIMNEY_LOCATION, "aChimney");
        }

        protected override void GetAllUniformLocations()
        {
            _locDepth = GetUniformLocation("gDepth");
            _locNoise = GetUniformLocation("uSmokeNoise");
            _locAir = GetUniformLocation("uAirLut");
            _locScreenSize = GetUniformLocation("uScreenSize");
            _locWindFlow = GetUniformLocation("uWindFlow");
            _locDrift = GetUniformLocation("uDrift");
            _locFogMap = GetUniformLocation("uFogMap");
            _locFogNoise = GetUniformLocation("uFogNoise");
            _locIsFogged = GetUniformLocation("uIsFogged");
        }

        private void LoadTexture(int location, int unit, uint texture)
        {
            LoadUniform1i(location, unit);
            Gl.ActiveTexture(TextureUnit.Texture0 + unit);
            Gl.BindTexture(TextureTarget.Texture2d, texture);
        }
    }
}