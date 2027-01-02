namespace KoreaVillage
{
    /// <summary>마을 사람의 나이. 차례가 클수록 많다</summary>
    public enum VillagerAge
    {
        Young,      // 젊은이
        Middle,     // 장년
        Old         // 노인
    }

    /// <summary>
    /// # 마을 사람의 얼굴 (VillagerFace)
    /// 나이와 몸에 맞는 얼굴을 고른다. 같은 집의 사람은 언제나 같은 얼굴이다
    ///
    /// | 나이 | 남자 | 여자 |
    /// |---|---|---|
    /// | 젊은이 | 본래 얼굴, 총각 | 본래 얼굴, 새댁 |
    /// | 장년 | 장년 (검은 수염) | 아낙 |
    /// | 노인 | 노인 (흰 수염) | 할머니 |
    ///
    /// ---
    /// > 얼굴은 옷처럼 입는다. 자리는 `face` 이고, 머리와 상투(쪽)와 수염이 한 모델에 들어 있다
    /// > 이름은 테마의 `clothes.json` 의 key 이다. 테마에 없으면 본래 얼굴이 나온다
    /// </summary>
    public static class VillagerFace
    {
        private static readonly string[] YOUNG_MAN = { null, "face_chonggak" };        // 젊은 남자 (null 은 몸의 본래 얼굴)
        private static readonly string[] YOUNG_WOMAN = { null, "face_saeak" };         // 젊은 여자
        private static readonly string[] MIDDLE_MAN = { "face_jangnyeon" };            // 장년 남자
        private static readonly string[] MIDDLE_WOMAN = { "face_anak" };               // 장년 여자
        private static readonly string[] OLD_MAN = { "face_noin" };                    // 할아버지
        private static readonly string[] OLD_WOMAN = { "face_halmeoni" };              // 할머니

        /// <summary>
        /// 그 사람의 얼굴을 고른다.
        /// </summary>
        /// <param name="who">누구인가</param>
        /// <returns>얼굴의 이름 (`clothes.json` 의 key). 몸의 본래 얼굴이면 null</returns>
        public static string Pick(VillagerHome who)
        {
            bool isWoman = who.Kind.Body == VillagerBody.Woman;
            string[] faces;
            switch (who.Age)
            {
                case VillagerAge.Old: faces = isWoman ? OLD_WOMAN : OLD_MAN; break;
                case VillagerAge.Middle: faces = isWoman ? MIDDLE_WOMAN : MIDDLE_MAN; break;
                default: faces = isWoman ? YOUNG_WOMAN : YOUNG_MAN; break;
            }
            return faces[(int)((unchecked((ulong)who.Key) >> 12) % (ulong)faces.Length)];
        }
    }
}
