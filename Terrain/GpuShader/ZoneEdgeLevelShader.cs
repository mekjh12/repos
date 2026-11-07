using Common;
using OpenGL;

namespace Terrain
{
    /// <summary>
    /// 근거리 존 엣지 레벨 맵 빌드 컴퓨트 셰이더.
    /// <para>
    /// 존 내부 공유 변(16×16 셀 경계)마다 양쪽 셀의 변 오차를 합산해
    /// 더 거친 쪽(더 낮은 레벨)을 16×16 RGBA8 텍스처에 기록한다.
    /// 존 로드 후 1회만 실행한다.
    /// </para>
    /// <para>
    /// 결과는 TCS 에서 <c>max(distLevel, edgeLevel)</c> 형태로
    /// Outer 테셀 레벨의 하한으로 쓰인다.
    /// 자세한 인코딩은 zone_edge_level.comp 머리말 참고.
    /// </para>
    /// </summary>
    public class ZoneEdgeLevelShader : ShaderProgramBase
    {
        const string COMPUTE_FILE = @"\Terrain\GpuShader\zone_edge_level.comp";

        /// <summary>엣지 레벨 맵 한 변 크기 (셀 16개 경계)</summary>
        public const int MAP_SIZE = 16;

        private int loc_uElevHandle;

        public ZoneEdgeLevelShader(string projectPath) : base()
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

        /// <summary>엣지 레벨 맵 텍스처(RGBA8 16×16, NEAREST)를 만든다. 풀 생성용.</summary>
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
        /// 존 고도맵으로 엣지 레벨 맵을 굽는다.
        /// 호출 후 바로 TCS 에서 읽어도 되도록 텍스처 페치 배리어까지 건다.
        /// bindless 핸들 발급(MakeResident)은 이 호출 뒤에 할 것.
        /// </summary>
        /// <param name="elevHandle">존 고도맵 bindless 핸들 (상주 상태)</param>
        /// <param name="edgeTex">결과를 쓸 엣지 레벨 맵 텍스처</param>
        public void Build(ulong elevHandle, uint edgeTex)
        {
            Bind();
            LoadUniformHandle(loc_uElevHandle, elevHandle);

            Gl.BindImageTexture(0, edgeTex, 0, false, 0,
                BufferAccess.WriteOnly, InternalFormat.Rgba8);

            Gl.DispatchCompute((uint)MAP_SIZE, (uint)MAP_SIZE, 1);

            Gl.MemoryBarrier(MemoryBarrierMask.TextureFetchBarrierBit
                           | MemoryBarrierMask.ShaderImageAccessBarrierBit);

            Unbind();
        }
    }
}