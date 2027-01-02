using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>마을 사람의 몸. 몸마다 모델을 한 번만 읽는다</summary>
    public enum VillagerBody
    {
        Man,        // 남자 (선비의 몸)
        Woman       // 여자 (여인의 몸)
    }

    /// <summary>
    /// # 마을 사람의 종류 (VillagerKind)
    /// 몸, 입는 옷, 사는 집을 정한다. 새 그림 없이 지금 있는 옷만으로 만든다
    ///
    /// | 종류 | 차림 | 사는 집 |
    /// |---|---|---|
    /// | 선비 | 도포, 갓, 수염 | 기와집 |
    /// | 젊은 유생 | 도포, 망건 | 기와집 |
    /// | 농부 | 바지, 저고리, 짚신 | 초가집 |
    /// | 장사꾼 | 바지, 저고리, 토시, 갓, 수염 | 주막, 초가집 |
    /// | 여인 | 치마, 저고리 | 모든 집 |
    ///
    /// ---
    /// > 옷의 이름은 테마의 `clothes.json` 의 key 이다. 테마에 없는 옷은 입지 않는다
    /// </summary>
    public sealed class VillagerKind
    {
        /// <summary>선비</summary>
        public static readonly VillagerKind Scholar = new VillagerKind("scholar", "선비", 3, VillagerBody.Man,
            "baji", "jeogori", "dopo", "suyeom", "manggeon", "gat", "beoseon", "taesahye", "tosi");

        /// <summary>젊은 유생. 수염과 갓이 없다</summary>
        public static readonly VillagerKind Student = new VillagerKind("student", "젊은 유생", 2, VillagerBody.Man,
            "baji", "jeogori", "dopo", "manggeon", "beoseon", "taesahye", "tosi");

        /// <summary>농부. 맨상투에 짚신</summary>
        public static readonly VillagerKind Farmer = new VillagerKind("farmer", "농부", 1, VillagerBody.Man,
            "baji", "jeogori", "jipsin");

        /// <summary>장사꾼</summary>
        public static readonly VillagerKind Merchant = new VillagerKind("merchant", "장사꾼", 1, VillagerBody.Man,
            "baji", "jeogori", "tosi", "suyeom", "manggeon", "gat", "jipsin");

        /// <summary>여인. 테마의 여인이 처음에 입는 옷을 그대로 입는다</summary>
        public static readonly VillagerKind Lady = new VillagerKind("lady", "여인", 2, VillagerBody.Woman);

        private readonly string[] _wears;       // 입는 옷 (비어 있으면 몸의 처음 옷차림)

        /// <summary>종류의 이름 (영문)</summary>
        public string Key { get; }

        /// <summary>화면에 보이는 이름</summary>
        public string Title { get; }

        /// <summary>신분. 클수록 높다. 낮은 쪽이 더 깊이 인사한다</summary>
        public int Rank { get; }

        /// <summary>몸</summary>
        public VillagerBody Body { get; }

        /// <summary>입는 옷. 비어 있으면 몸의 처음 옷차림을 입는다</summary>
        public IReadOnlyList<string> Wears => _wears;

        private VillagerKind(string key, string title, int rank, VillagerBody body, params string[] wears)
        {
            Key = key;
            Title = title;
            Rank = rank;
            Body = body;
            _wears = wears;
        }

        /// <summary>집이 맡은 일에 맞는 종류를 고른다. 사람이 살지 않는 집이면 null.</summary>
        /// <param name="role">집이 맡은 일</param>
        /// <param name="pick">0 ~ 1 의 값. 같은 값이면 같은 종류가 나온다</param>
        internal static VillagerKind Pick(HouseRole role, float pick)
        {
            switch (role)
            {
                case HouseRole.Manor:
                    return pick < 0.40f ? Scholar : pick < 0.65f ? Student : Lady;
                case HouseRole.Cottage:
                    return pick < 0.50f ? Farmer : pick < 0.60f ? Merchant : Lady;
                case HouseRole.Inn:
                    return pick < 0.60f ? Merchant : Lady;
                case HouseRole.RowHouse:
                    return pick < 0.50f ? Farmer : Lady;
                default:
                    return null;
            }
        }
    }
}
