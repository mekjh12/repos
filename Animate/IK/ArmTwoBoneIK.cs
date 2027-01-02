using OpenGL;
using ZetaExt;

namespace Animate
{
    public class ArmTwoBoneIK : TwoBoneIK
    {
        Vertex3f _poleVector3 = default;
        bool _isLeft = false;

        /// <summary>팔꿈치가 향할 방향 (월드). null 이면 목표의 자리에서 구한다</summary>
        public Vertex3f? Pole { get; set; }

        public ArmTwoBoneIK(Bone upperBone, Bone lowerBone, Bone endBone, bool isLeft) :
            base(upperBone, lowerBone, endBone)
        {
            _isLeft = isLeft;
        }

        protected override Vertex3f SolveInternal(Vertex3f targetPositionWorld, Vertex3f poleVector, Matrix4x4f modelMatrix, Animator animator)
        {
            if (Pole.HasValue) return Pole.Value;

            Vertex3f localTarget = modelMatrix.Inversed().Multiply(targetPositionWorld);

            if (_isLeft)
            {
                _poleVector3.x = -localTarget.y;
                _poleVector3.y = localTarget.x;
                _poleVector3.z = 0.0f;
            }
            else
            {
                _poleVector3.x = localTarget.y;
                _poleVector3.y = -localTarget.x;
                _poleVector3.z = 0.0f;
            }

            return _poleVector3;
        }
    }
}