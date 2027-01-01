using OpenGL;
using Characters;

namespace KoreaVillage
{
    /// <summary>
    /// # 동물 종류 (AnimalKind)
    /// 같은 종류의 동물이 함께 쓰는 성질. 몸과 걸음은 `CharacterKind`, 하는 짓은 여기에 둔다
    ///
    /// ## 속성 한눈에 보기
    /// | 이름 | 설명 |
    /// |---|---|
    /// | `Body` | 몸, 걸음, 모델 |
    /// | `WalkSpeed` / `FleeSpeed` | 평소에 걷는 속도 / 달아나는 속도 |
    /// | `LoadedSpeed` | 짐을 실었을 때의 가장 빠른 속도 |
    /// | `RoamRadius` | 집(세운 자리)에서 돌아다니는 거리 |
    /// | `GrazeMotion`, `DrinkMotion`, `FidgetMotion`, `StartleMotion` | 하는 짓의 모션. null 이면 그 짓을 하지 않거나 서서 한다 |
    /// | `AlertDistance` | 사람이 이 안으로 다가오면 하던 짓을 멈추고 본다 |
    /// | `FearDistance` / `FearSpeed` | 이 안에서 이보다 빨리 다가오면 달아난다 |
    ///
    /// ---
    /// > 소, 사슴, 개도 여기의 숫자와 모션 이름만 바꾸면 된다
    /// </summary>
    public class AnimalKind
    {
        /// <summary>몸, 걸음, 모델</summary>
        public CharacterKind Body { get; set; }

        /// <summary>평소에 걷는 속도 (m/s)</summary>
        public float WalkSpeed { get; set; } = 1.3f;

        /// <summary>달아나는 속도 (m/s)</summary>
        public float FleeSpeed { get; set; } = 4.5f;

        /// <summary>달아날 때 빨라지는 정도 (m/s²)</summary>
        public float FleeAcceleration { get; set; } = 5.0f;

        /// <summary>달아날 때 도는 빠르기 (초당 도)</summary>
        public float FleeTurnSpeed { get; set; } = 150.0f;

        /// <summary>집(세운 자리)에서 돌아다니는 거리 (m)</summary>
        public float RoamRadius { get; set; } = 30.0f;

        /// <summary>한 번에 옮겨 가는 가장 짧은 거리 (m)</summary>
        public float MinWalk { get; set; } = 3.0f;

        /// <summary>한 번에 옮겨 가는 가장 먼 거리 (m)</summary>
        public float MaxWalk { get; set; } = 10.0f;

        /// <summary>다른 동물과 떨어져 서는 거리 (m)</summary>
        public float Spacing { get; set; } = 3.0f;

        /// <summary>풀을 뜯는 모션</summary>
        public string GrazeMotion { get; set; }

        /// <summary>풀을 뜯으며 앞으로 나아가는 속도 (m/s). 모션에 든 이동을 재서 넣는다</summary>
        public float GrazeSpeed { get; set; }

        /// <summary>물을 마시는 모션. null 이면 물을 찾지 않는다.</summary>
        public string DrinkMotion { get; set; }

        /// <summary>물을 마실 때 몸 가운데에서 입까지의 거리 (m)</summary>
        public float DrinkReach { get; set; } = 1.35f;

        /// <summary>물을 찾는 간격 (초)</summary>
        public float ThirstTime { get; set; } = 180.0f;

        /// <summary>물을 찾아 살피는 거리 (m)</summary>
        public float WaterSearchDistance { get; set; } = 36.0f;

        /// <summary>쉬면서 가끔 하는 몸짓의 모션 (발 구르기, 고개 돌리기)</summary>
        public string FidgetMotion { get; set; }

        /// <summary>맞았을 때 놀라는 모션 (앞발 들기)</summary>
        public string StartleMotion { get; set; }

        /// <summary>사람이 이 거리(m) 안으로 다가오면 하던 짓을 멈추고 본다. 한참 그대로 있으면 마음을 놓는다.</summary>
        public float AlertDistance { get; set; } = 2.5f;

        /// <summary>사람이 이 거리(m) 안에서 `FearSpeed` 보다 빨리 다가오면 달아난다</summary>
        public float FearDistance { get; set; } = 9.0f;

        /// <summary>무서워하는 빠르기 (m/s)</summary>
        public float FearSpeed { get; set; } = 6.0f;

        /// <summary>무서운 것에서 이만큼 멀어지면 멈춘다 (m)</summary>
        public float SafeDistance { get; set; } = 20.0f;

        /// <summary>고삐가 달린 뼈의 이름. 매인 줄의 끝이다</summary>
        public string HalterBone { get; set; }

        /// <summary>짐을 실었을 때의 가장 빠른 속도 (m/s). 달리지 않게 `CharacterKind.WalkSpeed` 쯤으로 둔다</summary>
        public float LoadedSpeed { get; set; } = 2.0f;

        /// <summary>짐을 싣는 등의 뼈 이름. null 이면 짐을 그리지 못한다</summary>
        public string SaddleBone { get; set; }

        /// <summary>등의 뼈에서 짐을 놓는 자리로 가는 변환. 결과는 원점이 등의 윗면, X 는 앞, Y 는 왼쪽, Z 는 위이고 단위는 m 이다</summary>
        public Matrix4x4f SaddleTransform { get; set; } = Matrix4x4f.Identity;

        /// <summary>한 마리가 달아나면 이 거리(m) 안의 다른 동물도 따라 달아난다</summary>
        public float PanicDistance { get; set; } = 8.0f;
    }
}
