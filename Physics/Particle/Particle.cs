using System.Collections.Generic;

namespace Physics
{
    /// <summary>
    /// # 입자 (Particle)
    /// 점 질량 입자. 회전과 충돌 모양이 없다
    ///
    /// ## 역할
    /// - 선운동·질량·힘 누적·적분은 `PhysicsBody` 에 있다
    /// - 여기서는 그리기용 크기와 힘 등록 번호만 더한다
    ///
    /// ## 속성 한눈에 보기
    /// > `PhysicsBody` 의 속성(`Position`, `Velocity`, `InverseMass` 등)은 그대로 쓴다
    ///
    /// - `HalfSize` : 그리기용 반크기(m). 물리에는 영향이 없다
    /// - `Forces` : 이 입자에 걸린 힘 등록 번호 목록 (읽기 전용 목록)
    ///
    /// ---
    /// ! 충돌 모양이 없으므로 강체와 충돌하지 않는다
    /// TODO: 지형·나무와의 충돌 (정적층 질의)
    /// </summary>
    public class Particle : PhysicsBody
    {
        /// <summary>그리기용 반크기</summary>
        public float HalfSize { get; set; } = 0.1f;

        /// <summary>이 입자에 걸린 힘 등록 번호 목록 (ParticleForceRegistry 가 입자를 지울 때 힘도 함께 지우기 위해 쓴다)</summary>
        public List<int> Forces { get; } = new List<int>();

        /// <summary>
        /// 생성자
        /// </summary>
        public Particle() : base()
        {
        }

        /// <summary>
        /// 힘 등록 번호를 기록한다.
        /// </summary>
        public void AddForceRegistration(int index)
        {
            Forces.Add(index);
        }
    }
}