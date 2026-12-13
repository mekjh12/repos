using OpenGL;

namespace Physics
{
    /// <summary>
    /// # 부력 발생기 (Buoyancy)
    /// 물에 잠긴 물체에 부력과 수직 방향 항력을 가하는 힘 발생기
    ///
    /// ## 좌표와 전제
    /// - Z축이 위쪽이다. 수면은 $z = h_w$ 평면이고 물은 정지해 있다
    /// - 물체의 위치 $z$ 는 무게중심의 높이이다
    /// - 중력가속도는 $g = 10$ 으로 고정한다
    ///
    /// ## 잠긴 비율
    /// $d$ 는 `maxDepth` 이며, 물체 높이의 절반에 해당한다.
    ///
    /// $$ s = \frac{h_w + d - z}{2d} \quad (0 \le s \le 1) $$
    ///
    /// | 상태 | 조건 | 가하는 힘 |
    /// |---|---|---|
    /// | 물 밖 | $z \ge h_w + d$ | 없음 |
    /// | 완전히 잠김 | $z \le h_w - d$ | 부력 ($s = 1$) |
    /// | 일부 잠김 | 그 사이 | 부력 + 항력 |
    ///
    /// ## 힘
    /// - 부력: $F_b = \rho V g s$
    /// - 항력: $F_d = -m k v_z$ ($k$ 는 선형 항력 계수)
    ///
    /// > [!WARNING]
    /// > 항력은 **일부 잠겼을 때만** 적용된다. 완전히 잠기면 물의 저항이 없다.
    /// > 항력은 근사값이며 잠긴 비율과 무관하고, 수평 속도에는 작용하지 않는다.
    ///
    /// ## 참고
    /// - http://www.iforce2d.net/b2dtut/buoyancy
    /// - https://box2d.org/downloads/ (Erin Catto의 부력 데모)
    /// </summary>
    public class Buoyancy : BaseForce
    {
        /// <summary>완전히 잠기는 깊이 (m, 수면에서 무게중심까지)</summary>
        float _maxDepth = 1.0f;

        /// <summary>물체의 부피 (m³)</summary>
        float _volume = 1.0f;

        /// <summary>수면의 높이 (z 좌표, m)</summary>
        float _waterHeight = 0.0f;

        /// <summary>액체의 밀도 (kg/m³, 순수한 물은 1000)</summary>
        float _liquidDensity = 1000.0f;

        /// <summary>물의 선형 항력 계수 (Box2D 데모에서 흔히 쓰는 값 5.0)</summary>
        float _linearDrag = 5.0f;

        /// <summary>
        /// 부력 발생기를 만든다.
        /// </summary>
        /// <param name="maxDepth">완전히 잠기는 깊이 (m, 물체 높이의 절반)</param>
        /// <param name="volume">물체의 부피 (m³)</param>
        /// <param name="waterHeight">수면의 높이 (z 좌표, m)</param>
        /// <param name="liquidDensity">액체의 밀도 (kg/m³). 물 1000, 바닷물 1020~1030, 사해 약 1250</param>
        public Buoyancy(float maxDepth, float volume, float waterHeight, float liquidDensity = 1000.0f)
        {
            _maxDepth = maxDepth;
            _volume = volume;
            _waterHeight = waterHeight;
            _liquidDensity = liquidDensity;
        }

        /// <summary>
        /// 잠긴 정도에 따라 부력과 항력을 물체에 더한다. 무한 질량이면 무시한다.
        /// </summary>
        /// <param name="rigidBody">힘을 받을 물체</param>
        /// <param name="duration">스텝 시간 (초, 여기서는 쓰지 않는다)</param>
        public override void UpdateForce(PhysicsBody rigidBody, float duration)
        {
            if (!rigidBody.HasFiniteMass) return;

            // 무게중심의 높이
            float depth = rigidBody.Position.z;

            // 물 밖이면 부력이 없다.
            if (depth >= _waterHeight + _maxDepth) return;

            Vertex3f force = Vertex3f.Zero;

            // 완전히 잠긴 경우: 부력만 가한다.
            if (depth <= _waterHeight - _maxDepth)
            {
                force.z = _liquidDensity * _volume * 10.0f; // g = 10
                rigidBody.AddForce(force);
                return;
            }

            // 일부만 잠긴 경우: 잠긴 비율만큼 부력을 가한다.
            force.z = _liquidDensity * _volume * ((_maxDepth + _waterHeight - depth) / (2 * _maxDepth)) * 10.0f; // g = 10

            // 수직 속도에 반대 방향인 항력을 더한다. (물의 속도는 0으로 본다.)
            float dragForce = (rigidBody.Mass * _linearDrag) * (-rigidBody.Velocity.z);
            force.z += dragForce;

            rigidBody.AddForce(force);
        }
    }
}