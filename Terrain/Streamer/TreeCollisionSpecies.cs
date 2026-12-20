using System;

namespace Terrain.Streamer
{
    /// <summary>
    /// # 나무 충돌용 수종 표 (TreeCollisionSpecies)
    /// 수종별 줄기 크기와 높이 표. 숲 불러오기(`ForestLoader`)가 만들어 `TreeStreamer` 에 넘긴다
    ///
    /// ## 규칙
    /// - 배열 길이 = 렌더러 수종 수 (모두 같은 길이)
    /// - 값은 모두 메시 단위 (인스턴스 스케일을 곱하기 전)
    /// - 데이터 수종 번호(레코드 u8) -> 렌더러 수종 번호 표는 `ForestTileBinder` 와 같은 함수(`BuildSpeciesLut`)로 만든다
    ///
    /// ---
    /// > `Foliage` 네임스페이스를 참조하지 않는다 (`ForestTileBinder` 가 이미 `Terrain.Streamer` 를 참조하므로)
    /// ! `TrunkRadius` 가 0 이하인 수종은 충돌이 없다 (측정 실패)
    /// </summary>
    public sealed class TreeCollisionSpecies
    {
        // ── 상수 ─────────────────────────────────────────────────────
        public const int DATA_SPECIES_RANGE = 256;         // 데이터 수종 번호 범위 (레코드 u8)

        // ── 멤버변수 ─────────────────────────────────────────────────
        public readonly byte[] DataToRenderer;             // [데이터 수종 번호] -> 렌더러 수종 번호 (256칸)
        public readonly float[] ScaleMin;                  // [렌더러 수종] 인스턴스 스케일 최솟값
        public readonly float[] ScaleMax;                  // [렌더러 수종] 인스턴스 스케일 최댓값
        public readonly float[] TrunkRadius;               // [렌더러 수종] 줄기 밑동 반지름 (메시 단위). 0 이하면 충돌 없음
        public readonly float[] TrunkOffsetX;              // [렌더러 수종] 줄기 중심 X 오프셋 (메시 단위)
        public readonly float[] TrunkOffsetY;              // [렌더러 수종] 줄기 중심 Y 오프셋 (메시 단위)
        public readonly float[] TreeHeight;                // [렌더러 수종] 나무 높이 (메시 단위)
        private readonly float _maxTreeRadius;             // 모든 수종, 스케일 중 가장 큰 줄기 반경 (m). 줄기 중심 오프셋 포함

        // ── 속성 ─────────────────────────────────────────────────────
        /// <summary>렌더러 수종 수</summary>
        public int SpeciesCount => ScaleMin.Length;

        /// <summary>
        /// 모든 수종, 스케일 중 가장 큰 줄기 반경 (m). 줄기 중심 오프셋 포함.
        /// - 충돌 질의 범위를 넓히는 데 쓴다
        /// </summary>
        public float MaxTreeRadius => _maxTreeRadius;

