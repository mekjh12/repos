using System;
using System.Collections.Generic;
using OpenGL;

namespace KoreaVillage
{
    /// <summary>
    /// # 만남 (VillagerTalks)
    /// 마을 사람 둘을 짝지어 인사하고 이야기하게 한다
    ///
    /// ## 만나는 두 가지
    /// 1. 지나가다: 걷는 사람이 `GREET_DISTANCE` 안에서 마주치면 서로 인사한다. 그대로 가거나, 다가가 이야기한다
    /// 2. 찾아가서: `VillagerMind` 가 `Talk` 를 고르면 가까운 사람에게 걸어가 인사하고 이야기한다
    ///
    /// ## 순서
    /// `Reach`(땅 살피기) -> `Approach`(다가가기) -> `Greet`(인사) -> `Talk`(번갈아 말하기) -> `Part`(헤어지는 인사)
    /// - 지나가다 만나면 `Greet` 부터 시작한다
    ///
    /// ---
    /// > 신분이 낮은 쪽이, 신분이 같으면 젊은 쪽이 더 깊이 숙인다 (`VillagerHome.Standing`)
    /// > 한 번 만난 둘은 `MEET_REST` 동안 다시 만나지 않는다
    /// ! 메인 스레드 전용이다
    /// </summary>
    internal sealed class VillagerTalks
    {
        private const float LOOK_TIME = 0.5f;           // 마주치는 사람을 찾는 간격 (초)
        private const float GREET_DISTANCE = 3.2f;      // 이 안에서 마주치면 인사한다 (m)
        private const float INVITE_DISTANCE = 10.0f;    // 이야기하러 찾아가는 가장 먼 거리 (m)
        private const float TALK_DISTANCE = 1.25f;      // 마주 서는 거리 (m)
        private const float NEAR_ENOUGH = 2.0f;         // 다가가다 막혀도 이 안이면 이야기한다 (m)
        private const float LOST_DISTANCE = 4.0f;       // 이야기하다 이보다 멀어지면 그만둔다 (m)
        private const float FACING = 0.2f;              // 이보다 서로를 향해야 마주친 것이다 (코사인)
        private const float GREET_TIME = 2.5f;          // 인사하는 시간 (초). 돌아서고 숙였다 일어난다
        private const float BOW_DELAY = 0.45f;          // 돌아선 뒤 숙이기까지의 시간 (초)
        private const float APPROACH_TIME = 14.0f;      // 다가가는 가장 긴 시간 (초)
        private const float TALK_CHANCE = 0.45f;        // 지나가다 인사한 뒤 이야기할 가능성
        private const float MIN_TALK = 14.0f;           // 가장 짧은 이야기 (초)
        private const float MAX_TALK = 45.0f;           // 가장 긴 이야기 (초)
        private const float MIN_TURN = 2.5f;            // 한 사람이 말하는 가장 짧은 시간 (초)
        private const float MAX_TURN = 7.0f;            // 한 사람이 말하는 가장 긴 시간 (초)
        private const float MEET_REST = 100.0f;         // 만난 둘이 다시 만나기까지의 시간 (초)
        private const float BOW_EQUAL = 18.0f;          // 신분이 같을 때 숙이는 각도 (도)
        private const float BOW_RANK = 11.0f;           // 신분이 한 단계 다를 때마다 더하거나 빼는 각도 (도)
        private const float BOW_LEAST = 6.0f;           // 가장 얕은 인사 (도)
        private const float BOW_MOST = 42.0f;           // 가장 깊은 인사 (도)

        private enum Phase { Reach, Approach, Greet, Talk, Part }

        // 둘의 만남 하나
        private sealed class Meeting
        {
            public Villager First;          // 다가가는 사람
            public Villager Second;         // 기다리는 사람
            public Phase Phase;             // 지금 하는 일
            public float Time;              // 그 일을 시작한 뒤 지난 시간 (초)
            public float Left;              // 이야기가 끝나기까지 남은 시간 (초)
            public float TurnLeft;          // 지금 말하는 사람의 남은 시간 (초)
            public bool IsFirstSpeaking;    // 다가간 사람이 말하는 중인가
            public bool HasBowed;           // 숙이기 시작했는가
            public bool WillTalk;           // 인사한 뒤 이야기하는가
        }

        private readonly List<Meeting> _meetings = new List<Meeting>();                 // 지금의 만남
        private readonly Dictionary<(long, long), float> _rests = new Dictionary<(long, long), float>();   // 만난 둘이 쉬는 남은 시간 (초)
        private readonly List<(long, long)> _keys = new List<(long, long)>();           // 쉬는 둘의 번호 (재사용)
        private readonly Random _random = new Random();                                 // 난수
        private float _timer;                                                           // 다시 찾기까지 남은 시간 (초)

