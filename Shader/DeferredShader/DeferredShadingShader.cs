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

        // ── uniform 위치 ─────────────────────────────────────
        private int loc_gAlbedo;
        private int loc_gNormal;
        private int loc_gDepth;
        private int loc_gCascadeShadowMap;
        private int loc_uShadowDebug;
        private int loc_uFoliageShadowCascades;
        private int loc_uAoMap;
        private int loc_uAoStrength;
        private int loc_uLocalLight;
        private int loc_uHasLocalLight;
        private int loc_uSunDirection;
        private int loc_uSunColor;
        private int loc_uSunIntensity;
        private int loc_uFogParams;
        private int loc_uFogColor;
        private int loc_uTime;

        // ── 스카이 LUT uniform 위치 ──────────────────────────
        private int loc_uSkyLut;
        private int loc_uAirLut;

        // ── 구름 지도 uniform 위치 ───────────────────────────
        private int loc_uCloudMapPrev;
        private int loc_uCloudMapCur;
        private int loc_uCloudBlend;
        private int loc_uCloudOffsetPrev;
        private int loc_uCloudOffsetCur;
        private int loc_uCloudHeight;

        // ── 텍스처 유닛 ──────────────────────────────────────
        // 0 albedo, 1 normal, 2 depth, 3 구석의 그늘, 4 캐스케이드 섀도맵, 5 점광원의 빛, 6 스카이 LUT, 7~8 구름 지도, 9 공기의 색 표
        private const int UNIT_AMBIENT_SHADE = 3;
        private const int UNIT_CASCADE_SHADOW = 4;
        private const int UNIT_LOCAL_LIGHT = 5;
        private const int UNIT_SKY_LUT = 6;
        private const int UNIT_CLOUD_PREV = 7;
        private const int UNIT_CLOUD_CUR = 8;
        private const int UNIT_AIR_LUT = 9;

        // ── 대기 UBO ─────────────────────────────────────────
        public const int BINDING_ATMOSPHERE = 2;
        private uint _uboAtmosphere;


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
            loc_gAlbedo = GetUniformLocation("gAlbedo");
            loc_gNormal = GetUniformLocation("gNormal");
            loc_gDepth = GetUniformLocation("gDepth");
            loc_gCascadeShadowMap = GetUniformLocation("gCascadeShadowMap");
            loc_uShadowDebug = GetUniformLocation("uShadowDebug");
            loc_uFoliageShadowCascades = GetUniformLocation("uFoliageShadowCascades");
            loc_uAoMap = GetUniformLocation("uAoMap");
            loc_uAoStrength = GetUniformLocation("uAoStrength");
            loc_uLocalLight = GetUniformLocation("uLocalLight");
            loc_uHasLocalLight = GetUniformLocation("uHasLocalLight");
            loc_uSunDirection = GetUniformLocation("uSunDirection");
            loc_uSunColor = GetUniformLocation("uSunColor");
            loc_uSunIntensity = GetUniformLocation("uSunIntensity");
            loc_uFogParams = GetUniformLocation("uFogParams");
            loc_uFogColor = GetUniformLocation("uFogColor");
            loc_uTime = GetUniformLocation("uTime");
            loc_uSkyLut = GetUniformLocation("uSkyLut");
            loc_uAirLut = GetUniformLocation("uAirLut");
            loc_uCloudMapPrev = GetUniformLocation("uCloudMapPrev");
            loc_uCloudMapCur = GetUniformLocation("uCloudMapCur");
            loc_uCloudBlend = GetUniformLocation("uCloudBlend");
            loc_uCloudOffsetPrev = GetUniformLocation("uCloudOffsetPrev");
            loc_uCloudOffsetCur = GetUniformLocation("uCloudOffsetCur");
            loc_uCloudHeight = GetUniformLocation("uCloudHeight");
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

        /// <summary>나무를 섀도맵에 그리는 캐스케이드의 수. 그보다 먼 나무는 자기 잎에 가려지는 만큼을 어림해서 어둡게 한다.</summary>
        public void LoadFoliageShadowCascades(int count)
            => LoadUniform1i(loc_uFoliageShadowCascades, count);

        /// <summary>
        /// 구석의 그늘을 텍스처 유닛 3 에 바인딩한다. `Bind` 된 상태에서 호출한다.
        /// </summary>
        /// <param name="map">`AmbientShade.Texture`. 0 이면 끈다</param>
        /// <param name="strength">`AmbientShade.Strength`</param>
        public void LoadAmbientShade(uint map, float strength)
        {
            LoadUniform1i(loc_uAoMap, UNIT_AMBIENT_SHADE);
            LoadUniform1f(loc_uAoStrength, map == 0 ? 0.0f : strength);
            Gl.ActiveTexture(TextureUnit.Texture3);
            Gl.BindTexture(TextureTarget.Texture2d, map);
            Gl.ActiveTexture(TextureUnit.Texture0);
        }

        /// <summary>
        /// 점광원과 스폿광의 빛을 텍스처 유닛 5 에 바인딩한다. `Bind` 된 상태에서 호출한다.
        /// </summary>
        /// <param name="map">`LocalLightRenderer.Texture`. 0 이면 더하지 않는다</param>
        public void LoadLocalLight(uint map)
        {
            LoadUniform1i(loc_uLocalLight, UNIT_LOCAL_LIGHT);
            LoadUniform1i(loc_uHasLocalLight, map == 0 ? 0 : 1);
            Gl.ActiveTexture(TextureUnit.Texture5);
            Gl.BindTexture(TextureTarget.Texture2d, map);
            Gl.ActiveTexture(TextureUnit.Texture0);
        }

        /// <summary>
        /// G-버퍼 3장을 텍스처 유닛 0~2 에 바인딩한다. (위치 텍스처는 없다 — 필요하면 깊이로 복원)
        /// </summary>
        public void LoadGBufferTextures(
            uint albedoTexture,
            uint normalTexture,
            uint depthTexture)
        {
            LoadUniform1i(loc_gAlbedo, 0);
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, albedoTexture);

            LoadUniform1i(loc_gNormal, 1);
            Gl.ActiveTexture(TextureUnit.Texture1);
            Gl.BindTexture(TextureTarget.Texture2d, normalTexture);

            LoadUniform1i(loc_gDepth, 2);
            Gl.ActiveTexture(TextureUnit.Texture2);
            Gl.BindTexture(TextureTarget.Texture2d, depthTexture);
        }

        /// <summary>
        /// 캐스케이드 섀도맵(Texture2DArray, 비교 샘플러용)을 텍스처 유닛 4 에 바인딩한다.
        /// 셰이더가 Bind() 된 상태에서 호출한다. 캐스케이드 값은 ShadowBlock UBO 로 따로 올라간다.
        /// </summary>
        public void LoadCascadeShadowMap(uint shadowMapArray)
        {
            LoadUniform1i(loc_gCascadeShadowMap, UNIT_CASCADE_SHADOW);
            Gl.ActiveTexture(TextureUnit.Texture4);
            Gl.BindTexture(TextureTarget.Texture2dArray, shadowMapArray);
            Gl.ActiveTexture(TextureUnit.Texture0);   // 뒤 코드가 0번 유닛을 가정해도 안전하도록 되돌린다
        }

        /// <summary>그림자 디버그 보기. 0 = 끔, 1 = 캐스케이드 색, 2 = 그림자 값만, 3 = UBO·위치 점검.</summary>
        public void LoadShadowDebug(int mode)
            => LoadUniform1i(loc_uShadowDebug, mode);

        [Obsolete("캐스케이드 섀도맵으로 대체됨: LoadCascadeShadowMap 을 쓰세요. 호출부를 지우면 이 메서드도 지운다.")]
        public void LoadTerrainShadowMap(uint shadowMapTexture) { }

        [Obsolete("캐스케이드 섀도맵으로 대체됨: LoadCascadeShadowMap 을 쓰세요. 호출부를 지우면 이 메서드도 지운다.")]
        public void LoadInstancesShadowMap(uint shadowMapTexture) { }

        /// <summary>
        /// 스카이 LUT 를 Texture6, 공기의 색 표를 Texture9 슬롯에 바인딩한다.
        /// SkyLutShader.Dispatch() 호출 후, Bind() 된 상태에서 호출한다.
        /// </summary>
        /// <param name="lutTexture">SkyLutShader.LutTexture</param>
        /// <param name="airTexture">SkyLutShader.AirTexture</param>
        public void LoadSkyLut(uint lutTexture, uint airTexture)
        {
            LoadUniform1i(loc_uSkyLut, UNIT_SKY_LUT);
            Gl.ActiveTexture(TextureUnit.Texture6);
            Gl.BindTexture(TextureTarget.Texture2d, lutTexture);

            LoadUniform1i(loc_uAirLut, UNIT_AIR_LUT);
            Gl.ActiveTexture(TextureUnit.Texture9);
            Gl.BindTexture(TextureTarget.Texture2d, airTexture);
            Gl.ActiveTexture(TextureUnit.Texture0);
        }

        /// <summary>
        /// 구름 지도 두 장을 텍스처 유닛 7, 8 에 바인딩한다. Bind() 된 상태에서 호출한다 (CloudMapRenderer.Bind).
        /// </summary>
        /// <param name="prevMap">사라지는 장</param>
        /// <param name="curMap">나타나는 장</param>
        /// <param name="blend">0 = 사라지는 장, 1 = 나타나는 장</param>
        /// <param name="prevOffset">사라지는 장을 구운 뒤 카메라와 구름이 움직인 거리 (m)</param>
        /// <param name="curOffset">나타나는 장을 구운 뒤 카메라와 구름이 움직인 거리 (m)</param>
        /// <param name="cloudHeight">카메라에서 구름까지의 높이 (m, 0 보다 커야 구름이 보인다)</param>
        public void LoadCloudMap(uint prevMap, uint curMap, float blend, Vertex3f prevOffset, Vertex3f curOffset, float cloudHeight)
        {
            LoadUniform1i(loc_uCloudMapPrev, UNIT_CLOUD_PREV);
            Gl.ActiveTexture(TextureUnit.Texture7);
            Gl.BindTexture(TextureTarget.Texture2d, prevMap);

            LoadUniform1i(loc_uCloudMapCur, UNIT_CLOUD_CUR);
            Gl.ActiveTexture(TextureUnit.Texture8);
            Gl.BindTexture(TextureTarget.Texture2d, curMap);
            Gl.ActiveTexture(TextureUnit.Texture0);

            LoadUniform1f(loc_uCloudBlend, blend);
            LoadUniform3f(loc_uCloudOffsetPrev, prevOffset);
            LoadUniform3f(loc_uCloudOffsetCur, curOffset);
            LoadUniform1f(loc_uCloudHeight, cloudHeight);
        }

        /// <summary>구름을 그리지 않는다. Bind() 된 상태에서 호출한다.</summary>
        public void DisableCloudMap()
            => LoadUniform1f(loc_uCloudHeight, 0f);

        [Obsolete("셰이더가 lightView/lightProj 를 더 쓰지 않는다 (ShadowBlock UBO 로 대체).")]
        public void LoadLightMatrices(in Matrix4x4f lightView, in Matrix4x4f lightProj) { }

        [Obsolete("셰이더가 lightView2/lightProj2 를 더 쓰지 않는다 (ShadowBlock UBO 로 대체).")]
        public void LoadLightMatrices2(in Matrix4x4f lightView, in Matrix4x4f lightProj) { }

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