        // ── 생성자 ───────────────────────────────────────────────────
        /// <summary>
        /// 생성자. 넘긴 배열은 복사해 둔다.
        /// - 수종이 없거나 배열 길이가 서로 다르면 `ArgumentException`
        /// - 가장 큰 줄기 반경(`MaxTreeRadius`)을 미리 계산한다 (`TrunkRadius` 가 0 이하인 수종은 뺀다)
        /// </summary>
        /// <param name="dataToRenderer">데이터 수종 번호 -> 렌더러 수종 번호. null 이나 빈 배열이면 번호 그대로 (수종 수-1 로 자른다). 바인더와 같은 규칙</param>
        /// <param name="scaleMin">[렌더러 수종] 스케일 최솟값. 아래 배열 모두 같은 길이</param>
        /// <param name="scaleMax">[렌더러 수종] 스케일 최댓값</param>
        /// <param name="trunkRadius">[렌더러 수종] 줄기 밑동 반지름 (메시 단위). 0 이하면 충돌 없음</param>
        /// <param name="trunkOffsetX">[렌더러 수종] 줄기 중심 X 오프셋 (메시 단위)</param>
        /// <param name="trunkOffsetY">[렌더러 수종] 줄기 중심 Y 오프셋 (메시 단위)</param>
        /// <param name="treeHeight">[렌더러 수종] 나무 높이 (메시 단위)</param>
        public TreeCollisionSpecies(int[] dataToRenderer,
            float[] scaleMin, float[] scaleMax,
            float[] trunkRadius, float[] trunkOffsetX, float[] trunkOffsetY, float[] treeHeight)
        {
            if (scaleMin == null || scaleMin.Length == 0)
                throw new ArgumentException("수종이 없습니다.");
            int n = scaleMin.Length;
            if (scaleMax == null || trunkRadius == null || trunkOffsetX == null || trunkOffsetY == null || treeHeight == null ||
                scaleMax.Length != n || trunkRadius.Length != n || trunkOffsetX.Length != n ||
                trunkOffsetY.Length != n || treeHeight.Length != n)
                throw new ArgumentException("수종별 배열 길이가 맞지 않습니다.");

            DataToRenderer = BuildSpeciesLut(dataToRenderer, n);
            ScaleMin = (float[])scaleMin.Clone();
            ScaleMax = (float[])scaleMax.Clone();
            TrunkRadius = (float[])trunkRadius.Clone();
            TrunkOffsetX = (float[])trunkOffsetX.Clone();
            TrunkOffsetY = (float[])trunkOffsetY.Clone();
            TreeHeight = (float[])treeHeight.Clone();

            float maxR = 0f;
            for (int s = 0; s < n; s++)
            {
                if (TrunkRadius[s] <= 0f) continue;
                float off = (float)Math.Sqrt(TrunkOffsetX[s] * TrunkOffsetX[s] + TrunkOffsetY[s] * TrunkOffsetY[s]);
                float maxScale = Math.Max(ScaleMin[s], ScaleMax[s]);
                maxR = Math.Max(maxR, (TrunkRadius[s] + off) * maxScale);
            }
            _maxTreeRadius = maxR;
        }

        // ── 공개함수 ─────────────────────────────────────────────────
        /// <summary>
        /// 레코드 scale01(0~1) -> 실제 스케일. `ForestTileBinder.TryBake` 와 같은 식.
        /// </summary>
        /// <param name="rendererSpecies">렌더러 수종 번호</param>
        /// <param name="scale01">레코드의 스케일 값 (0~1)</param>
        public float ScaleOf(int rendererSpecies, float scale01)
            => ScaleMin[rendererSpecies] + scale01 * (ScaleMax[rendererSpecies] - ScaleMin[rendererSpecies]);

        /// <summary>수종별 값을 콘솔에 출력한다 (실제 크기 = 메시 단위 * 스케일).</summary>
        public void PrintSummary()
        {
            Console.WriteLine($"[TreeCollision] 수종 {SpeciesCount}개  최대 줄기 반경 {_maxTreeRadius:F2} m");
            for (int s = 0; s < SpeciesCount; s++)
            {
                Console.WriteLine(
                    $"[TreeCollision]   수종 {s}: 반지름 {TrunkRadius[s]:F3} × 스케일 {ScaleMin[s]:F2}~{ScaleMax[s]:F2}" +
                    $" = {TrunkRadius[s] * ScaleMin[s]:F2}~{TrunkRadius[s] * ScaleMax[s]:F2} m" +
                    $"  높이 {TreeHeight[s] * ScaleMin[s]:F1}~{TreeHeight[s] * ScaleMax[s]:F1} m" +
                    (TrunkRadius[s] <= 0f ? "  (측정 실패 → 충돌 없음)" : ""));
            }
        }

        // ── 정적함수 ─────────────────────────────────────────────────
        /// <summary>
        /// 데이터 수종 번호(0~255) -> 렌더러 수종 번호 표 (256칸). `ForestTileBinder` 와 공유한다.
        /// - 표 밖의 번호는 (번호 % 표 길이) 로 접는다
        /// - null 이나 빈 배열이면 번호 그대로
        /// - 결과는 0 ~ `speciesCount` - 1 로 맞춘다
        /// </summary>
        /// <param name="dataToRenderer">데이터 수종 번호 -> 렌더러 수종 번호 (null 가능)</param>
        /// <param name="speciesCount">렌더러 수종 수</param>
        /// <returns>256칸 표</returns>
        public static byte[] BuildSpeciesLut(int[] dataToRenderer, int speciesCount)
        {
            var lut = new byte[DATA_SPECIES_RANGE];
            for (int id = 0; id < DATA_SPECIES_RANGE; id++)
            {
                int r;
                if (dataToRenderer == null || dataToRenderer.Length == 0) r = id;
                else r = dataToRenderer[id % dataToRenderer.Length];
                lut[id] = (byte)Math.Max(0, Math.Min(r, speciesCount - 1));
            }
            return lut;
        }
    }
}