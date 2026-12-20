using System;

namespace Terrain.Streamer
{
    /// <summary>
    /// # 나무 충돌 질의 (TreeStreamer.Collision)
    /// 캐릭터, NPC, 물리 엔진이 나무와의 충돌을 묻는 창구. 타일마다 붙은 `TreeCellGrid` 를 읽는다
    ///
    /// ## 나무의 모양
    /// - 나무 = 세운 원기둥
    /// - 수평 반지름 = 줄기 반지름 * 스케일
    /// - 세로 구간 = [밑동 높이, 밑동 높이 + 나무 높이 * 스케일]
    ///
    /// ## 함수
    /// | 함수 | 용도 |
    /// |---|---|
    /// | `ResolveCircle` | 캐릭터(세운 원기둥)를 나무 밖으로 민다 |
    /// | `QueryCylinders` | 사각형에 걸친 나무를 세운 원기둥으로 채워 준다 (물리 엔진의 나무 충돌용) |
    ///
    /// ## ResolveCircle 흐름
    /// 1. 캐릭터 둘레(`radius` + 가장 굵은 줄기 반지름)에 걸친 타일을 고른다
    /// 2. 타일마다 `TreeCellGrid` 의 셀에서 나무를 하나씩 검사한다 (`ResolveInTile`)
    /// 3. 세로 구간이 겹치고 수평으로 겹치면 법선 방향으로 겹친 만큼 민다
    /// 4. 더 밀 것이 없을 때까지 최대 `RESOLVE_ITERATIONS` 번 되풀이한다
    ///
    /// ---
    /// > 물리 엔진과 무관하게 동작한다 (엔진은 `QueryCylinders` 만 간접으로 쓴다)
    /// ! 메인 스레드 전용이다
    /// ! 질의 중에는 할당이 없다
    /// ! 데이터가 없는 곳(타일 미로딩, 아직 굽지 않음, 수종 표 없음)은 충돌이 없다
    /// </summary>
    public sealed partial class TreeStreamer
    {
        // ── 상수 ─────────────────────────────────────────────────────
        public const int CYLINDER_STRIDE = 5;       // `QueryCylinders` 출력 배열에서 나무 하나가 차지하는 칸 수 (x, y, 아래 z, 위 z, 반지름)
        private const int RESOLVE_ITERATIONS = 3;   // `ResolveCircle` 이 여러 그루에 끼었을 때 되풀이하는 최대 횟수
        private const float TWO_PI_OVER_256 = (float)(Math.PI * 2.0 / 256.0);   // yaw 바이트(0~255) -> 라디안

        // ── 멤버변수 ─────────────────────────────────────────────────
        private TreeCollisionSpecies _collisionSpecies; // 충돌용 수종 표. null 이면 충돌 없음 (`SetCollisionSpecies` 로 설정)

        // ── 속성 ─────────────────────────────────────────────────────
        /// <summary>충돌용 수종 표 (null 이면 충돌 없음)</summary>
        public TreeCollisionSpecies CollisionSpecies => _collisionSpecies;

        // ── 공개함수 ─────────────────────────────────────────────────
        /// <summary>
        /// 충돌용 수종 표를 설정한다.
        /// - `ForestLoader` 가 부른다
        /// - null 이면 충돌을 끈다
        /// </summary>
        /// <param name="species">충돌용 수종 표</param>
        public void SetCollisionSpecies(TreeCollisionSpecies species)
        {
            _collisionSpecies = species;
        }

        /// <summary>
        /// 캐릭터(세운 원기둥)를 나무 밖으로 민다.
        /// - 메인 스레드에서 이동한 뒤에 부른다
        /// - 여러 그루에 끼었을 때를 위해 `RESOLVE_ITERATIONS` 번까지 되풀이한다
        /// - 수종 표가 없으면 false (충돌 없음)
        ///
        /// > 속도 처리는 부른 쪽이 한다. 부딪혔으면 법선 방향 속도 성분을 지운다
        /// </summary>
        /// <param name="x">캐릭터 월드 X (m)</param>
        /// <param name="y">캐릭터 월드 Y (m)</param>
        /// <param name="footZ">발 높이 (m). NaN 이면 높이 검사를 건너뛴다 (평면 판정)</param>
        /// <param name="height">캐릭터 키 (m)</param>
        /// <param name="radius">캐릭터 반지름 (m)</param>
        /// <param name="hit">결과 (밀려난 위치, 가장 깊이 겹친 나무의 법선과 깊이, 민 횟수). 부딪히지 않았으면 위치는 입력 그대로</param>
        /// <returns>한 그루라도 밀어냈으면 true (`hit.Count` > 0)</returns>
        public bool ResolveCircle(float x, float y, float footZ, float height, float radius, out TreeCollisionHit hit)
        {
            hit = default(TreeCollisionHit);
            hit.X = x;
            hit.Y = y;

            TreeCollisionSpecies sp = _collisionSpecies;
            if (sp == null || sp.MaxTreeRadius <= 0f) return false;

            float reach = radius + sp.MaxTreeRadius;
            bool checkHeight = !float.IsNaN(footZ);

            for (int iter = 0; iter < RESOLVE_ITERATIONS; iter++)
            {
                int before = hit.Count;

                // 지금 위치에서 reach 안에 걸치는 타일 (보통 1~4개)
                GetTileCoord(hit.X - reach, hit.Y - reach, out int tx0, out int ty0);
                GetTileCoord(hit.X + reach, hit.Y + reach, out int tx1, out int ty1);

                for (int ty = ty0; ty <= ty1; ty++)
                    for (int tx = tx0; tx <= tx1; tx++)
                    {
                        if (!TryGetTile((tx, ty), out TreeTile tile)) continue;
                        TreeCellGrid idx = tile.Collision;
                        if (idx == null || !idx.Ready) continue;

                        ResolveInTile(sp, tile, idx, footZ, height, radius, reach, checkHeight, ref hit);
                    }

                if (hit.Count == before) break;   // 이번 바퀴에 민 것이 없으면 끝
            }
            return hit.Count > 0;
        }

