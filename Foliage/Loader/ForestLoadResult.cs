using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Foliage
{
    /// <summary>
    /// # 숲 불러오기 결과 (ForestLoadResult)
    /// `ForestLoader.Load` 의 결과. 숲 렌더러, 타일 바인더, 임포스터 베이커를 한 묶음으로 소유하고 `Dispose` 로 함께 정리한다
    ///
    /// ---
    /// > `ForestTileBinder` 는 `IDisposable` 이 아니라서 정리할 것이 없다
    /// </summary>
    public sealed class ForestLoadResult : IDisposable
    {
        // ── 속성 ─────────────────────────────────────────────────────
        /// <summary>숲 렌더러</summary>
        public TreeForestRenderer Forest { get; }

        /// <summary>타일 바인더 (나무 타일을 숲 슬롯에 묶는다)</summary>
        public ForestTileBinder Binder { get; }

        /// <summary>임포스터 베이커. 임포스터 초기화에 실패했으면 null (메시 LOD 숲만 동작한다).</summary>
        public TreeImpostorBaker ImpostorBaker { get; }

        /// <summary>[데이터 수종 번호] = 불러오지 못해 다른 나무로 대신 그리는 `.ftree` 의 이름. 제대로 불러왔으면 null</summary>
        public IReadOnlyList<string> MissingFiles { get; }

        // ── 생성자 ───────────────────────────────────────────────────
        /// <summary>
        /// 생성자. `ForestLoader` 만 만든다.
        /// </summary>
        /// <param name="forest">숲 렌더러</param>
        /// <param name="binder">타일 바인더</param>
        /// <param name="baker">임포스터 베이커 (null 가능)</param>
        /// <param name="missingFiles">[데이터 수종 번호] = 불러오지 못한 파일 이름, 또는 null</param>
        internal ForestLoadResult(TreeForestRenderer forest, ForestTileBinder binder, TreeImpostorBaker baker, IReadOnlyList<string> missingFiles)
        {
            Forest = forest;
            Binder = binder;
            ImpostorBaker = baker;
            MissingFiles = missingFiles;
        }


        // ── 공개함수 ─────────────────────────────────────────────────
        /// <summary>
        /// 숲 렌더러와 임포스터 베이커를 정리한다.
        /// </summary>
        public void Dispose()
        {
            // ForestTileBinder 는 IDisposable 이 아니므로 정리할 것이 없다
            Forest?.Dispose();
            ImpostorBaker?.Dispose();
        }
    }
}