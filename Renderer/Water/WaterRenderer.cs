using Camera3d;
using Common;
using Common.Abstractions;
using Geometry;
using OpenGL;
using System;
using System.Diagnostics;
using Terrain;
using ZetaExt;

namespace Renderer
{
    /// <summary>
    /// ThinMatrix 방식 워터 렌더러.
    /// 반사(1/4 해상도) + 굴절(1/2 해상도) FBO를 이용하여 수면을 렌더링.
    ///
    /// [렌더 순서]
    ///   1. RenderReflection() — 카메라를 수면 기준으로 뒤집어서 지형 렌더링 → 반사 텍스처
    ///   2. RenderRefraction() — 클리핑 플레인(수면 아래)으로 지형 렌더링 → 굴절 텍스처
    ///   3. Render()           — 반사/굴절 텍스처 + DuDv + 노멀맵으로 수면 합성
    /// </summary>
    public class WaterRenderer : IDisposable
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const float WATER_HEIGHT = 123;   // 수면 고도 (월드 Z)

        // ── 반사 FBO ─────────────────────────────────────────────────
        private uint _reflectionFbo;
        private uint _reflectionColorTex;
        private uint _reflectionDepthRbo;
        private int _reflW, _reflH;

        // ── 굴절 FBO ─────────────────────────────────────────────────
        private uint _refractionFbo;
        private uint _refractionColorTex;
        private uint _refractionDepthTex;   // 깊이를 셰이더에서 읽어야 하므로 텍스처로
        private int _refrW, _refrH;

        // ── 의존성 ───────────────────────────────────────────────────
        //private readonly TerrainRenderer _terrainRenderer;
        private readonly WaterShader _waterShader;

        private bool _disposed;
        private float _waterTime = 0f;

        // 임시
        public uint ReflectionColorTex => _reflectionColorTex;
        public uint RefractionColorTex => _refractionColorTex;

        // ============================================================
        //  생성자
        // ============================================================
        public WaterRenderer(string projectPath, TerrainRenderer terrainRenderer,
                             int screenW, int screenH)
        {
            _terrainRenderer = terrainRenderer;
            _waterShader = new WaterShader(projectPath);

            AllocateFbos(screenW, screenH);
            Console.WriteLine("[WaterRenderer] 초기화 완료");
        }

