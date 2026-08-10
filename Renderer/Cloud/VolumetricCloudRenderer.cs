using Common.Abstractions;
using Geometry;
using OpenGL;
using System;
using System.Runtime.InteropServices;

namespace Renderer
{
    public class VolumetricCloudRenderer : IDisposable
    {
        private readonly VolumetricCloudShader _shader;
        private readonly CloudNoiseGenerator _noiseGen;
        private readonly WeatherTexture _weatherTex;
        private uint _dummyVao;
        private float _elapsedTime = 0f;
        private bool _disposed = false;

        // ── 구형 쉘 파라미터 ─────────────────────────────────────────
        // earthCenter: 씬 중심(4608,4608) 아래 지구 반지름만큼 고정
        private const float EARTH_RADIUS = 6_356_000f;
        private const float CLOUD_BOTTOM = 1_500f;  // 구름 하단 고도 (m)
        private const float CLOUD_TOP = 4_000f;  // 구름 상단 고도 (m)
        private const float SCENE_CENTER_X = 0f;  // 씬 XY 중심
        private const float SCENE_CENTER_Y = 0f;

        // ============================================================
        public VolumetricCloudRenderer(string projectPath,
                                        CloudNoiseGenerator noiseGen,
                                        WeatherTexture weatherTex)
        {
            _shader = new VolumetricCloudShader(projectPath);
            _noiseGen = noiseGen;
            _weatherTex = weatherTex;

            _dummyVao = Gl.GenVertexArray();
            Console.WriteLine("[CloudRenderer] 초기화 완료");
        }

        // ============================================================
        public void Render(int deltaTimeMs, Camera camera, uint sceneDepthTexId,
                            int screenWidth, int screenHeight, float cloudCoverage = 0.5f)
        {
            _elapsedTime += deltaTimeMs * 0.001f;

            // ── GL 상태 ───────────────────────────────────────────────
            Gl.Disable(EnableCap.DepthTest);
            Gl.DepthMask(false);
            Gl.Enable(EnableCap.Blend);
            Gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
            Gl.Disable(EnableCap.CullFace);

            _shader.Bind();

            // 텍스처
            _shader.LoadLowFreqNoise(_noiseGen.LowFreqTextureId);
            _shader.LoadHighFreqNoise(_noiseGen.HighFreqTextureId);
            _shader.LoadWeatherTex(_weatherTex.TextureId);
            _shader.LoadSceneDepth(sceneDepthTexId);

            // 구형 쉘 — earthCenter 씬 중심 고정
            Vertex3f camPos = camera.Position;
            var earthCenter = new Vertex3f(camPos.x, camPos.y, -EARTH_RADIUS);

            _shader.LoadAtmosphere(earthCenter,
                innerRadius: EARTH_RADIUS + CLOUD_BOTTOM,
                outerRadius: EARTH_RADIUS + CLOUD_TOP);

            // 시간/바람
            _shader.LoadTime(_elapsedTime);
            _shader.LoadWind(new Vertex3f(1f, 0f, 0f),
                cloudSpeed: 100f,
                cloudTopOffset: 500f);

            // 레이마치
            _shader.LoadRaymarchParams(
                sampleCountMin: 64,
                sampleCountMax: 128,
                lightSampleCount: 6,
                cloudScale: 0.0001f);

            // 구름 (Stage 1: 커버리지 높게 고정)
            _shader.LoadCloudParams(
                globalCoverage: cloudCoverage,
                eccentricity: 0.2f);

            // 화면 크기
            _shader.LoadScreenSize(screenWidth, screenHeight);

            // 드로우
            Gl.BindVertexArray(_dummyVao);
            Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);
            Gl.BindVertexArray(0);

            _shader.Unbind();

            // GL 복원
            Gl.Enable(EnableCap.DepthTest);
            Gl.DepthMask(true);
            Gl.Disable(EnableCap.Blend);
            Gl.Enable(EnableCap.CullFace);

            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture3d, 0);
            Gl.ActiveTexture(TextureUnit.Texture1);
            Gl.BindTexture(TextureTarget.Texture3d, 0);
            Gl.ActiveTexture(TextureUnit.Texture2);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            Gl.ActiveTexture(TextureUnit.Texture3);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
        }

        // ============================================================
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_dummyVao != 0)
                Gl.DeleteVertexArrays(_dummyVao);
        }
    }
}