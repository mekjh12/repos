using Common;
using OpenGL;

namespace Terrain
{
    /// <summary>
    /// 근거리 존 오차 맵 빌드 컴퓨트 셰이더.
    /// <para>
    /// 존 고도맵(257×257)을 16×16 셀로 나눠, 셀별 테셀 레벨 상한(Inner / 아래변 / 왼변)을
    /// 17×17 RGBA8 텍스처에 기록한다. 존 로드 후 1회만 실행한다.
    /// </para>
    /// <para>
    /// 결과는 TCS 에서 <c>min(거리 레벨, 상한)</c> 으로 쓰인다.
    /// 자세한 인코딩은 zone_error_map.comp 머리말 참고.
    /// </para>
    /// </summary>
    public class ZoneErrorMapShader : ShaderProgramBase
    {
        const string COMPUTE_FILE = @"\Terrain\GpuShader\zone_error_map.comp";

        /// <summary>오차 맵 한 변 크기 (셀 16 + 경계 1)</summary>
        public const int MAP_SIZE = 17;

        private int loc_uElevHandle;

        public ZoneErrorMapShader(string projectPath) : base()
        {
            _name = GetType().Name;
            ComputeFileName = projectPath + COMPUTE_FILE;
            InitCompileShader();
        }

        protected override void GetAllUniformLocations()
        {
            loc_uElevHandle = GetUniformLocation("uElevHandle");
        }

        protected override void BindAttributes() { }

        /// <summary>오차 맵 텍스처(RGBA8 17×17, NEAREST)를 만든다. 풀 생성용.</summary>
        public static uint CreateMapTexture()
        {
            uint texId = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, texId);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, Gl.NEAREST);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, Gl.NEAREST);
            Gl.TexStorage2D(TextureTarget.Texture2d, 1, InternalFormat.Rgba8, MAP_SIZE, MAP_SIZE);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            return texId;
        }

        /// <summary>
        /// 존 고도맵으로 오차 맵을 굽는다.
        /// 호출 후 바로 TCS 에서 읽어도 되도록 텍스처 페치 배리어까지 건다.
        /// bindless 핸들 발급(MakeResident)은 이 호출 뒤에 할 것.
        /// </summary>
        /// <param name="elevHandle">존 고도맵 bindless 핸들 (상주 상태)</param>
        /// <param name="errorTex">결과를 쓸 오차 맵 텍스처</param>
        public void Build(ulong elevHandle, uint errorTex)
        {
            Bind();
            LoadUniformHandle(loc_uElevHandle, elevHandle);

            Gl.BindImageTexture(0, errorTex, 0, false, 0,
                BufferAccess.WriteOnly, InternalFormat.Rgba8);

            Gl.DispatchCompute((uint)MAP_SIZE, (uint)MAP_SIZE, 1);

            Gl.MemoryBarrier(MemoryBarrierMask.TextureFetchBarrierBit
                           | MemoryBarrierMask.ShaderImageAccessBarrierBit);

            Unbind();
        }
    }
}