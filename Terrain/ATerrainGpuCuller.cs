using Common;
using System;
namespace Terrain
{
    public class TerrainGpuCuller : GpuIndirectDrawBase
    {
        // ── 상수 ──────────────────────────────────────
        private const float TileSize = 1024f;
        private const int GridRadius = 3;       // ±3 → 7×7
        private const int TileCount = 49;       // 7×7
        
        // ── 현재 중심 타일 (정수 그리드 좌표) ──────────
        private int _centerTileX;
        private int _centerTileZ;

        private readonly int[] _commandCounts = new int[] { 9, 28, 3, 3, 3, 3 };


        // ── 생성자 ─────────────────────────────────────
        public TerrainGpuCuller()
        {

        }


        protected override void InitComputePass()
        {
            throw new NotImplementedException();
        }

        protected override void InitRenderPass()
        {
            throw new NotImplementedException();
        }

        protected override void DisposeManagedResources()
        {
            throw new NotImplementedException();
        }
    }
}