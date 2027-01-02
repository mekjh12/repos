using Common;
using OpenGL;
using System;

namespace Terrain
{
    public class TerrainFarShader : ShaderProgramBase
    {
        const string VERT = @"\Terrain\GpuShader\terrain_far.vert";
        const string FRAG = @"\Terrain\GpuShader\terrain_far.frag";
        const string TCS = @"\Terrain\GpuShader\terrain_far.tcs";
        const string TES = @"\Terrain\GpuShader\terrain_far.tes";

        // ── Uniform 위치 ──────────────────────────────────────────
        // 테셀레이션
        private int _locTessMin, _locTessMax, _locTessDistMin, _locTessDistMax;
        private int _locNearRect;

        // 변환
        private int _locModel;
        private int _locCameraPivot;

        // 리전 오프셋
        private int _locRegionX, _locRegionY;

        // bindless 핸들 (streamer 소속 — 프레임마다 교체 가능)
        private int _locHeightHandle;
        private int _locHeightMinHandle;    // min 높이맵 (near 경계 크랙 방지용)
        private int _locNormalHandle;
        private int _locSdfHandle;

        // 길의 폭
        private int _locMotorwayHalfWidth;
        private int _locPrimaryHalfWidth;
        private int _locLowroadHalfWidth;
        private int _locRoadInkMin;

        // ── 생성자 ───────────────────────────────────────────────
        public TerrainFarShader(string projectPath) : base()
        {
            _name = GetType().Name;
            VertFileName = projectPath + VERT;
            FragFileName = projectPath + FRAG;
            TcsFileName = projectPath + TCS;
            TesFileName = projectPath + TES;
            InitCompileShader();
        }

        protected override void BindAttributes()
            => BindAttribute(0, "position");

        protected override void GetAllUniformLocations()
        {
            // bindless 핸들 (streamer 소속)
            _locHeightHandle = GetUniformLocation("uHeightHandle");
            _locHeightMinHandle = GetUniformLocation("uHeightMinHandle");
            _locNormalHandle = GetUniformLocation("uNormalHandle");
            _locSdfHandle = GetUniformLocation("uSdfHandle");

            // 길의 폭 (inc_sdf_feature.glsl)
            _locMotorwayHalfWidth = GetUniformLocation("uMotorwayHalfWidthM");
            _locPrimaryHalfWidth = GetUniformLocation("uPrimaryHalfWidthM");
            _locLowroadHalfWidth = GetUniformLocation("uLowroadHalfWidthM");
            _locRoadInkMin = GetUniformLocation("uRoadInkMin");

            // 변환
            _locModel = GetUniformLocation("model");
            _locCameraPivot = GetUniformLocation("cameraPivot");

            // 리전 오프셋
            _locRegionX = GetUniformLocation("currentRegionX");
            _locRegionY = GetUniformLocation("currentRegionY");

            // 테셀레이션
            _locTessMin = GetUniformLocation("uTessMin");
            _locTessMax = GetUniformLocation("uTessMax");
            _locTessDistMin = GetUniformLocation("uTessDistMin");
            _locTessDistMax = GetUniformLocation("uTessDistMax");
            _locNearRect = GetUniformLocation("uNearRect");
        }

        // ── Load 메서드 ───────────────────────────────────────────

        // streamer 소속 — 프레임마다 핸들 전달
        public void LoadHeightHandle(ulong h) => LoadUniformHandle(_locHeightHandle, h);
        public void LoadHeightMinHandle(ulong h) => LoadUniformHandle(_locHeightMinHandle, h);
        public void LoadNormalHandle(ulong h) => LoadUniformHandle(_locNormalHandle, h);
        public void LoadSdfHandle(ulong h) => LoadUniformHandle(_locSdfHandle, h);

        /// <summary>길의 폭의 절반 (m)과, 길이 한 픽셀보다 좁을 때 남기는 가장 옅은 정도 (1 = 늘 짙게)</summary>
        public void LoadRoadWidths(Vertex3f halfWidths, float inkMin)
        {
            LoadUniform1f(_locMotorwayHalfWidth, halfWidths.x);
            LoadUniform1f(_locPrimaryHalfWidth, halfWidths.y);
            LoadUniform1f(_locLowroadHalfWidth, halfWidths.z);
            LoadUniform1f(_locRoadInkMin, inkMin);
        }

        // Ground0~4 / Rock / Detail / Fault → _textureSet.BindUBO() (binding=7) 로 전달

        public void LoadTessParams(float tessMin, float tessMax, float distMin, float distMax)
        {
            LoadUniform1f(_locTessMin, tessMin);
            LoadUniform1f(_locTessMax, tessMax);
            LoadUniform1f(_locTessDistMin, distMin);
            LoadUniform1f(_locTessDistMax, distMax);
        }

        public void LoadNearRect(float minX, float minY, float maxX, float maxY)
            => LoadUniform4f(_locNearRect, new Vertex4f(minX, minY, maxX, maxY));

        public void LoadModel(Matrix4x4f m) => LoadUniformMatrix4(_locModel, m);
        public void LoadCameraPivot(Vertex3f p) => Gl.Uniform3f(_locCameraPivot, 1, p);

        public void LoadRegionOffset(int regionX, int regionY)
        {
            Gl.Uniform1(_locRegionX, regionX);
            Gl.Uniform1(_locRegionY, regionY);
        }
    }
}