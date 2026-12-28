using Animate;
using Physics.Characters;
using System;

namespace Characters
{
    /// <summary>
    /// 모델 이름을 받아 새 모델을 만든다. 리그는 클로저로 공유한다.
    /// </summary>
    /// <param name="name">캐릭터 이름</param>
    public delegate IAnimActor CharacterModelFactory(string name);

    /// <summary>
    /// # 캐릭터 종류 (CharacterKind)
    /// 같은 종류의 캐릭터가 공유하는 값. 모양, 속도, 모션 이름, 기본 수치
    ///
    /// ## 속성 한눈에 보기
    /// | 이름 | 설명 |
    /// |---|---|
    /// | `Radius` / `Height` | 충돌 캡슐 반지름 / 키 |
    /// | `HalfLength`, `HeadOffset`, `HeadRadius`, `HeadBottom`, `HeadTop` | 몸이 앞뒤로 긴 종류의 모양 (`CharacterShape`) |
    /// | `ModelOffset` | 발 위치에서 모델 원점까지의 거리 |
    /// | `WalkSpeed` | 이 속도(m/s) 이하이면 걷기, 넘으면 달리기 |
    /// | `MoveThreshold` | 이 속도(m/s) 이하이면 멈춘 것으로 본다 |
    /// | `StopDelay` | 멈춘 뒤 대기로 바꾸기까지의 시간 (초) |
    /// | `TurnRate` | 이동 방향으로 도는 빠르기 (`TurnSpeed` 가 0 일 때) |
    /// | `TurnSpeed` | 초당 도는 각도. 0 보다 크면 보는 쪽으로만 걸으며 크게 돈다 |
    /// | `YieldSpeed` | 플레이어가 밀 때 비켜서는 빠르기 |
    /// | `Acceleration` | 서서히 출발하고 멈추는 정도 |
    /// | `WalkMotionSpeed` / `RunMotionSpeed` / `TurnMotionSpeed` | 모션의 제 빠르기. 실제 속도에 맞춰 재생해 발이 미끄러지지 않게 한다 |
    /// | `RunPhase` / `TurnLeftPhase` | 걷기 모션과 견준 달리기, 왼쪽 돌기 모션의 발 박자 |
    /// | `TurnLeftMotion` / `TurnRightMotion` | 크게 돌 때의 모션 |
    /// | `IdleMotion` / `WalkMotion` / `RunMotion` / `FallMotion` / `RollMotion` / `JumpMotion` | 행동별 모션 이름 |
    /// | `JumpHeight` | 제자리에서 뛰어오르는 높이 |
    /// | `JumpTime` | 점프 모션을 쓰는 시간. 이보다 오래 공중에 있으면 떨어지기로 바뀐다 |
    /// | `CanRoll` | 가파른 비탈에서 구르는가 |
    /// | `RollLength` | 구르기 모션이 한 바퀴 도는 동안 나아가는 거리 |
    /// | `ModelFactory` | 모델을 만드는 함수 (리그 공유는 이 안에서) |
    ///
    /// ---
    /// > 떨어지기, 구르기, 점프 모션이 없으면(`FallMotion`, `RollMotion`, `JumpMotion` 이 null) 하던 모션을 그대로 잇는다
    /// > 걷기 모션이 없으면(`WalkMotion` 이 null) 걷기에도 달리기 모션을 쓴다
    /// > `ModelFactory` 가 null 이면 모델 없이 동작한다 (충돌과 행동만)
    /// </summary>
    public class CharacterKind
    {
        /// <summary>종류 이름</summary>
        public string Name { get; set; } = "";

        /// <summary>충돌 캡슐 반지름 (m)</summary>
        public float Radius { get; set; } = 0.3f;

        /// <summary>충돌 캡슐 전체 높이 (m)</summary>
        public float Height { get; set; } = 1.8f;

        /// <summary>발 위치에서 앞뒤로 뻗은 몸통의 길이 (m, 반지름은 뺀 값). 0 이면 사람처럼 원 하나이다. 기본 0.</summary>
        public float HalfLength { get; set; }

        /// <summary>발 위치에서 머리 가운데까지의 거리 (m)</summary>
        public float HeadOffset { get; set; }

        /// <summary>머리 원의 반지름 (m). 0 이면 머리를 따로 보지 않는다. 기본 0.</summary>
        public float HeadRadius { get; set; }

        /// <summary>머리와 목의 아래 높이 (발에서, m)</summary>
        public float HeadBottom { get; set; }

        /// <summary>머리의 위 높이 (발에서, m)</summary>
        public float HeadTop { get; set; }

        /// <summary>발 위치에서 모델 원점까지 앞으로 떨어진 거리 (m). 원점이 엉덩이에 있는 네발짐승은 음수이다. 기본 0.</summary>
        public float ModelOffset { get; set; }

        /// <summary>이 속도(m/s) 이하로 움직이면 걷기, 넘으면 달리기</summary>
        public float WalkSpeed { get; set; } = 2.0f;

        /// <summary>이 속도(m/s) 이하이면 멈춘 것으로 본다</summary>
        public float MoveThreshold { get; set; } = 0.1f;

        /// <summary>멈춘 뒤 대기 동작으로 바꾸기까지의 시간 (초)</summary>
        public float StopDelay { get; set; } = 0.15f;

        /// <summary>이동 방향으로 도는 빠르기. 클수록 빨리 돈다. `TurnSpeed` 가 0 일 때 쓴다.</summary>
        public float TurnRate { get; set; } = 12.0f;

