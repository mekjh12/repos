using Common.Abstractions;
using Geometry;
using OpenGL;
using System;
using ZetaExt;

namespace Renderer
{
    /// <summary>
    /// 대기 산란(O'Neil) 하늘 + 지형만 렌더링하는 후처리 패스.
    /// 구름 관련 코드는 완전히 제거됨.
    /// </summary>
    public class VolumetricCloudRenderer : IDisposable
    {
        private readonly VolumetricCloudShader _shader;
        private uint _dummyVao;
        private bool _disposed = false;

        // ── 지구/대기 반지름 ────────────────────────────────────────
        private const float EARTH_RADIUS = 6_356_000f;
        private const float ATMO_TOP = 100_000f;   // 대기 상단 고도 (m)

        // ── O'Neil 기본 파라미터 ────────────────────────────────────
        private const float Kr = 0.0025f;
        private const float Km = 0.0010f;
        private const float ESun = 20.0f;
        private const float ScaleDepth = 0.10f;   // 0.25 → 0.10  ✅ 핵심
        private const float G = -0.990f;
        private const float Exposure = 3.0f;     // 2.0 → 3.0   ✅ 전체 밝기
        private const int Samples = 10;

        // 가시광선 역파장^4 (R=680nm, G=550nm, B=440nm)
        private static readonly Vertex3f InvWavelength = new Vertex3f(
            (float)Math.Pow(1.0f / 0.680f, 4f),
            (float)Math.Pow(1.0f / 0.550f, 4f),
            (float)Math.Pow(1.0f / 0.440f, 4f));

        // ============================================================
        public VolumetricCloudRenderer(string projectPath)
        {
            _shader = new VolumetricCloudShader(projectPath);
            _dummyVao = Gl.GenVertexArray();

            Console.WriteLine("[VolumetricCloudRenderer] 초기화 완료");
        }

        // ============================================================
        /// <summary>후처리 패스로 하늘(대기 산란)과 지형 깊이 마스크를 합성한다.</summary>
        /// <param name="sceneDepthTexId">지형이 그려진 깊이 텍스처</param>
        public void Render(Camera camera, uint sceneDepthTexId,
                           int screenWidth, int screenHeight)
        {
            // 깊이 쓰기/테스트 OFF — fullscreen quad 후처리
            Gl.Disable(EnableCap.DepthTest);
            Gl.DepthMask(false);
            Gl.Disable(EnableCap.Blend);
            Gl.Disable(EnableCap.CullFace);

            _shader.Bind();

            // ── 깊이 텍스처 ─────────────────────────────────────────
            _shader.LoadSceneDepth(sceneDepthTexId);

            // ── 지구 중심: 카메라 XY 아래 지구 반지름 ───────────────
            Vertex3f camPos = camera.Position;
            var earthCenter = new Vertex3f(camPos.x, camPos.y, -EARTH_RADIUS);
            _shader.LoadEarthCenter(earthCenter);

            // ── O'Neil 대기 산란 파라미터 ────────────────────────────
            float innerR = EARTH_RADIUS;
            float outerR = EARTH_RADIUS + ATMO_TOP;
            float scale = 1.0f / (outerR - innerR);

            _shader.LoadAtmosphereParams(
                invWavelength: InvWavelength,
                innerRadius: innerR,
                outerRadius: outerR,
                krESun: Kr * ESun,
                kmESun: Km * ESun,
                kr4PI: Kr * 4f * MathF.Pi,
                km4PI: Km * 4f * MathF.Pi,
                atmoScale: scale,
                scaleDepth: ScaleDepth,
                scaleOverScaleDepth: scale / ScaleDepth,
                samplesF: Samples,
                g: G,
                g2: G * G,
                exposure: Exposure);

            // ── Fullscreen triangle (VAO 없이 6정점으로도 가능) ──────
            Gl.BindVertexArray(_dummyVao);
            Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);
            Gl.BindVertexArray(0);

            _shader.Unbind();

            // 원상복구
            Gl.Enable(EnableCap.DepthTest);
            Gl.DepthMask(true);
            Gl.Enable(EnableCap.CullFace);
        }

        // ============================================================
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            if (_dummyVao != 0)
                Gl.DeleteVertexArrays(_dummyVao);

            //_shader?.Dispose();
        }
    }
}