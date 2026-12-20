using Animate;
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
    /// | `WalkSpeed` | 이 속도(m/s) 이하이면 걷기, 넘으면 달리기 |
    /// | `MoveThreshold` | 이 속도(m/s) 이하이면 멈춘 것으로 본다 |
    /// | `StopDelay` | 멈춘 뒤 대기로 바꾸기까지의 시간 (초) |
    /// | `TurnRate` | 이동 방향으로 도는 빠르기 |
    /// | `IdleMotion` / `WalkMotion` / `RunMotion` | 행동별 모션 이름 |
    /// | `ModelFactory` | 모델을 만드는 함수 (리그 공유는 이 안에서) |
    ///
    /// ---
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

        /// <summary>이 속도(m/s) 이하로 움직이면 걷기, 넘으면 달리기</summary>
        public float WalkSpeed { get; set; } = 2.0f;

        /// <summary>이 속도(m/s) 이하이면 멈춘 것으로 본다</summary>
        public float MoveThreshold { get; set; } = 0.1f;

        /// <summary>멈춘 뒤 대기 동작으로 바꾸기까지의 시간 (초)</summary>
        public float StopDelay { get; set; } = 0.15f;

        /// <summary>이동 방향으로 도는 빠르기. 클수록 빨리 돈다.</summary>
        public float TurnRate { get; set; } = 12.0f;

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

        /// <summary>모델을 만드는 함수. null 이면 모델이 없다.</summary>
        public CharacterModelFactory ModelFactory { get; set; }

        /// <summary>
        /// 행동에 맞는 모션 이름을 돌려준다.
        /// </summary>
        public string GetMotionName(CharacterAction action)
        {
            switch (action)
            {
                case CharacterAction.Walk:
                    return WalkMotion ?? RunMotion;
                case CharacterAction.Run:
                    return RunMotion;
                default:
                    return IdleMotion;
            }
        }
    }
}