        /// <summary>초당 도는 각도 (도). 0 보다 크면 보는 쪽으로만 걸으며 크게 돈다. 기본 0.</summary>
        public float TurnSpeed { get; set; }

        /// <summary>플레이어가 밀 때 비켜서는 빠르기 (m/s). 0 이면 겹친 만큼 바로 비켜선다. 기본 0.</summary>
        public float YieldSpeed { get; set; }

        /// <summary>빨라지고 느려지는 정도 (m/s²). 0 이면 원하는 속도가 바로 된다. `TurnSpeed` 가 있는 종류만 쓴다. 기본 0.</summary>
        public float Acceleration { get; set; }

        /// <summary>걷기 모션의 제 빠르기 (m/s). 원래 빠르기로 재생할 때 발이 뒤로 가는 속도이다. 0 이면 재생 빠르기를 맞추지 않는다. 기본 0.</summary>
        public float WalkMotionSpeed { get; set; }

        /// <summary>달리기 모션의 제 빠르기 (m/s). `WalkMotionSpeed` 가 있을 때 쓴다.</summary>
        public float RunMotionSpeed { get; set; }

        /// <summary>돌기 모션의 제 빠르기 (m/s). `WalkMotionSpeed` 가 있을 때 쓴다.</summary>
        public float TurnMotionSpeed { get; set; }

        /// <summary>달리기 모션의 발 박자에서 걷기 모션의 발 박자를 뺀 값 (한 바퀴의 비율)</summary>
        public float RunPhase { get; set; }

        /// <summary>왼쪽 돌기 모션의 발 박자에서 걷기 모션의 발 박자를 뺀 값 (한 바퀴의 비율). 오른쪽 돌기를 뒤집어 만들었으면 0.5 이다.</summary>
        public float TurnLeftPhase { get; set; }

        /// <summary>체력 최대</summary>
        public float MaxHealth { get; set; } = 100.0f;

        /// <summary>에너지 최대</summary>
        public float MaxEnergy { get; set; } = 100.0f;

        /// <summary>대기 모션 이름</summary>
        public string IdleMotion { get; set; }

        /// <summary>걷기 모션 이름. null 이면 달리기 모션을 쓴다.</summary>
        public string WalkMotion { get; set; }

        /// <summary>달리기 모션 이름</summary>
        public string RunMotion { get; set; }

        /// <summary>왼쪽으로 크게 돌 때의 모션 이름. null 이면 도는 동안 걷기 모션을 쓴다.</summary>
        public string TurnLeftMotion { get; set; }

        /// <summary>오른쪽으로 크게 돌 때의 모션 이름. 발 박자가 걷기와 같아야 한다.</summary>
        public string TurnRightMotion { get; set; }

        /// <summary>떨어지기 모션 이름. null 이면 떨어지는 동안 하던 모션을 그대로 잇는다.</summary>
        public string FallMotion { get; set; }

        /// <summary>구르기 모션 이름. 되풀이 한 번이 앞으로 한 바퀴이다. null 이면 구르는 동안 하던 모션을 그대로 잇는다.</summary>
        public string RollMotion { get; set; }

        /// <summary>가파른 비탈에서 구르는가. 기본 false.</summary>
        public bool CanRoll { get; set; }

        /// <summary>구르기 모션이 한 바퀴 도는 동안 나아가는 거리 (m). 모션의 빠르기를 구르는 속도에 맞춘다.</summary>
        public float RollLength { get; set; } = 2.8f;

        /// <summary>점프 모션 이름. null 이면 점프하는 동안 하던 모션을 그대로 잇는다.</summary>
        public string JumpMotion { get; set; }

        /// <summary>제자리에서 뛰어오르는 높이 (m). 0 이면 뛰지 못한다. 기본 0.</summary>
        public float JumpHeight { get; set; }

        /// <summary>점프 모션을 쓰는 시간 (초). 이보다 오래 공중에 있으면 떨어지기로 바뀐다. 기본 1.05.</summary>
        public float JumpTime { get; set; } = 1.05f;

        /// <summary>모델을 만드는 함수. null 이면 모델이 없다.</summary>
        public CharacterModelFactory ModelFactory { get; set; }

        /// <summary>몸의 모양</summary>
        public CharacterShape Shape => new CharacterShape
        {
            Radius = Radius,
            Height = Height,
            HalfLength = HalfLength,
            HeadOffset = HeadOffset,
            HeadRadius = HeadRadius,
            HeadBottom = HeadBottom,
            HeadTop = HeadTop
        };

        /// <summary>
        /// 행동에 맞는 모션 이름을 돌려준다. null 이면 모션을 바꾸지 않는다.
        /// </summary>
        /// <param name="action">행동</param>
        /// <param name="isLeft">왼쪽으로 도는가 (돌기에만 쓴다)</param>
        public string GetMotionName(CharacterAction action, bool isLeft = false)
        {
            switch (action)
            {
                case CharacterAction.Walk:
                    return WalkMotion ?? RunMotion;
                case CharacterAction.Run:
                    return RunMotion;
                case CharacterAction.Fall:
                    return FallMotion;
                case CharacterAction.Roll:
                    return RollMotion;
                case CharacterAction.Jump:
                    return JumpMotion;
                case CharacterAction.Turn:
                    return isLeft ? TurnLeftMotion : TurnRightMotion;
                default:
                    return IdleMotion;
            }
        }
    }
}