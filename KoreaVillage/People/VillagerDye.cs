using System.Collections.Generic;
using OpenGL;

namespace KoreaVillage
{
    /// <summary>
    /// # 마을 사람의 옷 색 (VillagerDye)
    /// 사람의 번호로 옷마다 색을 정한다. 같은 집의 사람은 언제나 같은 색이다
    ///
    /// ## 색
    /// | 누구 | 자리 | 색 |
    /// |---|---|---|
    /// | 남자 | 도포 | 흰색, 옥색, 연한 남색, 회색, 남색 |
    /// | 남자 | 저고리, 바지 | 흰색, 미색, 옥색, 회색, 갈색 |
    /// | 여인 | 치마 | 다홍, 남색, 초록, 자주, 옥색 |
    /// | 여인 | 저고리 | 노랑, 연두, 분홍, 흰색, 옥색 |
    /// | 할머니 | 치마 | 회색, 남색, 옥색, 갈색 |
    /// | 할머니 | 저고리 | 미색, 옥색, 회색 |
    ///
    /// ---
    /// > 흰색이 나오면 그 자리는 물들이지 않는다 (그림 그대로)
    /// </summary>
    public static class VillagerDye
    {
        private static readonly Vertex3f WHITE = new Vertex3f(0.92f, 0.91f, 0.87f);     // 흰색 (물들이지 않음)
        private static readonly Vertex3f CREAM = new Vertex3f(0.88f, 0.82f, 0.66f);     // 미색
        private static readonly Vertex3f JADE = new Vertex3f(0.62f, 0.78f, 0.75f);      // 옥색
        private static readonly Vertex3f PALE_BLUE = new Vertex3f(0.54f, 0.64f, 0.80f); // 연한 남색
        private static readonly Vertex3f GRAY = new Vertex3f(0.64f, 0.64f, 0.62f);      // 회색
        private static readonly Vertex3f NAVY = new Vertex3f(0.20f, 0.26f, 0.44f);      // 남색
        private static readonly Vertex3f BROWN = new Vertex3f(0.56f, 0.44f, 0.32f);     // 갈색
        private static readonly Vertex3f RED = new Vertex3f(0.62f, 0.13f, 0.15f);       // 다홍
        private static readonly Vertex3f GREEN = new Vertex3f(0.17f, 0.36f, 0.25f);     // 초록
        private static readonly Vertex3f PURPLE = new Vertex3f(0.40f, 0.12f, 0.31f);    // 자주
        private static readonly Vertex3f YELLOW = new Vertex3f(0.90f, 0.75f, 0.38f);    // 노랑
        private static readonly Vertex3f LIME = new Vertex3f(0.62f, 0.73f, 0.36f);      // 연두
        private static readonly Vertex3f PINK = new Vertex3f(0.88f, 0.58f, 0.60f);      // 분홍

        private static readonly Vertex3f[] COAT = { WHITE, JADE, PALE_BLUE, GRAY, NAVY };          // 도포
        private static readonly Vertex3f[] MAN = { WHITE, WHITE, CREAM, JADE, GRAY, BROWN };       // 남자의 저고리와 바지
        private static readonly Vertex3f[] SKIRT = { RED, NAVY, GREEN, PURPLE, JADE };             // 치마
        private static readonly Vertex3f[] JEOGORI = { YELLOW, LIME, PINK, WHITE, JADE };          // 여인의 저고리
        private static readonly Vertex3f[] OLD_SKIRT = { GRAY, NAVY, JADE, BROWN };                // 할머니의 치마
        private static readonly Vertex3f[] OLD_JEOGORI = { CREAM, JADE, GRAY };                    // 할머니의 저고리

        /// <summary>
        /// 그 사람의 옷 색을 정한다.
        /// </summary>
        /// <param name="who">누구인가</param>
        /// <returns>(옷의 자리, 색). 물들이지 않는 자리는 빠진다</returns>
        public static IEnumerable<KeyValuePair<string, Vertex3f>> Pick(VillagerHome who)
        {
            ulong key = unchecked((ulong)who.Key);
            bool isWoman = who.Kind.Body == VillagerBody.Woman;

            if (isWoman)
            {
                bool isOld = who.Age == VillagerAge.Old;
                yield return Of("skirt", isOld ? OLD_SKIRT : SKIRT, key >> 8);
                Vertex3f top = Of("top", isOld ? OLD_JEOGORI : JEOGORI, key >> 24).Value;
                if (!top.Equals(WHITE)) yield return new KeyValuePair<string, Vertex3f>("top", top);
                yield break;
            }

            Vertex3f coat = Of("coat", COAT, key >> 8).Value;
            Vertex3f shirt = Of("top", MAN, key >> 24).Value;
            Vertex3f bottom = Of("bottom", MAN, key >> 40).Value;
            if (!coat.Equals(WHITE)) yield return new KeyValuePair<string, Vertex3f>("coat", coat);
            if (!shirt.Equals(WHITE)) yield return new KeyValuePair<string, Vertex3f>("top", shirt);
            if (!bottom.Equals(WHITE)) yield return new KeyValuePair<string, Vertex3f>("bottom", bottom);
        }

        private static KeyValuePair<string, Vertex3f> Of(string slot, Vertex3f[] colors, ulong pick)
        {
            return new KeyValuePair<string, Vertex3f>(slot, colors[(int)(pick % (ulong)colors.Length)]);
        }
    }
}
