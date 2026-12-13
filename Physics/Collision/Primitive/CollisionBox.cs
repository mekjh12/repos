using FastMath;
using OpenGL;
using ZetaExt;

namespace Physics.Collision
{
    /// <summary>
    /// # 충돌 상자 (CollisionBox)
    /// 반 크기로 정해지는 방향 있는 상자 (OBB)
    ///
    /// ## 동작
    /// - 월드 축과 변환행렬은 `UpdatePose` 에서 한 번 계산해 저장한다
    /// - 원기둥·원뿔의 임시 근사(대용 상자)로도 쓴다
    ///   - 이때는 `LocalCenter` 로 상자 중심이 강체 원점에서 벗어난다
    ///
    /// ## 속성 한눈에 보기
    /// > `CollisionPrimitive` 의 `Position`, `RigidBody` 는 그대로 쓴다
    ///
    /// | 이름 | 설명 |
    /// |---|---|
    /// | `HalfSize` | 박스의 반 크기 |
    /// | `LocalCenter` | 강체 원점에서 상자 중심까지의 로컬 오프셋 (일반 상자는 0) |
    /// | `Transform` | 상자 중심 기준의 월드 변환행렬 (읽기 전용) |
    /// | `AxisX` / `AxisY` / `AxisZ` | 상자의 월드 축 단위벡터 (읽기 전용) |
    ///
    /// ---
    /// ! 옛 이름 `Axisx` 를 `AxisX` 로 바꿨다 (호출하는 곳도 함께 고친다)
    /// </summary>
    public class CollisionBox : CollisionPrimitive
    {
        /// <summary>박스의 반 크기</summary>
        public Vertex3f HalfSize { get; set; }

        /// <summary>강체 원점에서 상자 중심까지의 로컬 오프셋. 일반 상자는 0이다.</summary>
        public Vertex3f LocalCenter { get; set; } = Vertex3f.Zero;

        /// <summary>상자 중심 기준의 월드 변환행렬. 오프셋이 없으면 강체의 변환행렬과 같다.</summary>
        public Matrix4x4f Transform { get; private set; } = Matrix4x4f.Identity;

        /// <summary>상자의 월드 x축 단위벡터</summary>
        public Vertex3f AxisX { get; private set; } = new Vertex3f(1.0f, 0.0f, 0.0f);

        /// <summary>상자의 월드 y축 단위벡터</summary>
        public Vertex3f AxisY { get; private set; } = new Vertex3f(0.0f, 1.0f, 0.0f);

        /// <summary>상자의 월드 z축 단위벡터</summary>
        public Vertex3f AxisZ { get; private set; } = new Vertex3f(0.0f, 0.0f, 1.0f);

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="body">연결할 강체</param>
        /// <param name="halfSize">반 크기</param>
        public CollisionBox(RigidBody body, Vertex3f halfSize) : base(body, PrimitiveType.Box)
        {
            HalfSize = halfSize;
        }

        /// <summary>
        /// 강체의 현재 자세로 위치, 축, 변환행렬을 갱신한다.
        /// </summary>
        public override void UpdatePose()
        {
            Matrix4x4f m = RigidBody.TransformMatrix;

            if (LocalCenter != Vertex3f.Zero)
            {
                // 상자 중심은 강체 원점에서 로컬 오프셋만큼 떨어져 있다.
                Vertex3f center = m.Transform(LocalCenter);
                m = RigidBody.Orientation.ToMatrix4x4f(center);
                Position = center;
            }
            else
            {
                Position = RigidBody.Position;
            }

            Transform = m;
            AxisX = m.Column0.xyz().Normalized;
            AxisY = m.Column1.xyz().Normalized;
            AxisZ = m.Column2.xyz().Normalized;
        }

        /// <summary>
        /// 축을 가져온다.
        /// - 0, 1, 2 는 순서대로 x, y, z 축이다
        /// - 그 밖의 값이면 영벡터를 돌려준다
        /// </summary>
        /// <param name="index">축 번호 (0~2)</param>
        public Vertex3f Axis(int index)
        {
            if (index == 0) return AxisX;
            if (index == 1) return AxisY;
            if (index == 2) return AxisZ;
            return Vertex3f.Zero;
        }

        /// <summary>
        /// 상자를 주어진 축에 사영한 반 길이를 가져온다.
        /// - 분리축 검사에서 상자가 축 위에 차지하는 반지름으로 쓴다
        /// </summary>
        /// <param name="axis">축벡터 (단위벡터가 아니어도 된다)</param>
        public float BoxRadius(Vertex3f axis)
        {
            Vertex3f unitAxis = axis.Normalized;
            return HalfSize.x * MathFast.Abs(unitAxis * AxisX) +
                   HalfSize.y * MathFast.Abs(unitAxis * AxisY) +
                   HalfSize.z * MathFast.Abs(unitAxis * AxisZ);
        }

        /// <summary>
        /// 상자를 축에 사영한 반 길이를 가져온다. `BoxRadius` 와 같다.
        /// </summary>
        /// <param name="axis">축벡터 (단위벡터가 아니어도 된다)</param>
        public float TransformToAxis(Vertex3f axis)
        {
            return BoxRadius(axis);
        }
    }
}