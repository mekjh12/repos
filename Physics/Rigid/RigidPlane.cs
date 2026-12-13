using System;
using Geometry;
using OpenGL;
using Physics.Collision;
using Physics.Mathematics;
using ZetaExt;

namespace Physics
{
    /// <summary>
    /// # 평면 강체 (RigidPlane)
    /// 움직이지 않는 정적 평면. 질량과 관성이 무한대이다 (역수 0)
    /// - `BodyType` 은 `Static` 으로 정해진다 -> 엔진 그리드의 정적 목록에 들어간다
    ///
    /// ## 속성 한눈에 보기
    /// > `RigidBody` 의 속성은 그대로 쓴다
    ///
    /// - `Normal` : 월드 법선 (읽기 전용, 매 프레임 충돌 원형에서 갱신)
    /// - `Width` : 가로 크기
    /// - `Height` : 세로 크기
    /// - `IsHalfPlane` : 반평면 여부
    ///
    /// ---
    /// > 법선이 로컬 z축이 되도록 자세를 만든다
    /// > 바운딩·관성텐서는 얇은 직육면체(`THICKNESS`)로 계산한다
    /// </summary>
    public class RigidPlane : RigidBody
    {
        const float THICKNESS = 0.01f;   // 평면의 로컬 z 반 두께 (바운딩·관성텐서용)

        Vertex3f _normal;     // 월드 법선
        float _width;         // 가로 크기
        float _height;        // 세로 크기
        bool _isHalfPlane;    // 반평면 여부

        /// <summary>평면의 법선</summary>
        public Vertex3f Normal
        {
            get => _normal;
        }

        /// <summary>평면의 가로 크기</summary>
        public float Width
        {
            get => _width;
            set => _width = value;
        }

        /// <summary>평면의 세로 크기</summary>
        public float Height
        {
            get => _height;
            set => _height = value;
        }

        /// <summary>반평면 여부</summary>
        public bool IsHalfPlane
        {
            get => _isHalfPlane;
            set => _isHalfPlane = value;
        }

        /// <summary>
        /// 생성자
        /// </summary>
        public RigidPlane(Matter matter, Vertex3f normal, Vertex3f position, float width, float height, bool isHalfPlane = true) : base(matter)
        {
            _normal = normal;
            _width = width;
            _height = height;
            Position = position;
            _isHalfPlane = isHalfPlane;

            // 법선이 로컬 z축이 되는 자세를 만든다. (Quat은 값 형식이므로 공유 Identity 오염이 없다.)
            Matrix3x3f rot = new Matrix3x3f();
            Vertex3f z = _normal.Normalized;
            Vertex3f reference = System.Math.Abs(z.z) > 0.99f ? Vertex3f.UnitX : Vertex3f.UnitZ;
            Vertex3f x = z.Cross(reference).Normalized;
            Vertex3f y = z.Cross(x).Normalized;
            rot.Framed(x, y, z);
            Orientation = Quaternion32.FromMatrix3x3f(rot);

            // 부피를 계산한다.
            Volume = _width * _height;
            CalculateMass();

            // 로컬공간 관성텐서를 지정한다.
            InitInertiaTensor();
            IsHalfPlane = isHalfPlane;

            // 평면은 움직이지 않는 정적 물체이다. 질량과 관성이 무한대이므로 역수는 0이다.
            BodyType = BodyType.Static;
            InverseMass = 0.0f;
            _inverseInertiaTensor = new Matrix3x3f();

            // 충돌 원형을 한 번만 만들어 연결한다.
            Primitive = new CollisionPlane(this);
        }

        /// <summary>
        /// 강체의 모양에 따라 관성텐서를 지정한다.
        /// </summary>
        protected override void InitInertiaTensor()
        {
            float w = _width * 0.5f;
            float h = _height * 0.5f;
            _inverseInertiaTensor = InertiaTensor.InverseDiagonal(InertiaTensor.Cube(Mass, w, h, THICKNESS));
        }

        /// <summary>
        /// 강체의 모양에 따라 AABB 바운딩볼륨을 계산한다.
        /// - 평면은 얇은 직육면체로 보고 해석식으로 구한다
        /// </summary>
        protected override void CalculateBoundingVolume()
        {
            float w = _width * 0.5f;
            float h = _height * 0.5f;
            AABB = Aabb.FromBox(TransformMatrix, new Vertex3f(w, h, THICKNESS));
        }

        /// <summary>
        /// 충돌 원형(CollisionPlane)의 법선과 거리를 갱신한다. 원형은 생성자에서 한 번만 만든다.
        /// </summary>
        protected override void CalculatePrimitive()
        {
            Primitive.UpdatePose();

            // 매 프레임마다 자세의 변화가 있을 수 있으므로 법선벡터를 업데이트한다.
            CollisionPlane plane = (CollisionPlane)Primitive;
            _normal = plane.Normal;
            plane.IsHalfPlane = _isHalfPlane;
        }
    }
}