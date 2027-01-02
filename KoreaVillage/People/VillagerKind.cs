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
    /// 몸, 입는 옷, 사는 집, 나이의 비율을 정한다. 얼굴은 나이에 따라 `VillagerFace` 가 고른다
    ///
    /// | 종류 | 차림 | 사는 집 | 젊은이 : 장년 : 노인 |
    /// |---|---|---|---|
    /// | 선비 | 도포, 갓, 수염 | 기와집 | 25 : 40 : 35 |
    /// | 젊은 유생 | 도포, 망건 | 기와집 | 100 : 0 : 0 |
    /// | 농부 | 바지, 저고리, 짚신 | 초가집 | 45 : 35 : 20 |
    /// | 장사꾼 | 바지, 저고리, 토시, 갓, 수염 | 주막, 초가집 | 40 : 45 : 15 |
    /// | 여인 | 치마, 저고리 | 모든 집 | 50 : 28 : 22 |
    ///
    /// ---
    /// > 옷의 이름은 테마의 `clothes.json` 의 key 이다. 테마에 없는 옷은 입지 않는다
    /// </summary>
    public sealed class VillagerKind
    {
        /// <summary>선비</summary>
        public static readonly VillagerKind Scholar = new VillagerKind("scholar", "선비", 3, 0.25f, 0.35f, VillagerBody.Man,
            "baji", "jeogori", "dopo", "suyeom", "manggeon", "gat", "beoseon", "taesahye", "tosi");

        /// <summary>젊은 유생. 수염과 갓이 없다</summary>
        public static readonly VillagerKind Student = new VillagerKind("student", "젊은 유생", 2, 1.0f, 0.0f, VillagerBody.Man,
            "baji", "jeogori", "dopo", "manggeon", "beoseon", "taesahye", "tosi");

        /// <summary>농부. 맨상투에 짚신</summary>
        public static readonly VillagerKind Farmer = new VillagerKind("farmer", "농부", 1, 0.45f, 0.20f, VillagerBody.Man,
            "baji", "jeogori", "jipsin");

        /// <summary>장사꾼</summary>
        public static readonly VillagerKind Merchant = new VillagerKind("merchant", "장사꾼", 1, 0.40f, 0.15f, VillagerBody.Man,
            "baji", "jeogori", "tosi", "suyeom", "manggeon", "gat", "jipsin");

        /// <summary>여인. 테마의 여인이 처음에 입는 옷을 그대로 입는다</summary>
        public static readonly VillagerKind Lady = new VillagerKind("lady", "여인", 2, 0.50f, 0.22f, VillagerBody.Woman);

        private readonly string[] _wears;       // 입는 옷 (비어 있으면 몸의 처음 옷차림)
        private readonly float _youngShare;     // 젊은이의 비율 (0 ~ 1)
        private readonly float _oldShare;       // 노인의 비율 (0 ~ 1). 나머지는 장년이다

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

        private VillagerKind(string key, string title, int rank, float youngShare, float oldShare, VillagerBody body, params string[] wears)
        {
            Key = key;
            Title = title;
            Rank = rank;
            _youngShare = youngShare;
            _oldShare = oldShare;
            Body = body;
            _wears = wears;
        }

        /// <summary>나이를 고른다.</summary>
        /// <param name="pick">0 ~ 1 의 값. 같은 값이면 같은 나이가 나온다</param>
        internal VillagerAge PickAge(float pick)
        {
            return pick < _youngShare ? VillagerAge.Young : pick >= 1.0f - _oldShare ? VillagerAge.Old : VillagerAge.Middle;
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
