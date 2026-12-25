namespace Terrain.Streamer
{
    /// <summary>
    /// # 나무의 데이터 수종 번호 (TreeSpecies)
    /// 타일 기록(`TreeTile`)에 적는 번호이다
    ///
    /// - 0 ~ 3 은 숲의 원본이 쓴다. 2 와 3 은 0 과 1 과 같은 나무로 그려진다
    /// ! 순서는 `ForestCatalog.DataSpeciesToCatalog`, 폼의 `TREE_NAMES` 와 같아야 한다
    /// </summary>
    public enum TreeSpecies : byte
    {
        Ginkgo = 0,             // 은행나무
        Willow = 1,             // 수양버들
        RedPine = 4,            // 소나무
        Zelkova = 5,            // 느티나무
        Bamboo = 6,             // 대나무 무더기
        Persimmon = 7,          // 감나무
        Maehwa = 8,             // 매화
        Oak = 9,                // 참나무
        Maple = 10,             // 단풍나무
        Sophora = 11,           // 회화나무
        Mulberry = 12,          // 뽕나무
        CrapeMyrtle = 13        // 배롱나무
    }
}