using Common.Mathematics;
using OpenGL;
using ZetaExt;

namespace Foliage.LSystem
{
    /// <summary>
    /// Pose 구조체 확장 메서드.
    /// Forward/Up/Left 방향 벡터와 행렬 변환을 제공한다.
    /// </summary>
    public static class PoseExtensions
    {
        /// <summary>
        /// 현재 쿼터니온이 가리키는 전방(+Z) 벡터를 반환한다.
        /// </summary>
        public static Vertex3f Forward(this Pose pose)
        {
            Matrix4x4f mat = (Matrix4x4f)pose;
            return mat.GetForwardVector();
        }

        /// <summary>
        /// 현재 쿼터니온의 상(+Y) 벡터를 반환한다.
        /// </summary>
        public static Vertex3f Up(this Pose pose)
        {
            Matrix4x4f mat = (Matrix4x4f)pose;
            return mat.GetUpVector();
        }

        /// <summary>
        /// 현재 쿼터니온의 우(+X) 벡터를 반환한다.
        /// Matrix4x4F에는 GetRightVector()만 있으므로 Right로 변경.
        /// </summary>
        public static Vertex3f Left(this Pose pose)
        {
            Matrix4x4f mat = (Matrix4x4f)pose;
            return mat.GetRightVector();
        }

        /// <summary>
        /// Pose를 Matrix4x4f로 변환한다.
        /// Common.Mathematics.Pose는 explicit operator Matrix4x4f(Pose)를 갖고 있으므로
        /// (Matrix4x4f)pose 캐스트를 사용한다.
        /// </summary>
        public static Matrix4x4f ToMatrix4x4f(this Pose pose)
            => (Matrix4x4f)pose;
    }
}