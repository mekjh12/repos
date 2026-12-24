using Common;
using OpenGL;
using System;
using System.Runtime.InteropServices;

namespace Renderer
{
    /// <summary>
    /// 볼류메트릭 구름을 저해상도로 그리는 셰이더.
    /// - 구름만 그린다. 하늘색은 디퍼드의 하늘 LUT 가 맡는다
    /// - 밀도와 레이마칭은 `inc_cloud.glsl` 에 있다
    /// - 카메라와 조명 UBO 는 다른 셰이더와 함께 쓴다 (`UboBindings`)
    /// </summary>
    public class VolumetricCloudShader : ShaderProgramBase
    {
        const string VERT = @"\Renderer\Atmosphere\volumetricCloud.vert";
        const string FRAG = @"\Renderer\Atmosphere\volumetricCloud.frag";

        /// <summary>
        /// 구름 파라미터. `inc_cloud.glsl` 의 CloudBlock 과 1:1 (std140, 80 바이트).
        /// 매 프레임 바뀌는 값(시간, 프레임 번호)은 여기 두지 않고 개별 유니폼으로 올린다.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct CloudParamData
        {
            public Vertex4f EarthCenter;           // 지구 중심 (xyz, w 패딩)
            public Vertex4f WindDir;               // 바람 방향 (xyz, w 패딩)
            public float AtmosphereInnerRadius;    // 구름층 하단 반경 (m)
            public float AtmosphereOuterRadius;    // 구름층 상단 반경 (m)
            public float CloudScale;               // 노이즈 스케일
            public float GlobalCoverage;           // 구름 양
            public float CloudSpeed;               // 바람 속도 (m/s)
            public float Eccentricity;             // 앞쪽 산란의 비대칭 계수
            public float OversampleFactor;         // 화면보다 넓게 그리는 배율
            public float PixelAngle;               // 구름 버퍼 한 픽셀의 각도 (rad)
            public int SampleCountMin;             // 최소 샘플 수
            public int SampleCountMax;             // 최대 샘플 수
            public int Pad0;                       // std140 패딩
            public int Pad1;                       // std140 패딩
        }

        private int loc_historyTex;      // uHistoryTex
        private int loc_lowFreqNoise;    // uLowFreqNoise
        private int loc_highFreqNoise;   // uHighFreqNoise
        private int loc_prevVP;          // uPrevVP
        private int loc_time;            // uTime
        private int loc_frameIndex;      // uFrameIndex
        private int loc_isFirstFrame;    // uIsFirstFrame
        private uint _uboCloud;          // CloudBlock UBO

        public VolumetricCloudShader(string projectPath) : base()
        {
            _name = nameof(VolumetricCloudShader);
            VertFileName = projectPath + VERT;
            FragFileName = projectPath + FRAG;
            InitCompileShader();
            CreateUBO();
        }

        /// <summary>구름 파라미터를 올린다. 값이 바뀌었을 때만 부른다.</summary>
        public void UploadCloudParam(CloudParamData data)
        {
            Gl.BindBuffer(BufferTarget.UniformBuffer, _uboCloud);
            Gl.BufferSubData(BufferTarget.UniformBuffer, IntPtr.Zero,
                (uint)Marshal.SizeOf<CloudParamData>(), data);
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
        }

        /// <summary>구름 UBO 를 묶는다. 그리기 직전마다 부른다.</summary>
        public void BindCloudUBO()
            => Gl.BindBufferBase(BufferTarget.UniformBuffer, UboBindings.Cloud, _uboCloud);

        public void SetTime(float v) => Gl.Uniform1(loc_time, v);
        public void SetFrameIndex(int v) => Gl.Uniform1(loc_frameIndex, v);
        public void SetIsFirstFrame(int v) => Gl.Uniform1(loc_isFirstFrame, v);

        public void LoadPrevVP(Matrix4x4f prevVP) => LoadUniformMatrix4(loc_prevVP, prevVP);

        public void LoadHistoryTex(uint texId)
        {
            Gl.Uniform1(loc_historyTex, 0);
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, texId);
        }

        public void LoadLowFreqNoise(uint texId)
        {
            Gl.Uniform1(loc_lowFreqNoise, 1);
            Gl.ActiveTexture(TextureUnit.Texture1);
            Gl.BindTexture(TextureTarget.Texture3d, texId);
        }

        public void LoadHighFreqNoise(uint texId)
        {
            Gl.Uniform1(loc_highFreqNoise, 2);
            Gl.ActiveTexture(TextureUnit.Texture2);
            Gl.BindTexture(TextureTarget.Texture3d, texId);
        }

        /// <summary>이 셰이더가 묶은 텍스처를 푼다. 다음 패스와 섞이지 않게 한다.</summary>
        public void UnbindTextures()
        {
            Gl.ActiveTexture(TextureUnit.Texture2);
            Gl.BindTexture(TextureTarget.Texture3d, 0);
            Gl.ActiveTexture(TextureUnit.Texture1);
            Gl.BindTexture(TextureTarget.Texture3d, 0);
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
        }

        public override void Dispose()
        {
            if (_uboCloud != 0) { Gl.DeleteBuffers(_uboCloud); _uboCloud = 0; }
            base.Dispose();
        }

        protected override void BindAttributes() { }

        protected override void GetAllUniformLocations()
        {
            loc_historyTex = GetUniformLocation("uHistoryTex");
            loc_lowFreqNoise = GetUniformLocation("uLowFreqNoise");
            loc_highFreqNoise = GetUniformLocation("uHighFreqNoise");
            loc_prevVP = GetUniformLocation("uPrevVP");
            loc_time = GetUniformLocation("uTime");
            loc_frameIndex = GetUniformLocation("uFrameIndex");
            loc_isFirstFrame = GetUniformLocation("uIsFirstFrame");
        }

        private void CreateUBO()
        {
            _uboCloud = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.UniformBuffer, _uboCloud);
            Gl.BufferData(BufferTarget.UniformBuffer,
                (uint)Marshal.SizeOf<CloudParamData>(),
                IntPtr.Zero, BufferUsage.DynamicDraw);
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
        }
    }
}