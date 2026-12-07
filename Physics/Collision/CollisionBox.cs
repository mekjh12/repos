using FastMath;
using OpenGL;
using System;
using ZetaExt;

namespace Physics.Collision
{
    /// <summary>
    /// 충돌 상자.<br/>
    /// 월드 축과 변환행렬은 <see cref="Refresh"/>에서 한 번 계산해 저장한다.
    /// 원기둥·원뿔의 임시 근사(대용 상자)로도 쓰이며, 이때는 <see cref="LocalCenter"/>로 상자 중심이 강체 원점에서 벗어난다.
    /// </summary>
    public class CollisionBox : CollisionPrimitive
    {
        Vertex3f _halfSize;                          // 박스의 반의 크기
        Vertex3f _localCenter = Vertex3f.Zero;       // 강체 원점에서 상자 중심까지의 로컬 오프셋
        bool _hasOffset = false;                     // 오프셋이 있는지 여부
        Vertex3f _axisX = new Vertex3f(1.0f, 0.0f, 0.0f);            // 월드 x축 (단위벡터)
        Vertex3f _axisY = new Vertex3f(0.0f, 1.0f, 0.0f);            // 월드 y축 (단위벡터)
        Vertex3f _axisZ = new Vertex3f(0.0f, 0.0f, 1.0f);            // 월드 z축 (단위벡터)
        Matrix4x4f _transform = Matrix4x4f.Identity; // 상자 중심 기준의 월드 변환행렬

        /// <summary>
        /// 박스의 반의 크기
        /// </summary>
        public Vertex3f HalfSize
        {
            get => _halfSize;
            set => _halfSize = value;
        }

        /// <summary>
        /// 강체 원점에서 상자 중심까지의 로컬 오프셋. 일반 상자는 0이다.
        /// </summary>
        public Vertex3f LocalCenter
        {
            get => _localCenter;
            set
            {
                _localCenter = value;
                _hasOffset = value != Vertex3f.Zero;
            }
        }

        /// <summary>
        /// 상자 중심 기준의 월드 변환행렬. 오프셋이 없으면 강체의 변환행렬과 같다.
        /// </summary>
        public Matrix4x4f Transform
        {
            get => _transform;
        }

        /// <summary>
        /// 상자의 질량중심으로부터의 x축 월드벡터
        /// </summary>
        public Vertex3f Axisx => _axisX;

        /// <summary>
        /// 상자의 질량중심으로부터의 Y축 월드벡터
        /// </summary>
        public Vertex3f AxisY => _axisY;

        /// <summary>
        /// 상자의 질량중심으로부터의 Z축 월드벡터
        /// </summary>
        public Vertex3f AxisZ => _axisZ;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="body">연결할 강체</param>
        /// <param name="halfSize">반 크기</param>
        public CollisionBox(RigidBody body, Vertex3f halfSize) : base(body, PrimitiveType.Box)
        {
            _halfSize = halfSize;
        }

        /// <summary>
        /// 강체의 현재 자세로 위치, 축, 변환행렬을 갱신한다.
        /// </summary>
        public override void Refresh()
        {
            Matrix4x4f m = _body.TransformMatrix;

            if (_hasOffset)
            {
                // 상자 중심은 강체 원점에서 로컬 오프셋만큼 떨어져 있다.
                Vertex3f center = m.Transform(_localCenter);
                m = _body.Orientation.ToMatrix4x4f(center);
                _position = center;
            }
            else
            {
                _position = _body.Position;
            }

            _transform = m;
            _axisX = m.Column0.xyz().Normalized;
            _axisY = m.Column1.xyz().Normalized;
            _axisZ = m.Column2.xyz().Normalized;
        }

        /// <summary>
        /// 축을 가져온다. 0,1,2는 순서대로 x,y,z축이다.
        /// </summary>
        /// <param name="index"></param>
        /// <returns></returns>
        public Vertex3f Axis(int index)
        {
            if (index == 0) return _axisX;
            else if (index == 1) return _axisY;
            else if (index == 2) return _axisZ;
            else return Vertex3f.Zero;
        }

        /// <summary>
        /// 상자를 완전히 감싼 구의 반지름을 가져온다. <br/>
        /// 상자를 축에 사영한 길이를 반환한다.
        /// </summary>
        /// <param name="axis">축벡터</param>
        /// <returns></returns>
        public float TransformToAxis(Vertex3f axis)
        {
            Vertex3f unitAxis = axis.Normalized;
            return _halfSize.x * MathFast.Abs(unitAxis * _axisX) +
                   _halfSize.y * MathFast.Abs(unitAxis * _axisY) +
                   _halfSize.z * MathFast.Abs(unitAxis * _axisZ);
        }

        /// <summary>
        /// 상자를 축에 사영한 길이의 반지름을 반환한다.
        /// </summary>
        /// <param name="axis"></param>
        /// <returns></returns>
        public float BoxRadius(Vertex3f axis)
        {
            Vertex3f unitAxis = axis.Normalized;
            return _halfSize.x * MathFast.Abs(unitAxis * _axisX) +
                   _halfSize.y * MathFast.Abs(unitAxis * _axisY) +
                   _halfSize.z * MathFast.Abs(unitAxis * _axisZ);
        }
    }
}