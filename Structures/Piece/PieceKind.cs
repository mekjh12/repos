using System;
using System.Collections.Generic;

namespace Structures
{
    /// <summary>
    /// 부재의 역할. 어디에 얹히고 어디에 붙는지가 다르다 (`PiecePlacer`, `PieceSnapper`)
    /// </summary>
    public enum PieceRole
    {
        Floor,      // 기단. 땅에 깔고 옆 기단과 높이를 맞춘다
        Deck,       // 마루. 기단 위에 올린다
        Wall,       // 벽, 문, 담. 기단이나 땅 위에 선다
        Post,       // 기둥. 기단의 모퉁이에 선다
        Roof,       // 지붕. 기둥이나 벽 위에만 얹힌다
        Rail,       // 난간. 기단이나 마루의 변에 선다
        Prop,       // 살림과 마을 시설. 땅, 기단, 마루 어디에나 놓고 옆의 것에 붙지 않는다
        Stair,      // 돌계단. 기단이나 다른 돌계단에서 내려온다
        Rock,       // 바위. 땅에 박히고 옆의 것에 붙지 않는다. 크기를 바꿀 수 있고(`Piece.Scale`) 윗면이 고르지 않다 (`RockShape`)
        Bridge      // 다리. 낱개로 놓지 않고 `BridgePlanner` 가 강에 맞춰 여럿을 한 번에 놓는다. 올라설 수 있다
    }

    /// <summary>
    /// 지붕의 모양. 이어지는 쪽과 지붕면의 높이가 다르다 (`PieceSnapper`, `RoofVolume`). 볏짚 지붕인지는 `PieceKind.IsThatched` 로 가른다
    /// </summary>
    public enum RoofForm
    {
        None,       // 지붕이 아니다
        Gable,      // 맞배. 양쪽으로 이어지고, 이어지지 않은 끝은 박공이다
        Hip,        // 팔작, 초가 끝. -x 쪽으로만 이어진다
        Corner,     // 모퉁이. -x 와 -y 쪽으로 이어진다
        Pavilion,   // 사모. 이어지지 않는다
        Band        // 여럿이 모여 지붕 하나가 되는 조각. 낱개로 잇지 않고 도구가 한 번에 놓는다 (`PalaceRoofPlanner`)
    }

    /// <summary>
    /// # 부재 종류 (PieceKind)
    /// 같은 종류의 조각이 함께 쓰는 값. 조각마다 따로 저장하지 않는다.
    /// 어떤 부재가 있는지는 게임이 정해 시작할 때 `Register` 로 알린다 (한국 마을은 `KoreaPieces`). 바위만 엔진이 가진다 (`RockKinds`)
    ///
    /// ## 번호 (`Id`)
    /// 파일에 저장하는 값이다. `All` 의 순서와 상관없다
    /// ! 한 번 쓴 번호는 바꾸지 않고, 부재를 없애도 다시 쓰지 않는다. 저장된 구조물의 부재가 바뀐다
    ///
    /// ---
    /// > 등록하지 않은 번호의 조각은 지우지 않고 모르는 기록으로 보관한다 (`UnknownPieces`)
    /// </summary>
    public sealed class PieceKind
    {
        public const int ROCK_SCALE_MIN = 40;       // 바위의 가장 작은 크기 (%)
        public const int ROCK_SCALE_MAX = 220;      // 바위의 가장 큰 크기 (%). 파일에 한 바이트로 적으므로 255 를 넘지 않는다

        private static PieceKind[] _all;        // 등록한 모든 종류. 등록 전에는 null
        private static float _maxRadius;        // 가장 큰 부재의 반지름 (m)
        private static float _maxOverhang;      // 크기 밖으로 가장 멀리 나온 길이 (m)

        /// <summary>등록한 모든 종류. 등록하기 전에 읽으면 예외</summary>
        public static IReadOnlyList<PieceKind> All => _all ?? throw new InvalidOperationException("부재를 등록하지 않았습니다 (PieceKind.Register)");

        /// <summary>가장 큰 부재의 반지름 (m). 바위는 가장 크게 키웠을 때이다. 둘레의 조각을 찾을 때 이만큼 넓게 살핀다</summary>
        public static float MaxRadius => All.Count > 0 ? _maxRadius : 0.0f;

        /// <summary>크기 밖으로 가장 멀리 나온 길이 (m). 광선 둘레의 조각을 찾을 때 이만큼 넓게 살핀다</summary>
        public static float MaxOverhang => All.Count > 0 ? _maxOverhang : 0.0f;