        /// <summary>
        /// 월드 (x, y) 사각형에 걸치는 나무를 세운 원기둥으로 `output` 에 채운다. (물리 엔진의 나무 충돌용)
        /// - 한 나무는 float 다섯 개이다: `x, y, 아래 z, 위 z, 반지름` (모두 월드 좌표)
        /// - 아래 z 는 밑동 높이, 위 z 는 밑동 높이 + 나무 높이 * 스케일이다
        /// - `output` 이 가득 차면 거기서 멈춘다
        /// - 사각형에서 완전히 벗어난 나무는 넣지 않는다
        ///
        /// > 한 나무가 차지하는 칸 수는 `CYLINDER_STRIDE` 이다
        /// </summary>
        /// <param name="minX">사각형 최소 x (월드)</param>
        /// <param name="minY">사각형 최소 y (월드)</param>
        /// <param name="maxX">사각형 최대 x (월드)</param>
        /// <param name="maxY">사각형 최대 y (월드)</param>
        /// <param name="output">채울 배열 (길이 / `CYLINDER_STRIDE` 그루까지 들어간다)</param>
        /// <returns>채운 나무 수</returns>
        public int QueryCylinders(float minX, float minY, float maxX, float maxY, float[] output)
        {
            TreeCollisionSpecies sp = _collisionSpecies;
            if (sp == null || sp.MaxTreeRadius <= 0f || output == null) return 0;

            int capacity = output.Length / CYLINDER_STRIDE;
            int count = 0;
            float reach = sp.MaxTreeRadius;

            // 사각형(나무 최대 반지름만큼 넓힌)에 걸치는 타일 범위
            GetTileCoord(minX - reach, minY - reach, out int tx0, out int ty0);
            GetTileCoord(maxX + reach, maxY + reach, out int tx1, out int ty1);

            // 타일마다 셀 격자를 읽어 나무를 채운다
            for (int ty = ty0; ty <= ty1; ty++)
                for (int tx = tx0; tx <= tx1; tx++)
                {
                    if (!TryGetTile((tx, ty), out TreeTile tile)) continue;
                    TreeCellGrid idx = tile.Collision;
                    if (idx == null || !idx.Ready) continue;

                    int cx0 = idx.CellCoord(minX - reach - tile.OriginX), cx1 = idx.CellCoord(maxX + reach - tile.OriginX);
                    int cy0 = idx.CellCoord(minY - reach - tile.OriginY), cy1 = idx.CellCoord(maxY + reach - tile.OriginY);

                    for (int cy = cy0; cy <= cy1; cy++)
                        for (int cx = cx0; cx <= cx1; cx++)
                        {
                            int cell = cy * TreeCellGrid.CELLS_PER_SIDE + cx;
                            int end = idx.CellStart[cell + 1];
                            for (int p = idx.CellStart[cell]; p < end; p++)
                            {
                                int r = sp.DataToRenderer[idx.Species[p]];
                                float trunk = sp.TrunkRadius[r];
                                if (trunk <= 0f) continue;                              // 측정 실패 수종은 충돌 없음

                                float baseZ = idx.BaseZ[p];
                                if (float.IsNaN(baseZ)) continue;                        // 밑동 높이를 아직 모르면 건너뜀

                                float scale = sp.ScaleOf(r, idx.ScaleByte[p] * (1f / 255f));
                                float radius = trunk * scale;

                                // 줄기 중심 (오프셋이 있으면 yaw 로 돌린다)
                                float treeX = tile.OriginX + idx.LocalX[p];
                                float treeY = tile.OriginY + idx.LocalY[p];
                                float ox = sp.TrunkOffsetX[r], oy = sp.TrunkOffsetY[r];
                                if (ox != 0f || oy != 0f)
                                {
                                    float yaw = idx.YawByte[p] * TWO_PI_OVER_256;
                                    float c = (float)Math.Cos(yaw), sn = (float)Math.Sin(yaw);
                                    treeX += (ox * c - oy * sn) * scale;
                                    treeY += (ox * sn + oy * c) * scale;
                                }

                                // 사각형에서 완전히 벗어난 나무는 넣지 않는다
                                if (treeX + radius < minX || treeX - radius > maxX || treeY + radius < minY || treeY - radius > maxY) continue;
                                if (count >= capacity) return count;   // 배열이 가득 차면 멈춘다

                                int k = count * CYLINDER_STRIDE;
                                output[k] = treeX;
                                output[k + 1] = treeY;
                                output[k + 2] = baseZ;
                                output[k + 3] = baseZ + sp.TreeHeight[r] * scale;
                                output[k + 4] = radius;
                                count++;
                            }
                        }
                }

            return count;
        }

