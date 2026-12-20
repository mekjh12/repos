namespace Animate
{
    public class MotionBlender
    {
        private static Motionable _blendMotion;

        /// <summary>
        /// 두 모션을 섞는 전환 모션을 만든다
        /// - 시작 키프레임: `prevMotion` 의 `prevTime` 에 가장 가까운 키프레임 (시간 0)
        /// - 끝 키프레임: `nextMotion` 의 `nextTime` 에 가장 가까운 키프레임 (시간 `blendingInterval`)
        /// ! 키프레임을 얻지 못하면 해당 쪽은 비워 둔다 (모션이 비어 있는 경우)
        /// </summary>
        /// <param name="name">블렌딩된 모션의 이름</param>
        /// <param name="prevMotion">이전 모션</param>
        /// <param name="prevTime">이전 모션에서의 블렌딩 시작 시간</param>
        /// <param name="nextMotion">다음 모션</param>
        /// <param name="nextTime">다음 모션에서의 블렌딩 종료 시간</param>
        /// <param name="blendingInterval">블렌딩 간격</param>
        /// <returns>블렌딩된 새로운 모션</returns>
        public static Motion BlendMotion(
            string name,
            Motionable prevMotion,
            float prevTime,
            Motionable nextMotion,
            float nextTime,
            float blendingInterval)
        {
            KeyFrame k0 = prevMotion.CloneKeyFrame(prevTime);
            if (k0 != null) k0.TimeStamp = 0;
            KeyFrame k1 = nextMotion.CloneKeyFrame(nextTime);
            if (k1 != null) k1.TimeStamp = blendingInterval;
            Motion blendMotion = new Motion(name, blendingInterval);
            if (k0 != null) blendMotion.AddKeyFrame(k0);
            if (k1 != null) blendMotion.AddKeyFrame(k1);
            return blendMotion;
        }
    }
}