        /// <summary>파일에 저장하는 번호 (1 부터). 부재마다 다르고 바뀌지 않는다</summary>
        public int Id { get; }

        /// <summary>이름 (HUD 표시용)</summary>
        public string Name { get; }

        /// <summary>역할 (어디에 얹히고 어디에 붙는가)</summary>
        public PieceRole Role { get; }

        /// <summary>회전 전 가로 (x 방향, m)</summary>
        public float Width { get; }

        /// <summary>회전 전 세로 (y 방향, m)</summary>
        public float Depth { get; }

        /// <summary>놓인 면(땅, 기단, 기둥 위)에서 윗면까지의 높이 (m)</summary>
        public float Rise { get; }

        /// <summary>윗면에서 아래로 몸체의 높이 (m). 이보다 아래는 기초로 그린다. 지붕은 처마가 처지는 만큼 `Rise` 보다 크다</summary>
        public float Thickness { get; }

        /// <summary>가운데에 지나갈 수 있게 뚫린 너비 (m). 0 이면 막혀 있다</summary>
        public float OpeningWidth { get; }

        /// <summary>여닫는 문인가. 닫혀 있으면 뚫린 곳으로 지나갈 수 없다 (`StructureDoors`)</summary>
        public bool IsDoor { get; }

        /// <summary>놓았을 때 열려 있는 문인가. 방문은 닫혀 있고, 대문과 사립문은 열려 있다</summary>
        public bool IsOpenAtFirst { get; }

        /// <summary>지붕을 받칠 수 있는가 (기둥, 벽, 창호문)</summary>
        public bool IsCarrier { get; }

        /// <summary>집이 아니라 마당에 있는 것인가 (담장, 대문, 돌계단). 비탈에서 땅을 따라가므로 도면에 넣지 않는다</summary>
        public bool IsFence { get; }

        /// <summary>이어 붙일 수 없는가. 멀리서 그릴 때 옆의 것과 하나로 늘이지 않는다 (`PieceRunMerger`)</summary>
        public bool IsSingle { get; }

        /// <summary>계단의 단 수. 계단이 아니면 0</summary>
        public int StepCount { get; }

        /// <summary>벽이나 기둥 위에 올려 쌓는 부재인가. 발밑보다 높은 꼭대기에도 닿는다 (기둥 위토막, 공포, 교창)</summary>
        public bool IsStacked { get; }

        /// <summary>기둥머리를 덮는 부재인가 (공포). 이 위에는 벽과 기둥을 쌓지 않고, 공포끼리도 겹쳐 쌓지 않는다</summary>
        public bool IsCap { get; }

        /// <summary>볏짚을 덮은 지붕인가. 기와를 덮은 지붕과는 서로 이어지지 않는다</summary>
        public bool IsThatched { get; }

        /// <summary>한 바퀴 도는 동안 모양과 자리가 같아지는 횟수. 4 = 90도마다, 2 = 180도마다, 1 = 방향이 하나뿐</summary>
        public int TurnSymmetry { get; }

        /// <summary>자리를 알리는 부재인가. 존이 그 자리를 따로 뽑아 둔다 (`PieceSpot`)</summary>
        public bool HasSpot { get; }

        /// <summary>지붕의 모양. 지붕이 아니면 `RoofForm.None`</summary>
        public RoofForm RoofForm { get; }

        /// <summary>상자가 아닌 속 모양 (지붕). 상자이거나 바위이면 null</summary>
        public IPieceVolume Volume { get; }

        /// <summary>크기(`Width`, `Depth`) 밖으로 나온 길이 (m). 지붕의 처마</summary>
        public float Overhang => Volume == null ? 0.0f : Volume.Overhang;

        /// <summary>뚫린 곳 위에 남는 인방의 높이 (m). 0 이면 위까지 뚫렸다</summary>
        public float LintelHeight { get; }

        /// <summary>앞뒤가 같은 문이라 도면에서 집의 바깥쪽으로 열리게 돌려 그리는가 (`Blueprint`)</summary>
        public bool OpensOutward { get; }

        /// <summary>같은 것끼리 세우는 간격 (m). 기둥만 있고 나머지는 0</summary>
        public float PostSpan { get; }

        /// <summary>계단 한 단의 높이 (m). 계단이 아니면 0</summary>
        public float StairRise => StepCount > 0 ? Rise / StepCount : 0.0f;

        /// <summary>계단 한 단의 깊이 (m). 계단이 아니면 0</summary>
        public float StairRun => StepCount > 0 ? Depth / StepCount : 0.0f;

