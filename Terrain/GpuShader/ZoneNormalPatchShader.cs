using Common;
using OpenGL;
using Terrain.Edit;

namespace Terrain
{
    /// <summary>
    /// 이웃 존 고도맵 핸들 묶음. 없는 방향은 0.
    /// 법선 계산이 존 가장자리 텍셀에서 이웃 존의 안쪽 텍셀을 읽는 데 쓴다.
    /// </summary>
    public struct ZoneNeighborHandles
    {
        public ulong Left;      // 왼쪽 존 (zx-1)
        public ulong Right;     // 오른쪽 존 (zx+1)
        public ulong Down;      // 아래 존 (zy-1)
        public ulong Up;        // 위 존 (zy+1)
    }

    /// <summary>
    /// 근거리 존 법선 부분 패치 컴퓨트 셰이더 래퍼.
    /// <para>
    /// 존 고도맵(R32f 257×257)에서 지정한 사각형의 법선만 다시 계산해
    /// 존 법선 텍스처(RGBA8 257×257)에 덮어쓴다. 알파는 보존한다.
    /// </para>
    /// <para>
    /// 고도를 GPU 에 올린 직후 부른다. 호출 뒤 바로 프래그먼트에서 읽어도 되도록
    /// 이미지 접근 / 텍스처 페치 배리어까지 건다.
    /// </para>
    /// </summary>
    public class ZoneNormalPatchShader : ShaderProgramBase
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const string COMPUTE_FILE = @"\Terrain\GpuShader\zone_normal_patch.comp";   // 컴퓨트 셰이더 파일
        private const int GROUP_SIZE = 8;               // 워크그룹 한 변 (셰이더 local_size 와 같아야 한다)
        private const float TEXEL_SPACING = 1.0f;       // 텍셀 간격 (m) = 존 크기 256 / 256

        // ── 멤버 ─────────────────────────────────────────────────────
        private int loc_uElevHandle;        // 중심 존 고도맵 핸들
        private int loc_uLeftHandle;        // 왼쪽 존 고도맵 핸들
        private int loc_uRightHandle;       // 오른쪽 존 고도맵 핸들
        private int loc_uDownHandle;        // 아래 존 고도맵 핸들
        private int loc_uUpHandle;          // 위 존 고도맵 핸들
        private int loc_uRectMinX;          // 사각형 왼쪽
        private int loc_uRectMinY;          // 사각형 위쪽
        private int loc_uRectWidth;         // 사각형 가로
        private int loc_uRectHeight;        // 사각형 세로
        private int loc_uTexelSpacing;      // 텍셀 간격

        // ── 생성자 ───────────────────────────────────────────────────
        public ZoneNormalPatchShader(string projectPath) : base()
        {
            _name = GetType().Name;
            ComputeFileName = projectPath + COMPUTE_FILE;
            InitCompileShader();
        }

        // ── 공개 함수 ────────────────────────────────────────────────
        /// <summary>
        /// 사각형 영역의 법선을 다시 계산해 법선 텍스처에 쓴다.
        /// 사각형은 존 범위(0~256) 안이어야 한다 (호출하는 쪽에서 Clamp).
        /// </summary>
        /// <param name="elevHandle">중심 존 고도맵 bindless 핸들 (상주 상태, 최신 고도가 올라간 뒤)</param>
        /// <param name="neighbors">이웃 존 고도맵 핸들 (없으면 0)</param>
        /// <param name="normalTex">패치할 법선 텍스처 ID (RGBA8)</param>
        /// <param name="rect">패치할 텍셀 사각형</param>
        public void Patch(ulong elevHandle, in ZoneNeighborHandles neighbors,
            uint normalTex, TexelRect rect)
        {
            if (rect.IsEmpty || normalTex == 0 || elevHandle == 0) return;

            Bind();

            LoadUniformHandle(loc_uElevHandle, elevHandle);
            LoadUniformHandle(loc_uLeftHandle, neighbors.Left);
            LoadUniformHandle(loc_uRightHandle, neighbors.Right);
            LoadUniformHandle(loc_uDownHandle, neighbors.Down);
            LoadUniformHandle(loc_uUpHandle, neighbors.Up);

            LoadUniform1i(loc_uRectMinX, rect.MinX);
            LoadUniform1i(loc_uRectMinY, rect.MinY);
            LoadUniform1i(loc_uRectWidth, rect.Width);
            LoadUniform1i(loc_uRectHeight, rect.Height);
            LoadUniform1f(loc_uTexelSpacing, TEXEL_SPACING);

            // 알파를 보존하려고 읽기+쓰기로 묶는다
            Gl.BindImageTexture(0, normalTex, 0, false, 0,
                BufferAccess.ReadWrite, InternalFormat.Rgba8);

            uint groupsX = (uint)((rect.Width + GROUP_SIZE - 1) / GROUP_SIZE);
            uint groupsY = (uint)((rect.Height + GROUP_SIZE - 1) / GROUP_SIZE);
            Gl.DispatchCompute(groupsX, groupsY, 1);

            Gl.MemoryBarrier(MemoryBarrierMask.TextureFetchBarrierBit
                           | MemoryBarrierMask.ShaderImageAccessBarrierBit);

            Unbind();
        }

        // ── 비공개 함수 ──────────────────────────────────────────────
        protected override void GetAllUniformLocations()
        {
            loc_uElevHandle = GetUniformLocation("uElevHandle");
            loc_uLeftHandle = GetUniformLocation("uLeftHandle");
            loc_uRightHandle = GetUniformLocation("uRightHandle");
            loc_uDownHandle = GetUniformLocation("uDownHandle");
            loc_uUpHandle = GetUniformLocation("uUpHandle");
            loc_uRectMinX = GetUniformLocation("uRectMinX");
            loc_uRectMinY = GetUniformLocation("uRectMinY");
            loc_uRectWidth = GetUniformLocation("uRectWidth");
            loc_uRectHeight = GetUniformLocation("uRectHeight");
            loc_uTexelSpacing = GetUniformLocation("uTexelSpacing");
        }

        protected override void BindAttributes() { }
    }
}