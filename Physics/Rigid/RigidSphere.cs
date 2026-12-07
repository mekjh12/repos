using FastMath;
using Geometry;
using OpenGL;
using Physics.Collision;
using Physics.Mathematics;
using System;
using ZetaExt;

namespace Physics
{
    public class RigidSphere : RigidBody
    {
        float _radius;   // 반지름

        /// <summary>
        /// 구의 반지름
        /// </summary>
        public float Radius => _radius;

        /// <summary>
        /// 생성자
        /// </summary>
        public RigidSphere(Matter matter, float radius) : base(matter)
        {
            _radius = radius;

            // 부피를 계산한다.
            _volume = (float)(1.3333333f * MathFast.PI * _radius * _radius * _radius);
            CalculateMass();

            // 로컬공간 관성텐서를 지정한다.
            InitInertiaTensor();

            // 충돌 원형을 한 번만 만들어 연결한다.
            _primitive = new CollisionSphere(this, _radius);
        }

        /// <summary>
        /// 강체의 모양에 따라 관성텐서를 지정한다.
        /// </summary>
        public override void InitInertiaTensor()
        {
            _inverseInertiaTensor = InertiaTensor.InverseDiagonal(InertiaTensor.Sphere(Mass, _radius));
        }

        /// <summary>
        /// 강체의 모양에 따라 AABB 바운딩볼륨을 계산한다.
        /// 구는 회전과 무관하므로 중심 ± 반지름이다.
        /// </summary>
        public override void CalculateBoundingVolume()
        {
            _aabb = Aabb.FromSphere(_position, _radius);
        }

        /// <summary>
        /// 충돌 원형(CollisionSphere)의 위치를 갱신한다. 원형은 생성자에서 한 번만 만든다.
        /// </summary>
        public override void CalculatePrimitive()
        {
            _primitive.Refresh();
        }
    }
}