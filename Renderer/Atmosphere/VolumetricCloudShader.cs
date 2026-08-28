using Common;
using Geometry;
using OpenGL;
using System;
using System.Runtime.InteropServices;

namespace Renderer
{
    public class VolumetricCloudShader : ShaderProgramBase
    {
        const string VERT = @"\Renderer\Atmosphere\volumetricCloud.vert";
        const string FRAG = @"\Renderer\Atmosphere\volumetricCloud.frag";

        // ── UBO 바인딩 포인트 ────────────────────────────────────
        public const int BINDING_ATMOSPHERE = 2;
        public const int BINDING_CLOUD = 3;

        // ── Sampler / 행렬 uniform 위치 ──────────────────────────
        private int loc_sceneDepth;
        private int loc_historyTex;
        private int loc_lowFreqNoise;
        private int loc_highFreqNoise;
        private int loc_prevVP;

        // ── 프레임 종속 개별 uniform 위치 ────────────────────────
        private int loc_time;
        private int loc_frameIndex;
        private int loc_isFirstFrame;

        // ── UBO 핸들 ─────────────────────────────────────────────
        private uint _uboAtmosphere;
        private uint _uboCloud;

        // ── std140 레이아웃 구조체 ───────────────────────────────

        [StructLayout(LayoutKind.Sequential)]
        public struct AtmosphereData
        {
            public Vertex4f InvWavelength;         // xyz 사용, w 패딩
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
        }

        /// <summary>
        /// 외부 파라미터만 포함. Time / FrameIndex / IsFirstFrame 은
        /// 개별 uniform으로 분리되어 이 구조체에 없다.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct CloudParamData
        {
            public Vertex4f EarthCenter;           // xyz 사용, w 패딩
            public Vertex4f WindDir;               // xyz 사용, w 패딩
            public float AtmosphereInnerRadius;
            public float AtmosphereOuterRadius;
            public float CloudScale;
            public float GlobalCoverage;
            public float CloudSpeed;
            public float Eccentricity;
            public float OversampleFactor;
            public float _pad;                     // std140: float3개+int2개 → 끝 맞춤
            public int SampleCountMin;
            public int SampleCountMax;
        }

        // ── 생성자 ───────────────────────────────────────────────
        public VolumetricCloudShader(string projectPath) : base()
        {
            _name = nameof(VolumetricCloudShader);
            VertFileName = projectPath + VERT;
            FragFileName = projectPath + FRAG;
            InitCompileShader();
            CreateUBOs();
        }

        private void CreateUBOs()
        {
            _uboAtmosphere = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.UniformBuffer, _uboAtmosphere);
            Gl.BufferData(BufferTarget.UniformBuffer,
                (uint)Marshal.SizeOf<AtmosphereData>(),
                IntPtr.Zero, BufferUsage.StaticDraw);   // 1회 업로드 → StaticDraw

            _uboCloud = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.UniformBuffer, _uboCloud);
            Gl.BufferData(BufferTarget.UniformBuffer,
                (uint)Marshal.SizeOf<CloudParamData>(),
                IntPtr.Zero, BufferUsage.DynamicDraw);

            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
        }

        protected override void BindAttributes() { }

        protected override void GetAllUniformLocations()
        {
            // Sampler
            loc_sceneDepth = GetUniformLocation("uSceneDepth");
            loc_historyTex = GetUniformLocation("uHistoryTex");
            loc_lowFreqNoise = GetUniformLocation("uLowFreqNoise");
            loc_highFreqNoise = GetUniformLocation("uHighFreqNoise");

            // 행렬
            loc_prevVP = GetUniformLocation("uPrevVP");

            // 프레임 종속 개별 uniform
            loc_time = GetUniformLocation("uTime");
            loc_frameIndex = GetUniformLocation("uFrameIndex");
            loc_isFirstFrame = GetUniformLocation("uIsFirstFrame");
        }

        // ── UBO 업로드 ───────────────────────────────────────────

        /// <summary>물리 상수. 생성자에서 1회만 호출한다.</summary>
        public void UploadAtmosphere(AtmosphereData data)
        {
            Gl.BindBufferBase(BufferTarget.UniformBuffer, BINDING_ATMOSPHERE, _uboAtmosphere);
            Gl.BindBuffer(BufferTarget.UniformBuffer, _uboAtmosphere);
            Gl.BufferSubData(BufferTarget.UniformBuffer, IntPtr.Zero,
                (uint)Marshal.SizeOf<AtmosphereData>(), data);
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
        }

        /// <summary>외부 파라미터. dirty 시에만 호출한다.</summary>
        public void UploadCloudParam(CloudParamData data)
        {
            Gl.BindBufferBase(BufferTarget.UniformBuffer, BINDING_CLOUD, _uboCloud);
            Gl.BindBuffer(BufferTarget.UniformBuffer, _uboCloud);
            Gl.BufferSubData(BufferTarget.UniformBuffer, IntPtr.Zero,
                (uint)Marshal.SizeOf<CloudParamData>(), data);
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
        }

        // ── 프레임 종속 개별 uniform ─────────────────────────────

        /// <summary>매 프레임 호출.</summary>
        public void SetTime(float v) => Gl.Uniform1(loc_time, v);
        public void SetFrameIndex(int v) => Gl.Uniform1(loc_frameIndex, v);
        public void SetIsFirstFrame(int v) => Gl.Uniform1(loc_isFirstFrame, v);

        // ── Sampler 바인딩 ───────────────────────────────────────
        public void LoadSceneDepth(uint texId)
        {
            Gl.Uniform1(loc_sceneDepth, 0);
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        public void LoadHistoryTex(uint texId)
        {
            Gl.Uniform1(loc_historyTex, 1);
            Gl.ActiveTexture(TextureUnit.Texture1);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        public void LoadLowFreqNoise(uint texId)
        {
            Gl.Uniform1(loc_lowFreqNoise, 2);
            Gl.ActiveTexture(TextureUnit.Texture2);
            Gl.BindTexture(TextureTarget.Texture3d, texId);
        }

        public void LoadHighFreqNoise(uint texId)
        {
            Gl.Uniform1(loc_highFreqNoise, 3);
            Gl.ActiveTexture(TextureUnit.Texture3);
            Gl.BindTexture(TextureTarget.Texture3d, texId);
        }

        public void LoadPrevVP(Matrix4x4f prevVP) => LoadUniformMatrix4(loc_prevVP, prevVP);

        // ── 텍스처 언바인드 ──────────────────────────────────────
        /// <summary>다음 프레임 텍스처 바인딩 충돌 방지용 언바인드</summary>
        public void UnbindTextures()
        {
            for (int unit = 0; unit < 4; unit++)
            {
                Gl.ActiveTexture(TextureUnit.Texture0 + unit);
                Gl.BindTexture(TextureTarget.Texture2d, 0);
                Gl.BindTexture(TextureTarget.Texture3d, 0);
            }
            Gl.ActiveTexture(TextureUnit.Texture0);
        }

        // ── Dispose ──────────────────────────────────────────────
        public override void Dispose()
        {
            if (_uboAtmosphere != 0) { Gl.DeleteBuffers(_uboAtmosphere); _uboAtmosphere = 0; }
            if (_uboCloud != 0) { Gl.DeleteBuffers(_uboCloud); _uboCloud = 0; }
            base.Dispose();
        }
    }
}