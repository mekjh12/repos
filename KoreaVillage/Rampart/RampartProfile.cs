using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>성문의 꼴</summary>
    public enum RampartGateForm
    {
        Triple,         // 세 홍예와 문루 (구조물 조각으로 짓는다)
        Wood,           // 나무 문 (성벽의 메시가 그린다)
    }

    /// <summary>
    /// # 성벽의 단면표 (RampartProfile)
    /// 성벽 한 단계의 치수와 꼴. 성벽 하나는 한 단계이다 (`Rampart.Profile`)
    ///
    /// | 단계 | 이름 | 높이 | 윗길 | 성문 |
    /// |---|---|---|---|---|
    /// | 1 | 목책 | 2.4 m | 없음 | 나무 문 |
    /// | 5 | 도성 | 6.0 m | 4.2 m | 세 홍예 |
    ///
    /// > 5 단계의 값은 `RampartShape` 의 상수이다. 치성과 계단은 아직 5 단계에만 있다
    /// TODO: 2 토성, 3 막돌성, 4 읍성
    /// </summary>
    public sealed class RampartProfile
    {
        public const int PALISADE_GRADE = 1;        // 목책의 단계
        public const int CAPITAL_GRADE = 5;         // 도성의 단계. 저장 파일에 단계가 없으면 이것이다
        private const float KEEP_EDGE = 3.0f;       // 집과 논밭을 띄울 때 보는 도성의 반폭 (m)

        private readonly float[] _surveyOffsets;    // 땅을 재는 자리 일곱 (선에서 밖으로, m). 안쪽 밑 셋, 가운데, 바깥 밑 셋

        /// <summary>목책</summary>
        public static RampartProfile Palisade { get; } = new RampartProfile(
            new[] { -1.2f, -0.8f, -0.4f, 0.0f, 0.4f, 0.8f, 1.2f })
        {
            Grade = PALISADE_GRADE, Name = "목책", Height = 2.4f, Inner = -0.4f, Outer = 0.4f,
            MaxWall = 6.0f, MinClear = 1.4f, MaxSlope = 1.0f, AreaInner = -0.8f, AreaOuter = 0.8f,
            EndTrim = 1.0f, GateForm = RampartGateForm.Wood
        };

        /// <summary>도성. 육축과 홍예에 이어지는 화강암 성벽</summary>
        public static RampartProfile Capital { get; } = new RampartProfile(
            new[] { -4.3f, -2.9f, RampartShape.INNER, 0.2f, RampartShape.OUTER, 3.0f, 3.8f })
        {
            Grade = CAPITAL_GRADE, Name = "도성", Height = RampartShape.HEIGHT, Inner = RampartShape.INNER, Outer = RampartShape.OUTER,
            OuterBatter = RampartShape.OUTER_BATTER, InnerBatter = RampartShape.INNER_BATTER,
            ParapetIn = RampartShape.PARAPET_IN, ParapetOut = RampartShape.PARAPET_OUT, ParapetHeight = RampartShape.PARAPET_HEIGHT,
            HasBastion = true, IsSmoothed = true, MaxWall = 18.0f, MinClear = 2.0f, MaxSlope = 0.75f,
            AreaInner = RampartShape.STAIRS_INNER, AreaOuter = RampartShape.OUTER + 1.2f,
            StructureCenter = 0.3f, EndTrim = 3.2f, GateForm = RampartGateForm.Triple
        };

        /// <summary>단계 (1 ~ 5)</summary>
        public int Grade { get; private set; }

        /// <summary>이름</summary>
        public string Name { get; private set; }

        /// <summary>땅에서 윗면까지 (m)</summary>
        public float Height { get; private set; }

        /// <summary>몸체의 안쪽 끝 (선에서 밖으로, m)</summary>
        public float Inner { get; private set; }

        /// <summary>몸체의 바깥쪽 끝 (m)</summary>
        public float Outer { get; private set; }

        /// <summary>바깥면이 1 m 내려갈 때 나오는 길이 (m)</summary>
        public float OuterBatter { get; private set; }

        /// <summary>안쪽 면이 1 m 내려갈 때 나오는 길이 (m)</summary>
        public float InnerBatter { get; private set; }

        /// <summary>여장의 안쪽 면 (m)</summary>
        public float ParapetIn { get; private set; }

        /// <summary>여장의 바깥면 (m)</summary>
        public float ParapetOut { get; private set; }

        /// <summary>윗길에서 여장의 꼭대기까지 (m). 0 이면 여장이 없다</summary>
        public float ParapetHeight { get; private set; }

        /// <summary>치성과 계단을 세울 수 있는가</summary>
        public bool HasBastion { get; private set; }

        /// <summary>윗면을 고르게 하는가. 아니면 땅을 그대로 따른다</summary>
        public bool IsSmoothed { get; private set; }

        /// <summary>벽의 가장 높은 높이 (m)</summary>
        public float MaxWall { get; private set; }

        /// <summary>윗면이 땅보다 높아야 하는 높이 (m)</summary>
        public float MinClear { get; private set; }

        /// <summary>윗면의 가장 가파른 기울기</summary>
        public float MaxSlope { get; private set; }

        /// <summary>차지하는 자리의 안쪽 끝 (m)</summary>
        public float AreaInner { get; private set; }

        /// <summary>차지하는 자리의 바깥쪽 끝 (m)</summary>
        public float AreaOuter { get; private set; }

        /// <summary>구조물과 겹치는지 볼 때의 가운데 (m)</summary>
        public float StructureCenter { get; private set; }

        /// <summary>구조물과 겹치는지 볼 때 양 끝에서 들이는 길이 (m)</summary>
        public float EndTrim { get; private set; }

        /// <summary>새로 세우는 성문의 꼴</summary>
        public RampartGateForm GateForm { get; private set; }

        /// <summary>땅을 재는 자리 (m)</summary>
        public IReadOnlyList<float> SurveyOffsets => _surveyOffsets;

        /// <summary>집과 논밭을 띄울 때 도성보다 얇은 만큼 더 띄우는 길이 (m)</summary>
        public float KeepWiden => Grade == CAPITAL_GRADE ? 0.0f : KEEP_EDGE - Outer;

        /// <summary>
        /// 생성자. 단계는 `Palisade`, `Capital` 만 만든다
        /// </summary>
        private RampartProfile(float[] surveyOffsets)
        {
            _surveyOffsets = surveyOffsets;
        }

        /// <summary>단계의 단면표. 모르는 단계이면 도성</summary>
        public static RampartProfile Find(int grade)
        {
            return grade == PALISADE_GRADE ? Palisade : Capital;
        }
    }
}