        /// <summary>지금의 만남의 수</summary>
        public int Count => _meetings.Count;

        /// <summary>만남을 이어 가고, 마주친 사람을 찾는다. 마을 사람을 갱신하기 전에 부른다.</summary>
        /// <param name="duration">지난 시간 (초)</param>
        /// <param name="villagers">지금 있는 사람</param>
        /// <param name="canProbe">이번 프레임에 땅을 살펴도 되는가. 살폈으면 false 로 바꾼다</param>
        public void Update(float duration, IReadOnlyList<Villager> villagers, ref bool canProbe)
        {
            for (int i = _meetings.Count - 1; i >= 0; i--)
                if (!Continue(_meetings[i], duration, ref canProbe)) End(i);

            _timer -= duration;
            if (_timer > 0.0f) return;

            _timer = LOOK_TIME;
            CoolDown(LOOK_TIME);
            for (int i = 0; i < villagers.Count; i++)
                for (int j = i + 1; j < villagers.Count; j++) TryPassing(villagers[i], villagers[j]);
        }

        /// <summary>찾아가 이야기할 만한 가장 가까운 사람. 없으면 null</summary>
        public Villager FindNeighbor(Villager villager, IReadOnlyList<Villager> villagers)
        {
            float nearest = INVITE_DISTANCE;
            Villager found = null;
            for (int i = 0; i < villagers.Count; i++)
            {
                Villager other = villagers[i];
                if (other == villager || !other.IsFree || _rests.ContainsKey(GetKey(villager, other))) continue;

                float distance = GetDistance(villager.Character.FootWorld, other.Character.FootWorld);
                if (distance >= nearest) continue;

                nearest = distance;
                found = other;
            }
            return found;
        }

        /// <summary>찾아가 이야기하게 한다.</summary>
        public void Invite(Villager villager, Villager neighbor)
        {
            Begin(villager, neighbor, Phase.Reach, true);
        }

        /// <summary>사라지는 사람의 만남을 그친다.</summary>
        public void Cancel(Villager villager)
        {
            for (int i = _meetings.Count - 1; i >= 0; i--)
                if (_meetings[i].First == villager || _meetings[i].Second == villager) End(i);
        }

        /// <summary>모두 잊는다.</summary>
        public void Clear()
        {
            _meetings.Clear();
            _rests.Clear();
        }

        // 걷다가 마주친 둘이면 인사하게 한다.
        private void TryPassing(Villager a, Villager b)
        {
            if (!a.IsFree || !b.IsFree || (!a.IsWalking && !b.IsWalking)) return;

            Vertex3f from = a.Character.FootWorld, to = b.Character.FootWorld;
            float dx = to.x - from.x, dy = to.y - from.y;
            float distance = (float)Math.Sqrt(dx * dx + dy * dy);
            if (distance > GREET_DISTANCE || distance < 0.1f) return;

            // 걷는 사람은 상대를 향해 가고 있어야 한다. 서 있는 사람은 등을 보이지만 않으면 된다
            float towardB = (a.Character.Forward.x * dx + a.Character.Forward.y * dy) / distance;
            float towardA = -(b.Character.Forward.x * dx + b.Character.Forward.y * dy) / distance;
            if (towardB < (a.IsWalking ? FACING : -FACING) || towardA < (b.IsWalking ? FACING : -FACING)) return;
            if (_rests.ContainsKey(GetKey(a, b))) return;

            Begin(a.IsWalking ? a : b, a.IsWalking ? b : a, Phase.Greet, _random.NextDouble() < TALK_CHANCE);
        }

        private void Begin(Villager first, Villager second, Phase phase, bool willTalk)
        {
            first.BeginMeeting();
            second.BeginMeeting();
            _meetings.Add(new Meeting { First = first, Second = second, Phase = phase, WillTalk = willTalk });
        }

        private void End(int index)
        {
            Meeting meeting = _meetings[index];
            _meetings.RemoveAt(index);
            _rests[GetKey(meeting.First, meeting.Second)] = MEET_REST;
            meeting.First.EndMeeting();
            meeting.Second.EndMeeting();
        }

