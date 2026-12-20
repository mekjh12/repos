using OpenGL;
using ZetaExt;

namespace Animate
{
    /// <summary>
    /// # 다리 TwoBoneIK
    /// 엉덩이 -> 무릎 -> 발목 체인을 푼다
    ///
    /// ## 폴벡터 (무릎이 꺾이는 방향)
    /// - 애니메이션 포즈의 무릎 방향(엉덩이 -> 무릎)을 쓴다
    /// - 캐릭터 정면을 조금 더해 다리가 거의 펴졌을 때도 무릎이 앞을 보게 한다
    /// - 타겟 방향 성분은 `TwoBoneIK.Solve` 가 투영으로 뺀다
    ///
    /// > 목표가 애니메이션 발목과 같으면 무릎도 애니메이션 자리에 온다 -> 평지에서 포즈가 바뀌지 않는다
    /// </summary>
    public class FootTwoBoneIK : TwoBoneIK
    {
        // -----------------------------------------------------------------------
        // 상수
        // -----------------------------------------------------------------------

        private const float POLE_FORWARD_BIAS = 0.1f;   // 무릎 방향에 더하는 정면 성분 (허벅지 길이의 배수)

        // -----------------------------------------------------------------------
        // 생성자
        // -----------------------------------------------------------------------

        /// <summary>
        /// 다리 IK 를 만든다
        /// </summary>
        /// <param name="upperBone">허벅지 (UpLeg)</param>
        /// <param name="lowerBone">종아리 (Leg)</param>
        /// <param name="endBone">발 (Foot)</param>
        public FootTwoBoneIK(Bone upperBone, Bone lowerBone, Bone endBone) :
            base(upperBone, lowerBone, endBone)
        {
        }

        // -----------------------------------------------------------------------
        // 비공개 함수
        // -----------------------------------------------------------------------

        /// <summary>
        /// 무릎 방향 폴벡터를 정한다
        /// - 애니메이션 무릎 방향 + 캐릭터 정면 * (허벅지 길이 * `POLE_FORWARD_BIAS`)
        /// - 무릎이 굽어 있으면 애니메이션 방향이 이기고, 거의 펴져 있으면 정면이 이긴다
        /// ! 다리가 펴져 무릎 성분이 0 에 가까울 때 정면이 없으면 무릎 방향이 매 프레임 뒤집힐 수 있다
        /// </summary>
        /// <param name="targetPositionWorld">발목 목표 (월드)</param>
        /// <param name="poleVector">캐릭터 정면 (월드)</param>
        /// <param name="modelMatrix">모델 행렬</param>
        /// <param name="animator">애니메이터</param>
        /// <returns>정규화 전 폴벡터</returns>
        protected override Vertex3f SolveInternal(Vertex3f targetPositionWorld, Vertex3f poleVector, Matrix4x4f modelMatrix, Animator animator)
        {
            Vertex3f knee = _midWorld - _rootWorld;

            float forwardLength = poleVector.Length();
            if (forwardLength < EPSILON) return knee;

            return knee + poleVector * (POLE_FORWARD_BIAS * _upperLength / forwardLength);
        }
    }
}