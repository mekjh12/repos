using Common.Theme;
using System.Collections.Generic;

namespace Foliage
{
    /// <summary>
    /// # 숲의 수종 (ForestCatalog)
    /// 테마의 나무를 숲이 쓰는 표로 바꾼다. 나무를 더하거나 바꾸려면 지역 폴더(`Res/Themes/{지역}/Trees`)의 `trees.json` 을 고친다
    /// > 번호가 달라도 같은 나무이면 한 번만 불러온다
    /// </summary>
    public sealed class ForestCatalog
    {
        private const float MESH_SCALE = 0.05f;     // 메시 자체의 크기 (`TreeLoaderOptions`). 모든 나무가 같다

        /// <summary>수종. 순서 = 카탈로그 번호</summary>
        public ForestSpeciesEntry[] Species { get; }

        /// <summary>데이터 수종 번호 -> 카탈로그 번호. 테마에 없는 나무는 첫 나무로 그린다</summary>
        public int[] DataSpeciesToCatalog { get; }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="theme">테마</param>
        public ForestCatalog(ThemeProfile theme)
        {
            List<ForestSpeciesEntry> species = new List<ForestSpeciesEntry>();
            Dictionary<TreeModel, int> numbers = new Dictionary<TreeModel, int>();
            DataSpeciesToCatalog = new int[theme.TreeTable.Count];
            for (int i = 0; i < DataSpeciesToCatalog.Length; i++)
            {
                TreeModel tree = theme.GetTree(i);
                if (!numbers.TryGetValue(tree, out int number))
                {
                    numbers.Add(tree, number = species.Count);
                    species.Add(new ForestSpeciesEntry(tree.FilePath,
                        optionsScale: MESH_SCALE,
                        scaleMin: tree.ScaleMin,
                        scaleMax: tree.ScaleMax));
                }
                DataSpeciesToCatalog[i] = number;
            }
            Species = species.ToArray();
        }
    }
}