        // ============================================================
        //  FBO 생성 / 리사이즈
        // ============================================================
        private void AllocateFbos(int screenW, int screenH)
        {
            _reflW = Math.Max(1, screenW / 4);
            _reflH = Math.Max(1, screenH / 4);
            _refrW = Math.Max(1, screenW / 2);
            _refrH = Math.Max(1, screenH / 2);

            // ── 반사 FBO ─────────────────────────────────────────
            _reflectionFbo = Gl.GenFramebuffer();
            _reflectionColorTex = CreateColorTexture(_reflW, _reflH);
            _reflectionDepthRbo = CreateDepthRenderbuffer(_reflW, _reflH);

            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _reflectionFbo);
            Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer,
                FramebufferAttachment.ColorAttachment0,
                TextureTarget.Texture2d, _reflectionColorTex, 0);
            Gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer,
                FramebufferAttachment.DepthAttachment,
                RenderbufferTarget.Renderbuffer, _reflectionDepthRbo);

            // ── 굴절 FBO ─────────────────────────────────────────
            _refractionFbo = Gl.GenFramebuffer();
            _refractionColorTex = CreateColorTexture(_refrW, _refrH);
            _refractionDepthTex = CreateDepthTexture(_refrW, _refrH);

            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _refractionFbo);
            Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer,
                FramebufferAttachment.ColorAttachment0,
                TextureTarget.Texture2d, _refractionColorTex, 0);
            Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer,
                FramebufferAttachment.DepthAttachment,
                TextureTarget.Texture2d, _refractionDepthTex, 0);

            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);

            Console.WriteLine($"[WaterRenderer] 반사 FBO {_reflW}×{_reflH} / 굴절 FBO {_refrW}×{_refrH}");
        }

        public void Resize(int screenW, int screenH)
        {
            ReleaseFbos();
            AllocateFbos(screenW, screenH);
        }

        // ============================================================
        //  Pass 1 — 반사 렌더링
        //  카메라를 수면 기준으로 뒤집은 뒤 지형을 렌더링한다.
        // ============================================================
        public void RenderReflection(Camera camera, CameraUBO cameraUBO,
                     Matrix4x4f vp, Matrix4x4f view)
        {
            Matrix4x4f origView = camera.ViewMatrix;
            Matrix4x4f origProj = camera.ProjectiveMatrix;
            Vertex3f origPos = camera.Position;         // 실제 카메라 위치
            Vertex3f origPivot = camera.PivotPosition;    // 피벗 위치
            float origPitch = camera.CameraPitch;

            // ── 피벗과 카메라 둘 다 Z 반사 ──────────────────────────
            Vertex3f reflPivot = new Vertex3f(
                origPivot.x, origPivot.y,
                2f * WATER_HEIGHT - origPivot.z);

            // pitch 반전
            camera.PivotPosition = reflPivot;
            camera.CameraPitch = -origPitch;
            camera.UpdateCameraVectors();

            Vertex3f reflPos = camera.Position;          // 반사 후 실제 카메라 위치
            Matrix4x4f reflView = camera.ViewMatrix;
            Matrix4x4f reflVP = origProj * reflView;

            // ── UBO 업데이트 ─────────────────────────────────────────
            cameraUBO.UpdateViewProjMatrices(reflView, origProj, reflPos);

            // ── FBO ──────────────────────────────────────────────────
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _reflectionFbo);
            Gl.Viewport(0, 0, _reflW, _reflH);
            Gl.ClearColor(0.53f, 0.81f, 0.92f, 1.0f);
            Gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

            Gl.Enable(EnableCap.ClipDistance0);
            _terrainRenderer.SetClipPlane(new Vertex4f(0f, 0f, 1f, -WATER_HEIGHT));
            Gl.CullFace(CullFaceMode.Back);

            _terrainRenderer.RenderTerrain(camera, reflVP, reflView);

            //Gl.CullFace(CullFaceMode.Front);
            Gl.Disable(EnableCap.ClipDistance0);

            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            Gl.ClearColor(1.0f, 0.0f, 0.0f, 0.0f);

            // ── 카메라 원복 ──────────────────────────────────────────
            camera.PivotPosition = origPivot;
            camera.CameraPitch = origPitch;
            camera.UpdateCameraVectors();
            cameraUBO.UpdateViewProjMatrices(origView, origProj, origPos);
        }

        // ============================================================
        //  Pass 2 — 굴절 렌더링
        //  클리핑 플레인으로 수면 아래만 렌더링한다.
        // ============================================================
        public void RenderRefraction(Camera camera, CameraUBO cameraUBO, int screenW, int screenH)
        {
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _refractionFbo);
            Gl.Viewport(0, 0, _refrW, _refrH);
            Gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

            Gl.Enable(EnableCap.DepthTest);
            Gl.Enable(EnableCap.ClipDistance0);
            _terrainRenderer.SetClipPlane(new Vertex4f(0f, 0f, -1f, -WATER_HEIGHT));
            _terrainRenderer.Render(camera, cameraUBO, camera.VPMatrix, camera.ViewMatrix, isRenderFarTerrain: false);
            Gl.Disable(EnableCap.ClipDistance0);

            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);

            // 풀해상도 복원
            Gl.Viewport(0, 0, screenW, screenH);
        }

        // ============================================================
        //  Pass 3 — 수면 합성
        // ============================================================
        public void Render(int deltaTime, Camera camera, Matrix4x4f vp, int screenW, int screenH)
        {
            _waterTime += (float)deltaTime * 0.001f;

            Gl.Viewport(0, 0, screenW, screenH);
            Gl.Enable(EnableCap.Blend);
            Gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
            Gl.Disable(EnableCap.CullFace);
            Gl.Enable(EnableCap.DepthTest);
            Gl.DepthMask(false);

            _waterShader.Bind();
            _waterShader.LoadTime(_waterTime);
            _waterShader.LoadNormalMap(_terrainRenderer.WaterNormalMapTexId);
            _waterShader.LoadReflectionTex(_reflectionColorTex);
            _waterShader.LoadRefractionTex(_refractionColorTex);
            _waterShader.LoadRefractionDepthTex(_refractionDepthTex);
            _waterShader.LoadCameraPos(camera.Position);
            _waterShader.LoadWaterColor(0.1f, 0.4f, 0.8f, 0.6f);
            _waterShader.LoadWaveStrength(0.02f);
            _waterShader.LoadWaveSpeed(0.005f);   // 0.03 → 0.005 (6배 느리게)
            _waterShader.LoadFresnelPower(3.0f);
            _waterShader.LoadDepthRange(camera.NEAR, camera.FAR);

            _terrainRenderer.RenderWaterMeshOnly(_waterShader);

            _waterShader.Unbind();

            Gl.DepthMask(true);
            Gl.Enable(EnableCap.CullFace);
            Gl.Disable(EnableCap.Blend);
        }

        // ============================================================
        //  텍스처 / 렌더버퍼 생성 헬퍼
        // ============================================================
        private static uint CreateColorTexture(int w, int h)
        {
            uint tex = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, tex);
            Gl.TexImage2D(TextureTarget.Texture2d, 0,
                InternalFormat.Rgb8, w, h, 0,
                PixelFormat.Rgb, PixelType.UnsignedByte, IntPtr.Zero);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            return tex;
        }

        private static uint CreateDepthTexture(int w, int h)
        {
            uint tex = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, tex);
            Gl.TexImage2D(TextureTarget.Texture2d, 0,
                InternalFormat.DepthComponent32f, w, h, 0,
                PixelFormat.DepthComponent, PixelType.Float, IntPtr.Zero);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            return tex;
        }

        private static uint CreateDepthRenderbuffer(int w, int h)
        {
            uint rbo = Gl.GenRenderbuffer();
            Gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, rbo);
            Gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer,
                InternalFormat.DepthComponent32f, w, h);
            Gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, 0);
            return rbo;
        }

        // ============================================================
        //  FBO 해제
        // ============================================================
        private void ReleaseFbos()
        {
            if (_reflectionFbo != 0) { Gl.DeleteFramebuffers(_reflectionFbo); _reflectionFbo = 0; }
            if (_reflectionColorTex != 0) { Gl.DeleteTextures(_reflectionColorTex); _reflectionColorTex = 0; }
            if (_reflectionDepthRbo != 0) { Gl.DeleteRenderbuffers(_reflectionDepthRbo); _reflectionDepthRbo = 0; }
            if (_refractionFbo != 0) { Gl.DeleteFramebuffers(_refractionFbo); _refractionFbo = 0; }
            if (_refractionColorTex != 0) { Gl.DeleteTextures(_refractionColorTex); _refractionColorTex = 0; }
            if (_refractionDepthTex != 0) { Gl.DeleteTextures(_refractionDepthTex); _refractionDepthTex = 0; }
        }

        // ============================================================
        //  IDisposable
        // ============================================================
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            ReleaseFbos();
        }
    }
}