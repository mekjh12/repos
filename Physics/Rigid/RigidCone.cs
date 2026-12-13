using FastMath;
using Geometry;
using OpenGL;
using Physics.Collision;
using Physics.Mathematics;
using System;
using ZetaExt;

namespace Physics
{
    /// <summary>
    /// # 원뿔 강체 (RigidCone)
    /// 축은 로컬 Z축이며 높이는 전체 높이이다
    ///
    /// ## 속성 한눈에 보기
    /// > `RigidBody` 의 속성은 그대로 쓴다
    ///
    /// - `Radius` : 원뿔의 밑면 반지름
    /// - `Height` : 원뿔의 전체 높이 (로컬 Z축 방향)
    /// - `BaseZ` : 로컬 밑면 중심의 z = -h/4
    /// - `ApexZ` : 로컬 꼭짓점의 z = +3h/4
    ///
    /// ---
    /// > 강체 원점이 무게중심이므로 밑면과 꼭짓점의 z 가 대칭이 아니다
    /// </summary>
    public class RigidCone : RigidBody
    {
        float _radius; // 밑면 반지름
        float _height; // 전체 높이 (로컬 Z축 방향)

        /// <summary>원뿔의 밑면 반지름</summary>
        public float Radius => _radius;

        /// <summary>원뿔의 전체 높이</summary>
        public float Height => _height;

        /// <summary>로컬 밑면 중심의 z. 강체 원점이 무게중심이므로 -h/4 이다.</summary>
        public float BaseZ => _height * -0.25f;

        /// <summary>로컬 꼭짓점의 z. 강체 원점이 무게중심이므로 +3h/4 이다.</summary>
        public float ApexZ => _height * 0.75f;

        /// <summary>
        /// 생성자
        /// </summary>
        public RigidCone(Matter matter, float radius, float height) : base(matter)
        {
            _radius = radius;
            _height = height;

            // 부피를 계산한다.
            Volume = (float)(MathFast.PI * _radius * _radius * _height / 3.0f);
            CalculateMass();

            // 로컬공간 관성텐서를 지정한다.
            InitInertiaTensor();

            // 충돌 원형을 한 번만 만들어 연결한다.
            Primitive = new CollisionCone(this, _radius, _height);
        }

        /// <summary>
        /// 강체의 모양에 따라 관성텐서를 지정한다.
        /// </summary>
        protected override void InitInertiaTensor()
        {
            _inverseInertiaTensor = InertiaTensor.InverseDiagonal(InertiaTensor.Cone(Mass, _radius, _height));
        }

        /// <summary>
        /// 강체의 모양에 따라 AABB 바운딩볼륨을 계산한다.
        /// - 꼭짓점과 밑면 원판을 함께 감싸는 정확한 AABB 를 해석식으로 구한다
        /// - 강체 원점이 무게중심이므로 밑면 z = -h/4, 꼭짓점 z = +3h/4 이다
        /// </summary>
        protected override void CalculateBoundingVolume()
        {
            AABB = Aabb.FromCone(TransformMatrix, _radius, BaseZ, ApexZ);
        }

        /// <summary>
        /// 충돌 원형(CollisionCone)의 위치와 축을 갱신한다. 원형은 생성자에서 한 번만 만든다.
        /// </summary>
        protected override void CalculatePrimitive()
        {
            Primitive.UpdatePose();
        }
    }
}