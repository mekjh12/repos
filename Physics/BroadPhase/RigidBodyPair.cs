using System;

namespace Physics
{
    /// <summary>
    /// # 강체쌍 (RigidBodyPair)
    /// 광역 충돌을 통과한 두 강체를 한 쌍으로 담는다. 정밀 검사의 입력이다
    ///
    /// ## 속성 한눈에 보기
    /// | 이름 | 설명 |
    /// |---|---|
    /// | `RigidBodyA` | 첫 번째 강체 |
    /// | `RigidBodyB` | 두 번째 강체 |
    ///
    /// ---
    /// > 생성한 뒤에는 바꿀 수 없다 (읽기 전용 구조체)
    /// ! `default(RigidBodyPair)` 로 만들면 두 강체가 모두 null 이다. 생성자로 만든 값만 쓴다
    /// </summary>
    public readonly struct RigidBodyPair
    {
        /// <summary>첫 번째 강체</summary>
        public RigidBody RigidBodyA { get; }

        /// <summary>두 번째 강체</summary>
        public RigidBody RigidBodyB { get; }

        /// <summary>
        /// 강체쌍을 만든다.
        /// - 둘 중 하나라도 null 이면 예외를 던진다
        /// </summary>
        /// <param name="a">첫 번째 강체</param>
        /// <param name="b">두 번째 강체</param>
        public RigidBodyPair(RigidBody a, RigidBody b)
        {
            RigidBodyA = a ?? throw new ArgumentNullException(nameof(a));
            RigidBodyB = b ?? throw new ArgumentNullException(nameof(b));
        }
    }
}