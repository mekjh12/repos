using Common;
using Occlusion;
using OpenGL;
using System;
using System.Runtime.InteropServices;

namespace Terrain
{
    public class TerrainGpuCuller : GpuHiZCullerBase
    {
        // ================================================================
        // 구조체 정의
        // ================================================================

        /// <summary>
        /// Compute Shader 입력용 AABB 데이터 (std430 레이아웃)
        /// vec4 x 2 = 32bytes
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct AabbData
        {
            public float MinX, MinY, MinZ;
            public float TileX;     // 패딩 겸 타일X 좌표
            public float MaxX, MaxY, MaxZ;
            public float TileY;     // 패딩 겸 타일Y 좌표
        }

        /// <summary>
        /// Indirect Draw 커맨드 구조체
        /// glMultiDrawElementsIndirect 표준 레이아웃 = 20bytes
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct DrawCommand
        {
            public uint Count;          // 인덱스 수
            public uint InstanceCount;  // 0=컬링, 1=렌더링
            public uint FirstIndex;     // 0 고정
            public int BaseVertex;     // 0 고정
            public uint BaseInstance;   // 타일 인덱스
        }

        // 타일별 유니폼 데이터 SSBO (월드 행렬, 텍스처 ID 등)
        // Vertex Shader에서 gl_BaseInstance로 인덱싱
        [StructLayout(LayoutKind.Sequential)]
        private struct TileUniformData
        {
            public float WorldMatrixRow0X, WorldMatrixRow0Y, WorldMatrixRow0Z, WorldMatrixRow0W;
            public float WorldMatrixRow1X, WorldMatrixRow1Y, WorldMatrixRow1Z, WorldMatrixRow1W;
            public float WorldMatrixRow2X, WorldMatrixRow2Y, WorldMatrixRow2Z, WorldMatrixRow2W;
            public float WorldMatrixRow3X, WorldMatrixRow3Y, WorldMatrixRow3Z, WorldMatrixRow3W;
            public float AabbMinZ;
            public float AabbMaxZ;
            public uint HeightMapTexId;
            public uint NormalMapTexId;
            public uint FeatureMapTexId;
            public uint Padding0;
            public uint Padding1;
            public uint Padding2;
        }

        // ================================================================
        // 상수
        // ================================================================

        private const int TILE_COUNT = 49;

        // VAO 타입별 커맨드 수
        // [0]=고해상도 9개
        // [1]=저해상도 외곽 28개
        // [2~5]=저해상도 인접 각 3개
        private static readonly int[] COMMAND_COUNTS = { 9, 28, 3, 3, 3, 3 };

        // ================================================================
        // 멤버 변수
        // ================================================================

        private TerrainStreamingManager _streamingManager;

        private uint _vaoHigh;
        private uint[] _vaoLow = new uint[5];
        private uint _iboHigh;
        private uint[] _iboLow = new uint[5];
        private int _countHigh;
        private int[] _countLow = new int[5];

        private HiZCullComputeShader _computeShader;

        private uint _visibilityBuffer;     // GPU→CPU 결과 버퍼 (49비트)
        private uint[] _visibilityResult = new uint[2];  // 64비트면 충분 (49개)

        // ================================================================
        // 생성자
        // ================================================================

        public TerrainGpuCuller(
            TerrainStreamingManager streamingManager,
            HierarchyZBuffer hiZBuffer,
            uint vaoHigh, uint[] vaoLow,
            uint iboHigh, uint[] iboLow,
            int countHigh, int[] countLow)
            : base(hiZBuffer)
        {
            _streamingManager = streamingManager;
            _vaoHigh = vaoHigh;
            _vaoLow = vaoLow;
            _iboHigh = iboHigh;
            _iboLow = iboLow;
            _countHigh = countHigh;
            _countLow = countLow;

            InitAABBSsbo();
            InitCommandSsbos();
            InitComputeShader();

            Console.WriteLine("[TerrainGpuCuller] 초기화 완료");
        }

        // ================================================================
        // 초기화
        // ================================================================

        protected override void InitAABBSsbo()
        {
            _aabbSsbo = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _aabbSsbo);
            Gl.BufferData(
                BufferTarget.ShaderStorageBuffer,
                (uint)(TILE_COUNT * Marshal.SizeOf<AabbData>()),
                IntPtr.Zero,
                BufferUsage.DynamicDraw);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);

            InitVisibilityBuffer();

