using Common;
using OpenGL;
using System;
using System.Runtime.InteropServices;

namespace Renderer
{
    /// <summary>
    /// 구름 지도의 타일 하나를 굽는 컴퓨트 셰이더.
    /// - 밀도와 레이마칭은 `inc_cloud.glsl`, 방향과 UV 의 변환은 `inc_cloud_map.glsl` 에 있다
    /// </summary>
    public class CloudMapShader : ShaderProgramBase
    {
        const string COMPUTE_FILE = @"\Renderer\Atmosphere\cloudMap.comp";
        const int LOCAL_SIZE = 8;       // cloudMap.comp 의 local_size 와 같은 값

        /// <summary>
        /// 구름 파라미터. `inc_cloud.glsl` 의 CloudBlock 과 1:1 (std140, 80 바이트).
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
            public float PixelAngle;               // 구름 지도 한 텍셀의 각도 (rad)
            public int SampleCountMin;             // 최소 샘플 수
            public int SampleCountMax;             // 최대 샘플 수
            public int Pad0;                       // std140 패딩
            public int Pad1;                       // std140 패딩
            public int Pad2;                       // std140 패딩
        }

        private int loc_lowFreqNoise;    // uLowFreqNoise
        private int loc_highFreqNoise;   // uHighFreqNoise
        private int loc_time;            // uTime
        private int loc_tileOffset;      // uTileOffset
        private int loc_capturePos;      // uCapturePos
        private int loc_sunDir;          // uSunDir
        private int loc_sunRadiance;     // uSunRadiance
        private int loc_skyAmbient;      // uSkyAmbient
        private uint _uboCloud;          // CloudBlock UBO

        public CloudMapShader(string projectPath) : base()
        {
            _name = nameof(CloudMapShader);
            ComputeFileName = projectPath + COMPUTE_FILE;
            InitCompileShader();
            CreateUBO();
        }

        /// <summary>구름 파라미터를 올린다. 새 지도를 굽기 시작할 때 부른다.</summary>
        public void UploadCloudParam(CloudParamData data)
        {
            Gl.BindBuffer(BufferTarget.UniformBuffer, _uboCloud);
            Gl.BufferSubData(BufferTarget.UniformBuffer, IntPtr.Zero,
                (uint)Marshal.SizeOf<CloudParamData>(), data);
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
        }

        /// <summary>구름 UBO 를 묶는다. 굽기 직전마다 부른다.</summary>
        public void BindCloudUBO()
            => Gl.BindBufferBase(BufferTarget.UniformBuffer, UboBindings.Cloud, _uboCloud);

        /// <summary>굽기를 시작할 때의 카메라 위치, 시간, 빛.</summary>
        public void LoadCapture(Vertex3f cameraPos, float time, Vertex3f sunDir, Vertex3f sunRadiance, Vertex3f skyAmbient)
        {
            LoadUniform3f(loc_capturePos, cameraPos);
            LoadUniform1f(loc_time, time);
            LoadUniform3f(loc_sunDir, sunDir);
            LoadUniform3f(loc_sunRadiance, sunRadiance);
            LoadUniform3f(loc_skyAmbient, skyAmbient);
        }

        /// <summary>3D 노이즈 두 장을 텍스처 유닛 0, 1 에 묶는다.</summary>
        public void LoadNoise(uint lowFreqTexture, uint highFreqTexture)
        {
            LoadUniform1i(loc_lowFreqNoise, 0);
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture3d, lowFreqTexture);

            LoadUniform1i(loc_highFreqNoise, 1);
            Gl.ActiveTexture(TextureUnit.Texture1);
            Gl.BindTexture(TextureTarget.Texture3d, highFreqTexture);
        }

        /// <summary>지도의 (x, y) 텍셀부터 size x size 만큼 굽는다. size 는 8 의 배수.</summary>
        public void DispatchArea(uint cloudMap, int x, int y, int size)
        {
            LoadUniform2i(loc_tileOffset, x, y);
            Gl.BindImageTexture(0, cloudMap, 0, false, 0, BufferAccess.WriteOnly, InternalFormat.Rgba16f);

            uint groups = (uint)(size / LOCAL_SIZE);
            Gl.DispatchCompute(groups, groups, 1);
        }

        /// <summary>노이즈 텍스처를 푼다. 다음 패스와 섞이지 않게 한다.</summary>
        public void UnbindTextures()
        {
            Gl.ActiveTexture(TextureUnit.Texture1);
            Gl.BindTexture(TextureTarget.Texture3d, 0);
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture3d, 0);
        }

        public override void Dispose()
        {
            if (_uboCloud != 0) { Gl.DeleteBuffers(_uboCloud); _uboCloud = 0; }
            base.Dispose();
        }

        protected override void BindAttributes() { }

        protected override void GetAllUniformLocations()
        {
            loc_lowFreqNoise = GetUniformLocation("uLowFreqNoise");
            loc_highFreqNoise = GetUniformLocation("uHighFreqNoise");
            loc_time = GetUniformLocation("uTime");
            loc_tileOffset = GetUniformLocation("uTileOffset");
            loc_capturePos = GetUniformLocation("uCapturePos");
            loc_sunDir = GetUniformLocation("uSunDir");
            loc_sunRadiance = GetUniformLocation("uSunRadiance");
            loc_skyAmbient = GetUniformLocation("uSkyAmbient");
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