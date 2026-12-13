using FastMath;
using OpenGL;
using Physics.Mathematics;
using System;
using ZetaExt;

namespace Physics
{
    /// <summary>
    /// # 캡슐 강체 (RigidCapsule)
    /// 축은 로컬 Z축이며 높이는 반구까지 포함한 전체 높이이다
    ///
    /// ## 속성 한눈에 보기
    /// > `RigidBody` 의 속성은 그대로 쓴다
    ///
    /// - `Radius` : 반지름
    /// - `Height` : 전체 높이 (로컬 Z축 방향, 반구 포함)
    /// - `HalfLength` : 중심 선분의 반 길이 = `Height / 2 - Radius`
    ///
    /// ## 관성텐서
    /// 원기둥 부분과 두 반구(합쳐서 구 하나)를 부피 비율로 나눠 평행축 정리로 합친다
    ///
    /// | 축 | 식 |
    /// |---|---|
    /// | Z | `m원기둥 * r^2 / 2 + m구 * 2 r^2 / 5` |
    /// | X, Y | `m원기둥 * (r^2 / 4 + L^2 / 12) + m구 * (2 r^2 / 5 + L^2 / 4 + 3 L r / 8)` |
    ///
    /// > L 은 원기둥 부분의 길이 (`2 * HalfLength`)
    /// ! 전체 높이가 지름보다 작으면 `HalfLength` 는 0 이 되어 구와 같아진다
    /// </summary>
    public class RigidCapsule : RigidBody
    {
        float _radius;       // 반지름
        float _height;       // 전체 높이 (반구 포함)
        float _halfLength;   // 중심 선분의 반 길이

        /// <summary>캡슐의 반지름</summary>
        public float Radius => _radius;

        /// <summary>캡슐의 전체 높이 (반구 포함)</summary>
        public float Height => _height;

        /// <summary>중심 선분의 반 길이</summary>
        public float HalfLength => _halfLength;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="matter">물질</param>
        /// <param name="radius">반지름</param>
        /// <param name="height">전체 높이 (반구 포함)</param>
        public RigidCapsule(Matter matter, float radius, float height) : base(matter)
        {
            _radius = radius;
            _halfLength = Math.Max(0.0f, height * 0.5f - radius);
            _height = 2.0f * (_halfLength + radius);

            // 부피 = 원기둥 + 구
            float length = 2.0f * _halfLength;
            Volume = (float)(MathFast.PI * _radius * _radius * length + 4.0 / 3.0 * MathFast.PI * _radius * _radius * _radius);
            CalculateMass();

            // 로컬공간 관성텐서를 지정한다.
            InitInertiaTensor();

            // 충돌 원형을 한 번만 만들어 연결한다.
            Primitive = new CollisionCapsule(this, _radius, _halfLength);
        }

        /// <summary>
        /// 강체의 모양에 따라 관성텐서를 지정한다.
        /// - 질량을 원기둥 부분과 구 부분의 부피 비율로 나눈다
        /// </summary>
        protected override void InitInertiaTensor()
        {
            float r2 = _radius * _radius;
            float length = 2.0f * _halfLength;
            float pi = (float)MathFast.PI;

            float cylinderVolume = pi * r2 * length;
            float sphereVolume = 4.0f / 3.0f * pi * r2 * _radius;
            float total = cylinderVolume + sphereVolume;

            float cylinderMass = total > 0.0f ? Mass * cylinderVolume / total : 0.0f;
            float sphereMass = Mass - cylinderMass;

            float izz = cylinderMass * r2 * 0.5f + sphereMass * 0.4f * r2;
            float ixx = cylinderMass * (r2 * 0.25f + length * length / 12.0f)
                      + sphereMass * (0.4f * r2 + length * length * 0.25f + 3.0f * length * _radius / 8.0f);

            Matrix3x3f imat = Matrix3x3f.Identity;
            imat[0, 0] = ixx;
            imat[1, 1] = ixx;
            imat[2, 2] = izz;
            _inverseInertiaTensor = InertiaTensor.InverseDiagonal(imat);
        }

        /// <summary>
        /// 강체의 모양에 따라 AABB 바운딩볼륨을 계산한다.
        /// - 월드 반폭_i = |축_i| * 반길이 + 반지름 (중심 선분의 두 끝 구를 감싼다)
        /// </summary>
        protected override void CalculateBoundingVolume()
        {
            Vertex3f axis = TransformMatrix.Column2.xyz();
            Vertex3f half = new Vertex3f(
                Math.Abs(axis.x) * _halfLength + _radius,
                Math.Abs(axis.y) * _halfLength + _radius,
                Math.Abs(axis.z) * _halfLength + _radius);

            AABB = Aabb.FromCenterHalfSize(Position, half);
        }

        /// <summary>
        /// 충돌 원형(CollisionCapsule)의 위치와 축을 갱신한다. 원형은 생성자에서 한 번만 만든다.
        /// </summary>
        protected override void CalculatePrimitive()
        {
            Primitive.UpdatePose();
        }
    }
}