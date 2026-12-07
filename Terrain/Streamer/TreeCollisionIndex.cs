using System;

namespace Terrain.Streamer
{
    /// <summary>
    /// 나무 타일 하나의 충돌 색인. 타일을 16×16 셀로 나누고, 같은 셀의 나무를 배열에서 이어 붙여 둔다.
    /// 백그라운드에서 <see cref="Build"/> 로 만들고 (레코드만 쓴다), 밑동 높이는 메인 스레드에서
    /// ForestTileBinder 가 <see cref="CommitBaseZ"/> 로 채운다. 채우기 전(Ready == false)에는 충돌이 없다.
    /// 질의 중 할당이 없도록 모든 배열을 미리 잡아 둔다.
    /// </summary>
    public sealed class TreeCollisionIndex
    {
        // =================================================================
        //  상수
        // =================================================================

        public const int CELLS_PER_SIDE = 16;                              // 타일 한 변의 셀 수
        public const int CELL_COUNT = CELLS_PER_SIDE * CELLS_PER_SIDE;     // 타일당 셀 수 (256)

        // =================================================================
        //  멤버변수
        // =================================================================

        public readonly int Count;                  // 나무 수 (타일의 Count 와 같다)
        public readonly float CellSize;             // 셀 한 변 [m] = worldTileSize / 16
        public readonly float InvCellSize;          // 1 / CellSize (나누기 대신 곱하기)
        public readonly int[] CellStart;            // [셀 번호 0..256] 셀 i 의 나무 = 정렬 위치 [CellStart[i], CellStart[i+1])
        public readonly float[] LocalX;             // [정렬 위치] 타일 원점 기준 X [m]
        public readonly float[] LocalY;             // [정렬 위치] 타일 원점 기준 Y [m]
        public readonly byte[] Species;             // [정렬 위치] 데이터 수종 번호 (레코드 값 그대로)
        public readonly byte[] ScaleByte;           // [정렬 위치] 레코드 scale (0~255) → scale01 = 값 / 255
        public readonly byte[] YawByte;             // [정렬 위치] 레코드 yaw (0~255) → 라디안 = 값 × 2π/256
        public readonly float[] BaseZ;              // [정렬 위치] 밑동 높이 [m]. 바인더가 채우기 전에는 NaN
        private readonly int[] _recordToSorted;     // [레코드 번호] → 정렬 위치 (바인더가 레코드 순서로 쓰기 때문)

        // =================================================================
        //  속성
        // =================================================================

        /// <summary>바인더가 밑동 높이를 한 번이라도 채웠는가. false 면 질의에서 건너뛴다 (충돌 없음).</summary>
        public bool Ready { get; private set; }

        // =================================================================
        //  생성자
        // =================================================================

        private TreeCollisionIndex(int count, float cellSize)
        {
            Count = count;
            CellSize = cellSize;
            InvCellSize = 1f / cellSize;
            CellStart = new int[CELL_COUNT + 1];
            LocalX = new float[count];
            LocalY = new float[count];
            Species = new byte[count];
            ScaleByte = new byte[count];
            YawByte = new byte[count];
            BaseZ = new float[count];
            _recordToSorted = new int[count];
            for (int i = 0; i < count; i++) BaseZ[i] = float.NaN;
        }

        // =================================================================
        //  공개함수
        // =================================================================

        /// <summary>
        /// 바인더가 구운 밑동 높이를 넣는다 (메인 스레드). 레코드 순서 배열을 정렬 순서로 옮기고 Ready 로 만든다.
        /// 다시 구울 때(고해상도)도 같은 함수로 덮어쓴다.
        /// </summary>
        /// <param name="baseZByRecord">[레코드 번호] 밑동 높이. 길이는 Count 이상</param>
        public void CommitBaseZ(float[] baseZByRecord)
        {
            if (baseZByRecord == null || baseZByRecord.Length < Count)
                throw new ArgumentException("밑동 높이 배열이 짧습니다.");
            for (int i = 0; i < Count; i++)
                BaseZ[_recordToSorted[i]] = baseZByRecord[i];
            Ready = true;
        }

        /// <summary>타일 로컬 좌표 → 셀 번호 (경계 밖은 가장자리 셀로 맞춘다).</summary>
        public int CellOf(float localX, float localY)
            => CellCoord(localY) * CELLS_PER_SIDE + CellCoord(localX);

        /// <summary>타일 로컬 한 축 좌표 → 셀 칸 번호 (0~15).</summary>
        public int CellCoord(float local)
        {
            int c = (int)(local * InvCellSize);
            return c < 0 ? 0 : (c >= CELLS_PER_SIDE ? CELLS_PER_SIDE - 1 : c);
        }

        // =================================================================
        //  정적함수
        // =================================================================

        /// <summary>
        /// 타일의 레코드로 색인을 만든다 (계수 정렬: 세고 → 누적하고 → 채운다). 백그라운드 스레드에서 호출해도 안전하다.
        /// </summary>
        public static TreeCollisionIndex Build(TreeTile tile, float worldTileSize)
        {
            int n = tile.Count;
            var idx = new TreeCollisionIndex(n, worldTileSize / CELLS_PER_SIDE);
            byte[] rec = tile.Records;

            // 1) 나무마다 셀 번호를 구하고 셀별로 센다
            var cellOf = new int[n];
            for (int i = 0; i < n; i++)
            {
                tile.GetLocal(i, out float lx, out float ly);
                int cell = idx.CellOf(lx, ly);
                cellOf[i] = cell;
                idx.CellStart[cell + 1]++;
            }

            // 2) 누적 → 셀 시작 위치
            for (int c = 0; c < CELL_COUNT; c++)
                idx.CellStart[c + 1] += idx.CellStart[c];

            // 3) 셀 안 다음 빈자리에 채운다
            var next = new int[CELL_COUNT];
            Array.Copy(idx.CellStart, next, CELL_COUNT);
            for (int i = 0; i < n; i++)
            {
                int p = next[cellOf[i]]++;
                tile.GetLocal(i, out float lx, out float ly);
                int o = i * TreeTile.RECORD_BYTES;
                idx.LocalX[p] = lx;
                idx.LocalY[p] = ly;
                idx.YawByte[p] = rec[o + 4];
                idx.ScaleByte[p] = rec[o + 5];
                idx.Species[p] = rec[o + 6];
                idx._recordToSorted[i] = p;
            }
            return idx;
        }
    }
}