        // 만남을 이어 간다. 끝났으면 false.
        private bool Continue(Meeting meeting, float duration, ref bool canProbe)
        {
            Villager first = meeting.First, second = meeting.Second;
            float distance = GetDistance(first.Character.FootWorld, second.Character.FootWorld);
            meeting.Time += duration;
            second.Face(first.Character.FootWorld, duration);

            switch (meeting.Phase)
            {
                case Phase.Reach:
                    first.Face(second.Character.FootWorld, duration);
                    if (!canProbe) return true;

                    canProbe = false;
                    Vertex3f spot = GetSpot(first, second, distance);
                    if (!first.CanWalkTo(spot)) return false;

                    first.WalkTo(spot);
                    Enter(meeting, Phase.Approach);
                    return true;

                case Phase.Approach:
                    if (first.IsWalking && distance > TALK_DISTANCE && meeting.Time < APPROACH_TIME) return true;

                    first.HoldStill();
                    if (distance > NEAR_ENOUGH) return false;
                    Enter(meeting, meeting.HasBowed ? Phase.Talk : Phase.Greet);
                    return true;

                case Phase.Greet:
                    first.Face(second.Character.FootWorld, duration);
                    if (!meeting.HasBowed && meeting.Time > BOW_DELAY)
                    {
                        meeting.HasBowed = true;
                        Bow(first, second, 1.0f);
                    }
                    if (meeting.Time < GREET_TIME) return true;
                    if (!meeting.WillTalk) return false;
                    Enter(meeting, distance > NEAR_ENOUGH ? Phase.Reach : Phase.Talk);
                    return true;

                case Phase.Talk:
                    first.Face(second.Character.FootWorld, duration);
                    if (distance > LOST_DISTANCE) return false;

                    meeting.Left -= duration;
                    if (meeting.Left <= 0.0f)
                    {
                        Enter(meeting, Phase.Part);
                        Bow(first, second, 0.6f);
                        return true;
                    }
                    meeting.TurnLeft -= duration;
                    if (meeting.TurnLeft <= 0.0f) NextSpeaker(meeting);
                    return true;

                default:
                    first.Face(second.Character.FootWorld, duration);
                    return meeting.Time < GREET_TIME;
            }
        }

        private void Enter(Meeting meeting, Phase phase)
        {
            meeting.Phase = phase;
            meeting.Time = 0.0f;
            if (phase != Phase.Talk) return;

            meeting.Left = MIN_TALK + (MAX_TALK - MIN_TALK) * (float)_random.NextDouble();
            meeting.IsFirstSpeaking = _random.Next(2) == 0;
            NextSpeaker(meeting);
        }

        // 말하는 사람을 바꾼다.
        private void NextSpeaker(Meeting meeting)
        {
            meeting.IsFirstSpeaking = !meeting.IsFirstSpeaking;
            meeting.TurnLeft = MIN_TURN + (MAX_TURN - MIN_TURN) * (float)_random.NextDouble();
            meeting.First.Gesture(meeting.IsFirstSpeaking ? VillagerGesture.Talk : VillagerGesture.Listen);
            meeting.Second.Gesture(meeting.IsFirstSpeaking ? VillagerGesture.Listen : VillagerGesture.Talk);
        }

        // 서로 인사한다. 신분이 낮거나 젊은 쪽이 더 숙인다.
        private static void Bow(Villager a, Villager b, float share)
        {
            float gap = (b.Home.Standing - a.Home.Standing) * BOW_RANK;
            a.Gesture(VillagerGesture.Bow, Math.Max(BOW_LEAST, Math.Min(BOW_MOST, BOW_EQUAL + gap)) * share);
            b.Gesture(VillagerGesture.Bow, Math.Max(BOW_LEAST, Math.Min(BOW_MOST, BOW_EQUAL - gap)) * share);
        }

        // 기다리는 사람 앞의, 마주 설 자리
        private static Vertex3f GetSpot(Villager first, Villager second, float distance)
        {
            Vertex3f from = second.Character.FootWorld, to = first.Character.FootWorld;
            float share = distance > TALK_DISTANCE ? TALK_DISTANCE / distance : 1.0f;
            return new Vertex3f(from.x + (to.x - from.x) * share, from.y + (to.y - from.y) * share, to.z);
        }

        private void CoolDown(float time)
        {
            _keys.Clear();
            _keys.AddRange(_rests.Keys);
            for (int i = 0; i < _keys.Count; i++)
            {
                float left = _rests[_keys[i]] - time;
                if (left > 0.0f) _rests[_keys[i]] = left;
                else _rests.Remove(_keys[i]);
            }
        }

        private static (long, long) GetKey(Villager a, Villager b)
        {
            return a.Home.Key < b.Home.Key ? (a.Home.Key, b.Home.Key) : (b.Home.Key, a.Home.Key);
        }

        private static float GetDistance(Vertex3f a, Vertex3f b)
        {
            float dx = a.x - b.x, dy = a.y - b.y;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }
    }
}