        // ── 비공개함수 ───────────────────────────────────────────────
        /// <summary>
        /// 타일 하나에서 `hit` 위치 둘레 셀의 나무를 검사하며 `hit` 위치를 밀어낸다.
        /// - 세로 구간이 겹치지 않는 나무는 건너뛴다 (캐릭터 머리끝이 밑동 이하이거나 발이 꼭대기 이상일 때)
        /// - 정확히 겹쳐 방향을 정할 수 없으면 +X 방향으로 민다
        /// - 밀 때마다 `hit.Count` 를 올리고, 가장 깊이 겹친 값(`Penetration`)과 그때의 법선을 남긴다
        /// </summary>
        private static void ResolveInTile(TreeCollisionSpecies sp, TreeTile tile, TreeCellGrid idx,
            float footZ, float height, float radius, float reach, bool checkHeight, ref TreeCollisionHit hit)
        {
            float localX = hit.X - tile.OriginX;
            float localY = hit.Y - tile.OriginY;

            int cx0 = idx.CellCoord(localX - reach), cx1 = idx.CellCoord(localX + reach);
            int cy0 = idx.CellCoord(localY - reach), cy1 = idx.CellCoord(localY + reach);

            for (int cy = cy0; cy <= cy1; cy++)
                for (int cx = cx0; cx <= cx1; cx++)
                {
                    int cell = cy * TreeCellGrid.CELLS_PER_SIDE + cx;
                    int end = idx.CellStart[cell + 1];
                    for (int p = idx.CellStart[cell]; p < end; p++)
                    {
                        int s = idx.Species[p];
                        int r = sp.DataToRenderer[s];
                        float trunk = sp.TrunkRadius[r];
                        if (trunk <= 0f) continue;                               // 측정 실패 수종은 충돌 없음

                        float baseZ = idx.BaseZ[p];
                        if (float.IsNaN(baseZ)) continue;                        // 밑동 높이를 아직 모르면 건너뜀

                        float scale = sp.ScaleOf(r, idx.ScaleByte[p] * (1f / 255f));

                        // 세로 구간이 안 겹치면 건너뜀 (머리끝이 밑동 이하이거나 발이 꼭대기 이상)
                        if (checkHeight)
                        {
                            float top = baseZ + sp.TreeHeight[r] * scale;
                            if (footZ >= top || footZ + height <= baseZ) continue;
                        }

                        // 줄기 중심 (오프셋이 있으면 yaw 로 돌린다)
                        float treeX = tile.OriginX + idx.LocalX[p];
                        float treeY = tile.OriginY + idx.LocalY[p];
                        float ox = sp.TrunkOffsetX[r], oy = sp.TrunkOffsetY[r];
                        if (ox != 0f || oy != 0f)
                        {
                            float yaw = idx.YawByte[p] * TWO_PI_OVER_256;
                            float c = (float)Math.Cos(yaw), sn = (float)Math.Sin(yaw);
                            treeX += (ox * c - oy * sn) * scale;
                            treeY += (ox * sn + oy * c) * scale;
                        }

                        float minDist = radius + trunk * scale;                   // 이 거리보다 가까우면 겹침
                        float dx = hit.X - treeX, dy = hit.Y - treeY;
                        float d2 = dx * dx + dy * dy;
                        if (d2 >= minDist * minDist) continue;                    // 수평으로 안 겹침

                        float d = (float)Math.Sqrt(d2);
                        float nx, ny;
                        if (d < 1e-5f) { nx = 1f; ny = 0f; d = 0f; }             // 정확히 겹치면 +X 로 민다
                        else { nx = dx / d; ny = dy / d; }

                        float pen = minDist - d;                                    // 겹친 깊이
                        hit.X += nx * pen;
                        hit.Y += ny * pen;
                        hit.Count++;
                        if (pen > hit.Penetration)
                        {
                            hit.Penetration = pen;
                            hit.NormalX = nx;
                            hit.NormalY = ny;
                        }
                    }
                }
        }
    }
}