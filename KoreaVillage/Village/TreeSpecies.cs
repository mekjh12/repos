namespace KoreaVillage
{
    /// <summary>
    /// # 나무의 데이터 수종 번호 (TreeSpecies)
    /// 타일 기록(`TreeTile`)에 적는 번호이다. 엔진은 번호(byte)만 받고 무슨 나무인지 모른다
    ///
    /// - 0 ~ 3 은 숲의 자리이다. 숲의 원본만 쓰고, 무슨 나무인지는 테마의 `forest` 가 정한다 (`ThemeProfile`)
    /// - 4 부터는 심은 나무이다. 테마가 바뀌어도 같은 나무이다
    /// ! 번호는 나무의 목록(`Res/Themes/Korea/Trees/trees.json`)의 `id` 와 같아야 한다
    /// </summary>
    public enum TreeSpecies : byte
    {
        RedPine = 4,            // 소나무
        Zelkova = 5,            // 느티나무
        Bamboo = 6,             // 대나무 무더기
        Persimmon = 7,          // 감나무
        Maehwa = 8,             // 매화
        Oak = 9,                // 참나무
        Maple = 10,             // 단풍나무
        Sophora = 11,           // 회화나무
        Mulberry = 12,          // 뽕나무
        CrapeMyrtle = 13,       // 배롱나무
        Ginkgo = 14,            // 은행나무
        Willow = 15             // 수양버들
    }
}