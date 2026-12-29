using System;

namespace Terrain.Streamer
{
    /// <summary>
    /// # 넓은 땅의 높이 (ElevationGrid)
    /// `mid_elev_low.pack` 의 타일을 이어 붙여 32 m 간격의 높이를 한 장으로 읽는다. 안개의 바닥 지도와 산의 그림자가 쓴다
    ///
    /// - 타일이 없는 곳은 `NaN` 이다
    /// > 파일만 읽으므로 백그라운드에서 부를 수 있다
    /// </summary>
    public static class ElevationGrid
    {
        public const int CELL = 32;                         // 칸의 간격 (m)
        public const int TILE_CELLS = 32;                   // 고도 타일 한 변의 칸 수
        private const int TILE_PIXELS = TILE_CELLS + 1;     // 고도 타일 한 변의 텍셀 수. 끝의 한 줄은 옆 타일과 겹친다

        /// <summary>
        /// 높이를 읽는다. 값은 아래 줄부터 `tiles * TILE_CELLS` 개씩이다.
        /// </summary>
        /// <param name="elevation">`mid_elev_low.pack`</param>
        /// <param name="tileX">왼쪽 아래 타일 X</param>
        /// <param name="tileY">왼쪽 아래 타일 Y</param>
        /// <param name="tiles">한 변의 타일 수</param>
        public static float[] Read(TilePackReader elevation, int tileX, int tileY, int tiles)
        {
            if (elevation == null) throw new ArgumentNullException(nameof(elevation));

            int side = tiles * TILE_CELLS;
            float[] ground = new float[side * side];
            for (int i = 0; i < ground.Length; i++) ground[i] = float.NaN;

            float[] heights = new float[TILE_PIXELS * TILE_PIXELS];
            byte[] bytes = new byte[Math.Max(elevation.TileBytes, heights.Length * sizeof(float))];
            for (int ty = 0; ty < tiles; ty++)
            {
                for (int tx = 0; tx < tiles; tx++)
                {
                    if (!elevation.HasTile(tileX + tx, tileY + ty) || !elevation.TryRead(tileX + tx, tileY + ty, bytes)) continue;

                    Buffer.BlockCopy(bytes, 0, heights, 0, heights.Length * sizeof(float));
                    for (int y = 0; y < TILE_CELLS; y++)
                        Array.Copy(heights, y * TILE_PIXELS, ground, (ty * TILE_CELLS + y) * side + tx * TILE_CELLS, TILE_CELLS);
                }
            }
            return ground;
        }
    }
}
