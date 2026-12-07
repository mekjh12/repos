using OpenGL;
using ZetaExt;

namespace Physics.Collision
{
    /// <summary>
    /// 충돌 원뿔. 축은 강체의 로컬 Z축이고 원점은 무게중심이다.<br/>
    /// 밑면 중심은 로컬 z = -h/4, 꼭짓점은 z = +3h/4 이다.<br/>
    /// 평면·구와는 전용 해석식(CollisionDetector.ConeAndHalfPlane, SphereAndCone)으로 충돌하고,
    /// 상자·원기둥·원뿔과는 ④단계(MPR) 전까지 외접 상자(<see cref="Proxy"/>)로 근사한다.
    /// </summary>
    public class CollisionCone : CollisionPrimitive
    {
        float _radius;            // 밑면 반지름
        float _height;            // 전체 높이
        float _slant;             // 빗변 길이 (밑면 테두리에서 꼭짓점까지)
        Vertex3f _axis = new Vertex3f(0.0f, 0.0f, 1.0f);   // 월드 축 (단위벡터, 밑면에서 꼭짓점 방향)
        Vertex3f _axisX = new Vertex3f(1.0f, 0.0f, 0.0f);  // 월드 공간의 로컬 x축 (축에 수직)
        Vertex3f _axisY = new Vertex3f(0.0f, 1.0f, 0.0f);  // 월드 공간의 로컬 y축 (축에 수직)
        CollisionBox _proxy;      // 임시 근사용 외접 상자

        /// <summary>
        /// 밑면 반지름
        /// </summary>
        public float Radius => _radius;

        /// <summary>
        /// 전체 높이
        /// </summary>
        public float Height => _height;

        /// <summary>
        /// 무게중심 기준 로컬 밑면 중심의 z (-h/4)
        /// </summary>
        public float BaseZ => _height * -0.25f;

        /// <summary>
        /// 무게중심 기준 로컬 꼭짓점의 z (+3h/4)
        /// </summary>
        public float ApexZ => _height * 0.75f;

        /// <summary>
        /// 빗변 길이 (밑면 테두리에서 꼭짓점까지)
        /// </summary>
        public float SlantLength => _slant;

        /// <summary>
        /// 월드 공간의 원뿔 축(단위벡터)
        /// </summary>
        public Vertex3f Axis => _axis;

        /// <summary>
        /// 월드 공간의 로컬 x축(단위벡터). 원뿔 축에 수직이며, 밑면 테두리 점의 방향을 안정적으로 정하는 데 쓴다.
        /// </summary>
        public Vertex3f AxisX => _axisX;

        /// <summary>
        /// 월드 공간의 로컬 y축(단위벡터). 원뿔 축에 수직이다.
        /// </summary>
        public Vertex3f AxisY => _axisY;

        /// <summary>
        /// 볼록체끼리의 충돌(④단계 전)에 쓰는 임시 근사용 외접 상자.
        /// 상자의 중심은 원뿔의 기하 중심(무게중심에서 +h/4)이다.
        /// </summary>
        public CollisionBox Proxy => _proxy;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="body">연결할 강체</param>
        /// <param name="radius">밑면 반지름</param>
        /// <param name="height">전체 높이</param>
        public CollisionCone(RigidBody body, float radius, float height) : base(body, PrimitiveType.Cone)
        {
            _radius = radius;
            _height = height;
            _slant = (float)System.Math.Sqrt(radius * radius + height * height);
            _proxy = new CollisionBox(body, new Vertex3f(radius, radius, height * 0.5f));
            _proxy.LocalCenter = new Vertex3f(0.0f, 0.0f, height * 0.25f);
        }

        /// <summary>
        /// 강체의 현재 자세로 위치와 축을 갱신한다.
        /// </summary>
        public override void Refresh()
        {
            _position = _body.Position;
            Matrix4x4f m = _body.TransformMatrix;
            _axis = m.Column2.xyz().Normalized;
            _axisX = m.Column0.xyz().Normalized;
            _axisY = m.Column1.xyz().Normalized;
            _proxy.Refresh();
        }
    }
}