        /// <summary>물에 잠기는 통나무 두 개의, 가운데에서 떨어진 거리 (`Depth` 에 대한 비율). 통나무 다리가 아니면 0</summary>
        public float LegSpread { get; }

        /// <summary>통나무 둘레의 물살의 반지름 (m). 통나무 다리가 아니면 0</summary>
        public float LegRadius { get; }

        /// <summary>겉모양의 값 (기초 재질, 둥근 기초, LOD 를 바꾸는 크기)</summary>
        public PieceLook Look { get; }

        /// <summary>바위인가</summary>
        public bool IsRock => Role == PieceRole.Rock;

        /// <summary>위에서 볼 때 중심에서 모퉁이까지의 거리 (m)</summary>
        public float Radius { get; }

        /// <summary>
        /// 생성자
        /// </summary>
        public PieceKind(int id, string name, PieceRole role, float width, float depth, float rise, float thickness,
            float openingWidth = 0.0f, bool isCarrier = false, bool isFence = false, bool isSingle = false, int turnSymmetry = 0,
            bool isThatched = false, int stepCount = 0, bool isDoor = false, bool isOpenAtFirst = false, bool hasSpot = false,
            RoofForm roofForm = RoofForm.None, float lintelHeight = 0.0f, bool opensOutward = false, float legSpread = 0.0f, float legRadius = 0.0f,
            PieceLook look = null, IPieceVolume volume = null, float postSpan = 0.0f, bool isStacked = false, bool isCap = false)
        {
            Id = id;
            Name = name;
            Role = role;
            Width = width;
            Depth = depth;
            Rise = rise;
            Thickness = thickness;
            OpeningWidth = openingWidth;
            IsDoor = isDoor;
            IsOpenAtFirst = isOpenAtFirst;
            IsCarrier = isCarrier;
            IsFence = isFence;
            IsSingle = isSingle || role == PieceRole.Post || role == PieceRole.Rock;
            IsThatched = isThatched;
            StepCount = stepCount;
            HasSpot = hasSpot;
            RoofForm = roofForm;
            Volume = volume;
            PostSpan = postSpan;
            IsStacked = isStacked;
            IsCap = isCap;
            LintelHeight = lintelHeight;
            OpensOutward = opensOutward;
            LegSpread = legSpread;
            LegRadius = legRadius;
            Look = look ?? PieceLook.Of(role);
            TurnSymmetry = turnSymmetry > 0 ? turnSymmetry : role == PieceRole.Rock ? 1 : role == PieceRole.Floor || role == PieceRole.Deck || role == PieceRole.Post ? 4 : 2;
            Radius = (float)Math.Sqrt(width * width + depth * depth) * 0.5f;
        }

        /// <summary>
        /// 게임의 부재를 알린다. 구조물을 읽거나 그리기 전에 한 번만 부른다. 그 뒤로는 바뀌지 않는다
        /// </summary>
        /// <param name="kinds">모든 종류. 바위(`RockKinds`)도 담는다. 이 순서가 `All` 의 순서이다</param>
        public static void Register(IReadOnlyList<PieceKind> kinds)
        {
            if (kinds == null) throw new ArgumentNullException(nameof(kinds));
            if (_all != null) throw new InvalidOperationException("부재는 한 번만 등록합니다");

            HashSet<int> ids = new HashSet<int>();
            for (int i = 0; i < kinds.Count; i++)
                if (!ids.Add(kinds[i].Id)) throw new ArgumentException("번호가 겹치는 부재: " + kinds[i].Name, nameof(kinds));

            PieceKind[] all = new PieceKind[kinds.Count];
            for (int i = 0; i < all.Length; i++) all[i] = kinds[i];
            _all = all;
            _maxRadius = GetMaxRadius();
            _maxOverhang = GetMaxOverhang();
            PieceModel.Build();     // 모델 번호는 종류의 순서로 정한다
        }

        /// <summary>번호로 종류를 찾는다. 없는 번호이면 null.</summary>
        public static PieceKind Find(int id)
        {
            for (int i = 0; i < All.Count; i++)
                if (All[i].Id == id) return All[i];
            return null;
        }

        private static float GetMaxOverhang()
        {
            float max = 0.0f;
            for (int i = 0; i < All.Count; i++) max = Math.Max(max, All[i].Overhang);
            return max;
        }

        private static float GetMaxRadius()
        {
            float max = 0.0f;
            for (int i = 0; i < All.Count; i++) max = Math.Max(max, All[i].Radius * (All[i].IsRock ? ROCK_SCALE_MAX * 0.01f : 1.0f));
            return max;
        }
    }
}