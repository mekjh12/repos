using Common;
using Common.Abstractions;
using System.Collections.Generic;
using Terrain.Streamer;

namespace Foliage
{
    /// <summary>
    /// # 나무를 치울 자리 (TreeClearing)
    /// 타일 하나에서 구조물과 비워 둔 땅 때문에 보이지 않아야 할 나무를 가려낸다. `ForestTileBinder` 가 타일을 구울 때 쓴다
    ///
    /// | 나무 | 치우는 곳 |
    /// |---|---|
    /// | 숲의 나무 | 집에서 2.5 m, 담장과 살림에서 0.6 m 안, 흙바닥(마당, 고샅), 그리고 비워 둔 땅(논밭)과 둘레 2 m |
    /// | 손으로 심은 나무, 마을이 심은 나무 | 구조물이 덮은 자리만. 마당에 심은 나무는 남는다 |
    ///
    /// - 흙바닥은 지형이 그리는 것과 같은 그림(`IGroundCover.FillYards`)을 읽는다. 그래서 화면에 흙으로 보이는 곳에서 나무가 없어진다
    ///
    /// > 원본 나무는 고치지 않는다. 구조물을 지우면 다시 나온다
    /// ! 메인 스레드 전용이다. `Collect` 를 부른 타일의 나무만 물어볼 수 있다
    /// </summary>
    internal sealed class TreeClearing
    {
        private const int YARD_PIXELS = Constants.TERRAIN_ZONE_SIZE + 1;        // 흙바닥 그림 한 변의 텍셀 수 (1 m 간격, 양 끝 포함)
        private const byte SOIL_THRESHOLD = 128;                                // 흙이 이만큼 드러난 곳부터 나무를 치운다 (0 ~ 255). 지형 셰이더에서 흙과 풀이 반반인 값

        private const float RESERVED_MARGIN = 2.0f;                             // 비워 둔 땅의 둘레로 더 치우는 거리 (m)

        private readonly List<GroundRect> _treeless = new List<GroundRect>();   // 숲의 나무를 치울 자리 (재사용)
        private readonly List<GroundRect> _bases = new List<GroundRect>();      // 구조물이 덮은 자리 (재사용)
        private readonly byte[] _yard = new byte[YARD_PIXELS * YARD_PIXELS];    // 타일의 흙바닥 그림 (재사용)
        private IReservedArea[] _reserved;                                      // 타일에 닿는 비워 둔 땅 (null = 없음)
        private bool _hasYard;                                                  // 이 타일에 흙바닥이 있는가
        private float _originX;                                                 // 타일의 왼쪽 끝 (월드 X)
        private float _originY;                                                 // 타일의 아래 끝 (월드 Y)

        /// <summary>타일에서 나무를 치울 자리를 모은다. 타일은 존과 같은 칸이다.</summary>
        /// <param name="cover">구조물이 차지한 땅. null 이면 치울 자리가 없다</param>
        /// <param name="land">비워 둔 땅. null 이면 없는 것으로 본다</param>
        /// <param name="tile">구울 타일</param>
        public void Collect(IGroundCover cover, IReservedLand land, TreeTile tile)
        {
            _reserved = land?.FindAreas(tile.Tx, tile.Ty);
            _treeless.Clear();
            _bases.Clear();
            _hasYard = false;
            _originX = tile.OriginX;
            _originY = tile.OriginY;
            if (cover == null || tile.Count == 0) return;

            float half = Constants.TERRAIN_ZONE_SIZE * 0.5f;
            cover.CollectTreeless(tile.Tx, tile.Ty, _treeless);
            cover.CollectBases(_originX + half, _originY + half, half, _bases);
            _hasYard = cover.FillYards(tile.Tx, tile.Ty, _yard, YARD_PIXELS);
        }

        /// <summary>이 나무를 치워야 하는가</summary>
        public bool IsCleared(TreeInstance tree)
        {
            if (tree.Reserved == TreeTile.PLANTED || TreeTile.IsGenerated(tree.Reserved)) return IsInside(_bases, tree.WorldX, tree.WorldY);
            return IsInside(_treeless, tree.WorldX, tree.WorldY) || IsOnSoil(tree.WorldX, tree.WorldY) || IsReserved(tree.WorldX, tree.WorldY);
        }

        /// <summary>비워 둔 땅이나 그 둘레인가</summary>
        private bool IsReserved(float worldX, float worldY)
        {
            if (_reserved == null) return false;
            for (int i = 0; i < _reserved.Length; i++)
                if (_reserved[i].IsNear(worldX, worldY, RESERVED_MARGIN)) return true;
            return false;
        }

        /// <summary>흙바닥 위인가. 가장 가까운 텍셀을 본다</summary>
        private bool IsOnSoil(float worldX, float worldY)
        {
            if (!_hasYard) return false;

            int x = (int)(worldX - _originX + 0.5f), y = (int)(worldY - _originY + 0.5f);
            if (x < 0 || y < 0 || x >= YARD_PIXELS || y >= YARD_PIXELS) return false;
            return _yard[y * YARD_PIXELS + x] >= SOIL_THRESHOLD;
        }

        /// <summary>사각형 가운데 하나에라도 들어 있는가</summary>
        private static bool IsInside(List<GroundRect> rects, float x, float y)
        {
            for (int i = 0; i < rects.Count; i++)
                if (rects[i].Contains(x, y)) return true;
            return false;
        }
    }
}