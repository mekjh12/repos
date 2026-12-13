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
    /// # 원기둥 강체 (RigidCylinder)
    /// 축은 로컬 Z축이며 높이는 전체 높이이다
    ///
    /// ## 속성 한눈에 보기
    /// > `RigidBody` 의 속성은 그대로 쓴다
    ///
    /// - `Radius` : 원기둥의 반지름
    /// - `Height` : 원기둥의 전체 높이 (로컬 Z축 방향)
    /// </summary>
    public class RigidCylinder : RigidBody
    {
        float _radius; // 반지름
        float _height; // 전체 높이 (로컬 Z축 방향)

        /// <summary>원기둥의 반지름</summary>
        public float Radius => _radius;

        /// <summary>원기둥의 전체 높이</summary>
        public float Height => _height;

        /// <summary>
        /// 생성자
        /// </summary>
        public RigidCylinder(Matter matter, float radius, float height) : base(matter)
        {
            _radius = radius;
            _height = height;

            // 부피를 계산한다.
            Volume = (float)(MathFast.PI * _radius * _radius * _height);
            CalculateMass();

            // 로컬공간 관성텐서를 지정한다.
            InitInertiaTensor();

            // 충돌 원형을 한 번만 만들어 연결한다.
            Primitive = new CollisionCylinder(this, _radius, _height * 0.5f);
        }

        /// <summary>
        /// 강체의 모양에 따라 관성텐서를 지정한다.
        /// </summary>
        protected override void InitInertiaTensor()
        {
            _inverseInertiaTensor = InertiaTensor.InverseDiagonal(InertiaTensor.Cylinder(Mass, _radius, _height));
        }

        /// <summary>
        /// 강체의 모양에 따라 AABB 바운딩볼륨을 계산한다.
        /// - 회전한 원기둥의 정확한 AABB 를 해석식으로 구한다 (외접 박스보다 작다)
        /// </summary>
        protected override void CalculateBoundingVolume()
        {
            AABB = Aabb.FromCylinder(TransformMatrix, _radius, _height * 0.5f);
        }

        /// <summary>
        /// 충돌 원형(CollisionCylinder)의 위치와 축을 갱신한다. 원형은 생성자에서 한 번만 만든다.
        /// </summary>
        protected override void CalculatePrimitive()
        {
            Primitive.UpdatePose();
        }
    }
}