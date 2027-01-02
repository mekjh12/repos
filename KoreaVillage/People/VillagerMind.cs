using System;

namespace KoreaVillage
{
    /// <summary>마을 사람이 할 수 있는 행동의 목록</summary>
    public enum VillagerActKind
    {
        Stand,      // 서 있기
        Wander,     // 서성이기
        GoTo,       // 그곳으로 가기 (아직 쓰지 않는다)
        Look,       // 가까이 온 사람을 쳐다보기
        Talk,       // 가까운 사람에게 가서 이야기하기
        GoHome,     // 집 쪽으로 가기. 밤이면 집에 들어간다
        Flee        // 달아나기 (아직 쓰지 않는다)
    }

    /// <summary>
    /// 고른 행동 하나
    /// </summary>
    public struct VillagerAct
    {
        /// <summary>행동</summary>
        public VillagerActKind Kind;

        /// <summary>서 있거나 쳐다보는 시간 (초)</summary>
        public float Time;

        /// <summary>서 있을 때의 몸짓 모션 이름. null 이면 숨 쉬며 선다</summary>
        public string Gesture;
    }

    /// <summary>
    /// 행동을 고를 때 알려 주는 형편
    /// </summary>
    public struct VillagerView
    {
        /// <summary>누구인가</summary>
        public VillagerHome Who;

        /// <summary>시각 (0 ~ 24)</summary>
        public float Hour;

        /// <summary>집에서 떨어진 거리 (m)</summary>
        public float HomeDistance;

        /// <summary>주인공까지의 거리 (m)</summary>
        public float PlayerDistance;

        /// <summary>주인공이 방금 가까이 와서 부른 것인가</summary>
        public bool IsPlayerNear;

        /// <summary>찾아가 이야기할 만한 사람이 가까이 있는가</summary>
        public bool HasNeighbor;

        /// <summary>그 사람의 종류 (`HasNeighbor` 일 때)</summary>
        public VillagerKind Neighbor;

        /// <summary>집에 들어갈 시각인가</summary>
        public bool IsHomeTime;

        /// <summary>바로 앞에 한 행동</summary>
        public VillagerActKind Last;
    }

    /// <summary>
    /// # 행동 고르기 (VillagerMind)
    /// 지금의 형편(`VillagerView`)을 받아 행동 목록에서 **하나**를 고른다. 몸으로 하는 것은 `Villager` 가 맡는다
    /// - 지금은 규칙과 난수로 고른다
    /// - 말하는 모델(라마)은 이 클래스를 물려받아 `Choose` 를 바꿔 끼운다
    ///
    /// ---
    /// > 늦게 답하는 모델은 답이 올 때까지 이 규칙의 답을 돌려준다
    /// </summary>
    public class VillagerMind
    {
        private const float HOME_LIMIT = 30.0f;         // 집에서 이보다 멀면 집 쪽으로 간다 (m)
        private const float WANDER_CHANCE = 0.55f;      // 서 있다가 걸을 가능성
        private const float TALK_CHANCE = 0.30f;        // 가까이 사람이 있을 때 찾아가 이야기할 가능성
        private const float MIN_STAND = 5.0f;           // 가장 짧게 서 있는 시간 (초)
        private const float MAX_STAND = 25.0f;          // 가장 길게 서 있는 시간 (초)
        private const float LOOK_TIME = 5.0f;           // 쳐다보는 시간 (초)

        private static readonly string[] GESTURES = { null, null, "Idle", "Standing Idle" };     // 서 있을 때의 몸짓

        private readonly Random _random = new Random();     // 난수

        /// <summary>
        /// 다음에 할 행동을 고른다.
        /// </summary>
        /// <param name="view">지금의 형편</param>
        public virtual VillagerAct Choose(VillagerView view)
        {
            if (view.IsPlayerNear) return new VillagerAct { Kind = VillagerActKind.Look, Time = LOOK_TIME };
            if (view.IsHomeTime || view.HomeDistance > HOME_LIMIT) return new VillagerAct { Kind = VillagerActKind.GoHome };
            if (view.HasNeighbor && view.Last != VillagerActKind.Talk && _random.NextDouble() < TALK_CHANCE)
                return new VillagerAct { Kind = VillagerActKind.Talk };

            if (view.Last != VillagerActKind.Wander && _random.NextDouble() < WANDER_CHANCE)
                return new VillagerAct { Kind = VillagerActKind.Wander };

            return new VillagerAct
            {
                Kind = VillagerActKind.Stand,
                Time = MIN_STAND + (float)_random.NextDouble() * (MAX_STAND - MIN_STAND),
                Gesture = GESTURES[_random.Next(GESTURES.Length)]
            };
        }
    }
}
