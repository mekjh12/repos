using OpenGL;
using Common;
using System.Runtime.InteropServices;
using System;

namespace Shader
{
    public class DeferredShadingShader : ShaderProgramBase
    {
        const string VERTEX_FILE = @"\Shader\DeferredShader\dummy.vert";
        const string GEOMETRY_FILE = @"\Shader\DeferredShader\post.gs.glsl";
        const string FRAGMENT_FILE = @"\Shader\DeferredShader\deferred_shading.frag";

        // ── 기존 uniform 위치 ────────────────────────────────
        private int loc_lightView;
        private int loc_lightProj;
        private int loc_lightProj2;
        private int loc_lightView2;
        private int loc_uSunDirection;
        private int loc_uSunColor;
        private int loc_uSunIntensity;
        private int loc_uFogParams;
        private int loc_uFogColor;
        private int loc_uTime;

        // ── 스카이 LUT uniform 위치 ──────────────────────────
        private int loc_uSkyLut;

        // ── 대기 UBO ─────────────────────────────────────────
        public const int BINDING_ATMOSPHERE = 2;
        private uint _uboAtmosphere;

        [StructLayout(LayoutKind.Sequential)]
        public struct AtmosphereData
        {
            public Vertex4f InvWavelength;
            public Vertex4f EarthCenter;
            public float InnerRadius;
            public float OuterRadius;
            public float KrESun;
            public float KmESun;
            public float Kr4PI;
            public float Km4PI;
            public float Scale;
            public float ScaleDepth;
            public float ScaleOverScaleDepth;
            public float SamplesF;
            public float G;
            public float G2;
            public float Exposure;
            public float _pad;
            public float _pad1;
            public float _pad2;
        }

        // ── 생성자 ───────────────────────────────────────────
        public DeferredShadingShader(string projectPath) : base()
        {
            _name = this.GetType().Name;
            VertFileName = projectPath + VERTEX_FILE;
            GeomFileName = projectPath + GEOMETRY_FILE;
            FragFileName = projectPath + FRAGMENT_FILE;
            InitCompileShader();
            CreateAtmosphereUBO();
        }

        private void CreateAtmosphereUBO()
        {
            _uboAtmosphere = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.UniformBuffer, _uboAtmosphere);
            Gl.BufferData(BufferTarget.UniformBuffer,
                (uint)Marshal.SizeOf<AtmosphereData>(),
                IntPtr.Zero, BufferUsage.StaticDraw);
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
        }

        // ── UBO 업로드 ───────────────────────────────────────
        public void UploadAtmosphere(AtmosphereData data)
        {
            Gl.BindBufferBase(BufferTarget.UniformBuffer, BINDING_ATMOSPHERE, _uboAtmosphere);
            Gl.BindBuffer(BufferTarget.UniformBuffer, _uboAtmosphere);
            Gl.BufferSubData(BufferTarget.UniformBuffer, IntPtr.Zero,
                (uint)Marshal.SizeOf<AtmosphereData>(), data);
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
        }

        /// <summary>
        /// 다른 렌더러가 binding 2를 덮어쓸 수 있으므로 디퍼드 드로우 직전마다 호출한다.
        /// </summary>
        public void RebindAtmosphereUBO()
        {
            Gl.BindBufferBase(BufferTarget.UniformBuffer, BINDING_ATMOSPHERE, _uboAtmosphere);
        }

        // ── Uniform location 캐싱 ────────────────────────────
        protected override void GetAllUniformLocations()
        {
            loc_lightView = GetUniformLocation("lightView");
            loc_lightProj = GetUniformLocation("lightProj");
            loc_lightView2 = GetUniformLocation("lightView2");
            loc_lightProj2 = GetUniformLocation("lightProj2");
            loc_uSunDirection = GetUniformLocation("uSunDirection");
            loc_uSunColor = GetUniformLocation("uSunColor");
            loc_uSunIntensity = GetUniformLocation("uSunIntensity");
            loc_uFogParams = GetUniformLocation("uFogParams");
            loc_uFogColor = GetUniformLocation("uFogColor");
            loc_uTime = GetUniformLocation("uTime");
            loc_uSkyLut = GetUniformLocation("uSkyLut");
        }

        protected override void BindAttributes() { }

        // ── 기존 Load 메서드들 ───────────────────────────────
        public void LoadTime(float time)
            => base.LoadUniform1f(loc_uTime, time);

        public void LoadAtmosphereParams(Vertex3f sunDir, Vertex3f sunColor, float intensity)
        {
            base.LoadUniform3f(loc_uSunDirection, sunDir);
            base.LoadUniform3f(loc_uSunColor, sunColor);
            base.LoadUniform1f(loc_uSunIntensity, intensity);
        }

        public void LoadFogParams(float density, float falloff, float maxDist, Vertex3f color)
        {
            base.LoadUniform3f(loc_uFogParams, new Vertex3f(density, falloff, maxDist));
            base.LoadUniform3f(loc_uFogColor, color);
        }

        public void LoadGBufferTextures(
            uint albedoTexture,
            uint positionTexture,
            uint normalTexture,
            uint depthTexture)
        {
            SetInt("gAlbedo", 0);
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, albedoTexture);

            SetInt("gPosition", 1);
            Gl.ActiveTexture(TextureUnit.Texture1);
            Gl.BindTexture(TextureTarget.Texture2d, positionTexture);

            SetInt("gNormal", 2);
            Gl.ActiveTexture(TextureUnit.Texture2);
            Gl.BindTexture(TextureTarget.Texture2d, normalTexture);

            SetInt("gDepth", 3);
            Gl.ActiveTexture(TextureUnit.Texture3);
            Gl.BindTexture(TextureTarget.Texture2d, depthTexture);
        }

        public void LoadTerrainShadowMap(uint shadowMapTexture)
        {
            SetInt("gTerrainShadowMap", 4);
            Gl.ActiveTexture(TextureUnit.Texture4);
            Gl.BindTexture(TextureTarget.Texture2d, shadowMapTexture);
        }

        public void LoadInstancesShadowMap(uint shadowMapTexture)
        {
            SetInt("gInstancesShadowMap", 5);
            Gl.ActiveTexture(TextureUnit.Texture5);
            Gl.BindTexture(TextureTarget.Texture2d, shadowMapTexture);
        }

        /// <summary>
        /// 스카이 LUT 텍스처를 Texture6 슬롯에 바인딩한다.
        /// SkyLutShader.Dispatch() 호출 후, Bind() 된 상태에서 호출한다.
        /// </summary>
        public void LoadSkyLut(uint lutTexture)
        {
            LoadUniform1i(loc_uSkyLut, 6);
            Gl.ActiveTexture(TextureUnit.Texture6);
            Gl.BindTexture(TextureTarget.Texture2d, lutTexture);
        }

        public void LoadLightMatrices(in Matrix4x4f lightView, in Matrix4x4f lightProj)
        {
            LoadUniformMatrix4(loc_lightView, lightView);
            LoadUniformMatrix4(loc_lightProj, lightProj);
        }

        public void LoadLightMatrices2(in Matrix4x4f lightView, in Matrix4x4f lightProj)
        {
            LoadUniformMatrix4(loc_lightView2, lightView);
            LoadUniformMatrix4(loc_lightProj2, lightProj);
        }

        // ── Dispose ──────────────────────────────────────────
        public override void Dispose()
        {
            if (_uboAtmosphere != 0)
            {
                Gl.DeleteBuffers(_uboAtmosphere);
                _uboAtmosphere = 0;
            }
            base.Dispose();
        }
    }
}