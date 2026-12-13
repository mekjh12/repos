using Geometry;
using OpenGL;
using Physics.Collision;
using Physics.Mathematics;
using ZetaExt;

namespace Physics
{
    /// <summary>
    /// # 직육면체 강체 (RigidCube)
    /// 세 축의 반 크기로 정해지는 상자
    ///
    /// ## 속성 한눈에 보기
    /// > `RigidBody` 의 속성은 그대로 쓴다
    ///
    /// - `Xscale` : x축 반 크기
    /// - `Yscale` : y축 반 크기
    /// - `Zscale` : z축 반 크기
    ///
    /// ---
    /// > AABB 는 꼭짓점 배열 없이 해석식으로 구하므로 힙 할당이 없다
    /// </summary>
    public class RigidCube : RigidBody
    {
        float _xscale;   // x축 반 크기
        float _yscale;   // y축 반 크기
        float _zscale;   // z축 반 크기

        /// <summary>x축 반 크기</summary>
        public float Xscale => _xscale;

        /// <summary>y축 반 크기</summary>
        public float Yscale => _yscale;

        /// <summary>z축 반 크기</summary>
        public float Zscale => _zscale;

        /// <summary>
        /// 생성자
        /// </summary>
        public RigidCube(Matter matter, float xscale = 1.0f, float yscale = 1.0f, float zscale = 1.0f) : base(matter)
        {
            _xscale = xscale;
            _yscale = yscale;
            _zscale = zscale;

            // 부피를 계산한다.
            Volume = 2.0f * _xscale * 2.0f * _yscale * 2.0f * _zscale;
            CalculateMass();

            // 로컬공간 관성텐서를 지정한다.
            InitInertiaTensor();

            // 충돌 원형을 한 번만 만들어 연결한다.
            Primitive = new CollisionBox(this, new Vertex3f(_xscale, _yscale, _zscale));
        }

        /// <summary>
        /// 강체의 모양에 따라 관성텐서를 지정한다.
        /// </summary>
        protected override void InitInertiaTensor()
        {
            _inverseInertiaTensor = InertiaTensor.InverseDiagonal(
                InertiaTensor.Cube(Mass, 2 * _xscale, 2 * _yscale, 2 * _zscale));
        }

        /// <summary>
        /// 강체의 회전과 이동을 고려하여 AABB(Axis-Aligned Bounding Box) 바운딩 볼륨을 계산한다.
        /// - 꼭짓점 배열 없이 해석식(월드 반폭_i = Σ|R_ij|·half_j)으로 구하므로 힙 할당이 없다
        /// </summary>
        protected override void CalculateBoundingVolume()
        {
            AABB = Aabb.FromBox(TransformMatrix, new Vertex3f(_xscale, _yscale, _zscale));
        }

        /// <summary>
        /// 충돌 원형(CollisionBox)의 위치와 축을 갱신한다. 원형은 생성자에서 한 번만 만든다.
        /// </summary>
        protected override void CalculatePrimitive()
        {
            Primitive.UpdatePose();
        }
    }
}