            Console.WriteLine($"[TerrainGpuCuller] AABB SSBO 생성: " +
                              $"{TILE_COUNT}개 " +
                              $"({TILE_COUNT * Marshal.SizeOf<AabbData>()}bytes)");
        }

        private void InitVisibilityBuffer()
        {
            _visibilityBuffer = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _visibilityBuffer);
            Gl.BufferData(
                BufferTarget.ShaderStorageBuffer,
                (uint)(2 * sizeof(uint)),   // uint 2개 = 64비트
                IntPtr.Zero,
                BufferUsage.DynamicRead);   // CPU가 읽으므로 DynamicRead
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
        }

        protected override void InitCommandSsbos()
        {
            _commandSsbos = new uint[COMMAND_COUNTS.Length];
            Gl.GenBuffers(_commandSsbos);

            for (int i = 0; i < COMMAND_COUNTS.Length; i++)
            {
                Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, _commandSsbos[i]);
                Gl.BufferData(
                    BufferTarget.DrawIndirectBuffer,
                    (uint)(COMMAND_COUNTS[i] * Marshal.SizeOf<DrawCommand>()),
                    IntPtr.Zero,
                    BufferUsage.DynamicDraw);

                Console.WriteLine($"[TerrainGpuCuller] CommandSsbo[{i}] 생성: " +
                                  $"{COMMAND_COUNTS[i]}개 커맨드");
            }

            Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
        }

        protected override void InitComputeShader()
        {
            _computeShader = new HiZCullComputeShader(StrRes.PROJECT_PATH);
            Console.WriteLine("[TerrainGpuCuller] Compute Shader 초기화 완료");
        }
        protected override void BindComputeShader(Matrix4x4f vp, Matrix4x4f view)
        {
            _computeShader.Bind();

            // 유니폼 설정
            _computeShader.LoadVP(vp);
            _computeShader.LoadTileCount(TILE_COUNT);
            _computeShader.LoadHighCount(9);
            _computeShader.LoadOriginTile(
                _streamingManager.CurrentTileX,
                _streamingManager.CurrentTileY);

            // HZB 텍스처 바인딩
            _computeShader.LoadHZBTextures(
                _hiZBuffer.HiZTexture,
                _hiZBuffer.Levels,
                _hiZBuffer.Width,
                _hiZBuffer.Height);

            // AABB SSBO → binding 0
            Gl.BindBufferBase( BufferTarget.ShaderStorageBuffer, 0, _aabbSsbo);

            // DrawCommand SSBO → binding 1~6
            for (int i = 0; i < _commandSsbos.Length; i++)
                Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, (uint)(i + 1), _commandSsbos[i]);

            // binding 7에 추가
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, 7, _visibilityBuffer);

            // 매 프레임 초기화 (이전 결과 클리어)
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _visibilityBuffer);
            uint[] zeros = { 0u, 0u };
            Gl.BufferSubData(BufferTarget.ShaderStorageBuffer,
                IntPtr.Zero, (uint)(2 * sizeof(uint)), zeros);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
        }

        public bool IsTileVisible(int tileIdx)
        {
            uint wordIdx = (uint)tileIdx / 32u;
            uint bitIdx = (uint)tileIdx % 32u;
            return (_visibilityResult[wordIdx] & (1u << (int)bitIdx)) != 0;
        }

        public void ReadVisibilityResult()
        {
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _visibilityBuffer);
            Gl.GetBufferSubData(
                BufferTarget.ShaderStorageBuffer,
                IntPtr.Zero,
                (uint)(2 * sizeof(uint)),
                _visibilityResult);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
        }

        protected override void DispatchCompute()
        {
            uint groups = (uint)((TILE_COUNT + 63) / 64);  // = 1 (49개는 64개 미만)
            Gl.DispatchCompute(groups, 1, 1);

            _computeShader.Unbind();
        }

        // ================================================================
        // 외부 인터페이스
        // ================================================================

        public override void UpdateAABBs()
        {
            int tileRadius = _streamingManager.LowTileRadius;  // 3
            int originX = _streamingManager.CurrentTileX;
            int originY = _streamingManager.CurrentTileY;

            AabbData[] aabbs = new AabbData[TILE_COUNT];
            int idx = 0;

            for (int dx = -tileRadius; dx <= tileRadius; dx++)
            {
                for (int dy = -tileRadius; dy <= tileRadius; dy++)
                {
                    int tx = originX + dx;
                    int ty = originY + dy;
                    AABB3f aabb = _streamingManager.GetTileAABB(tx, ty);

                    aabbs[idx++] = new AabbData
                    {
                        MinX = aabb.Min.x,
                        MinY = aabb.Min.y,
                        MinZ = aabb.Min.z,
                        TileX = tx,
                        MaxX = aabb.Max.x,
                        MaxY = aabb.Max.y,
                        MaxZ = aabb.Max.z,
                        TileY = ty,
                    };
                }
            }

            // SSBO 업로드
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, _aabbSsbo);
            Gl.BufferSubData(
                BufferTarget.ShaderStorageBuffer,
                IntPtr.Zero,
                (uint)(TILE_COUNT * Marshal.SizeOf<AabbData>()),
                aabbs);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);

            Console.WriteLine($"[TerrainGpuCuller] AABB 업로드: 중심({originX},{originY})");
        }

        public override void DrawAll()
        {
            DrawHigh();
            for (int i = 0; i < 5; i++)
                DrawLow(i);
        }

        private void DrawHigh() { /* 6단계 */ }

        private void DrawLow(int typeIdx) { /* 6단계 */ }

        public override void Dispose()
        {
            base.Dispose();
            if (_visibilityBuffer != 0) Gl.DeleteBuffers(_visibilityBuffer);
        }
    }
}