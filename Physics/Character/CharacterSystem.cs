using OpenGL;
using System;
using System.Collections.Generic;

namespace Physics.Characters
{
    /// <summary>
    /// 캐릭터가 디딜 바닥의 높이. 지형과 구조물 중 디딜 수 있는 가장 높은 면이다. 없으면 null
    /// - 발 높이를 받는 까닭: 올라설 수 없을 만큼 높은 면을 거르기 위해서이다
    /// </summary>
    /// <param name="x">캐릭터 월드 X</param>
    /// <param name="y">캐릭터 월드 Y</param>
    /// <param name="footZ">지금 발 높이</param>
    public delegate float? CharacterGroundQuery(float x, float y, float footZ);

    /// <summary>
    /// 캐릭터를 장애물(나무, 구조물의 높은 옆면) 밖으로 민다. 부딪혔으면 true 이고 (resolvedX, resolvedY) 가 밀려난 위치이다.
    /// - 부딪히지 않았으면 false 이고 위치는 입력 그대로이다
    /// </summary>
    /// <param name="x">캐릭터 월드 X</param>
    /// <param name="y">캐릭터 월드 Y</param>
    /// <param name="footZ">발 높이</param>
    /// <param name="height">캐릭터 키</param>
    /// <param name="radius">캐릭터 반지름</param>
    /// <param name="resolvedX">밀려난 뒤 X</param>
    /// <param name="resolvedY">밀려난 뒤 Y</param>
    public delegate bool CharacterObstacleResolver(float x, float y, float footZ, float height, float radius, out float resolvedX, out float resolvedY);

    /// <summary>
    /// # 캐릭터 시스템 (CharacterSystem)
    /// 캐릭터들의 충돌을 한꺼번에 처리하고, 가까운 캐릭터만 캡슐로 영역에 올린다
    ///
    /// ## 갱신 순서 (`Update`)
    /// 1. 등급 판정: 영역 중심에서 수평 거리로 가까움/멂을 정한다 (들어올 때와 나갈 때 거리가 다르다)
    /// 2. 가까움: 원하는 속도로 이동 -> 바닥 높이 -> 장애물 밀기
    /// 3. 가까움끼리 서로 밀기 -> 장애물 밀기 -> 바닥 높이 (`PUSH_ITERATIONS` 번)
    /// 4. 멂: `FarInterval` 이 찰 때마다 모인 시간만큼 이동하고 바닥 높이만 맞춘다
    /// 5. 실제 속도 정하기 (이동량 / 시간)
    /// 6. 캡슐 동기화: 가까워진 캐릭터는 올리고, 멀어진 캐릭터는 내리고, 나머지는 위치를 갱신한다
    ///
    /// ## 속성 한눈에 보기
    /// | 이름 | 설명 |
    /// |---|---|
    /// | `NearEnterDistance` | 이 거리 안으로 들어오면 가까움. 기본 85 m |
    /// | `NearExitDistance` | 이 거리 밖으로 나가면 멂. 기본 95 m |
    /// | `FarInterval` | 멂 등급의 갱신 간격. 기본 0.2 초 |
    ///
    /// ---
    /// > 바닥 높이와 장애물(나무, 구조물)은 델리게이트로 받는다. `Physics` 는 `Terrain` 을 모른다
    /// > 캐릭터의 위치 원본은 `CharacterMotion.FootWorld` 이다
    /// ! `PhysicsEngine.BeginFrame` 을 먼저 부른 뒤 `Update` 를 불러야 한다 (영역 중심이 정해진 뒤에 등급을 판정한다)
    /// ! `NearExitDistance` 는 영역 그리드 반폭에서 캡슐 반지름을 뺀 값보다 작아야 한다
    /// ! 멂 등급은 장애물과 서로 밀기를 처리하지 않는다. 멂에서 가까움으로 들어올 때 겹쳐 있을 수 있으니 들어온 프레임에 밀어낸다
    /// TODO: 가까운 캐릭터가 수백 명이 되면 서로 밀기를 셀 격자로 바꾼다 (지금은 전수 검사)
    /// </summary>
    public class CharacterSystem
    {
        const int PUSH_ITERATIONS = 2;              // 서로 밀기를 되풀이하는 횟수
        const float MIN_DISTANCE = 1.0e-4f;         // 이보다 가까우면 방향을 정할 수 없다고 본다 (m)
        const float MIN_DURATION = 1.0e-5f;         // 이보다 짧은 프레임은 건너뛴다 (초)
        const int INITIAL_CAPACITY = 128;           // 목록 처음 크기

        readonly PhysicsActiveArea _area;                                                 // 물리 활성 영역
        readonly CharacterGroundQuery _groundQuery;                                       // 디딜 바닥의 높이 (없으면 null)
        readonly CharacterObstacleResolver _obstacleResolver;                             // 장애물 밀기 (null 이면 장애물 없음)
        readonly List<CharacterMotion> _motions = new List<CharacterMotion>(INITIAL_CAPACITY);   // 전체 캐릭터
        readonly List<CharacterMotion> _near = new List<CharacterMotion>(INITIAL_CAPACITY);      // 이번 갱신의 가까운 캐릭터 (재사용)

        /// <summary>등록된 캐릭터 수</summary>
        public int Count => _motions.Count;

        /// <summary>이 거리(m) 안으로 들어오면 가까움 등급이 된다. 영역 중심에서 수평 거리. 기본 85.</summary>
        public float NearEnterDistance { get; set; } = 85.0f;

        /// <summary>이 거리(m) 밖으로 나가면 멂 등급이 된다. `NearEnterDistance` 보다 커야 한다. 기본 95.</summary>
        public float NearExitDistance { get; set; } = 95.0f;

        /// <summary>멂 등급을 갱신하는 간격 (초). 기본 0.2.</summary>
        public float FarInterval { get; set; } = 0.2f;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="area">물리 활성 영역</param>
        /// <param name="groundQuery">디딜 바닥의 높이. 없으면 null 을 돌려준다</param>
        /// <param name="obstacleResolver">장애물 밀기. 장애물이 없으면 null</param>
        public CharacterSystem(PhysicsActiveArea area,
            CharacterGroundQuery groundQuery,
            CharacterObstacleResolver obstacleResolver)
        {
            if (area == null) throw new ArgumentNullException(nameof(area));
            if (groundQuery == null) throw new ArgumentNullException(nameof(groundQuery));

            _area = area;
            _groundQuery = groundQuery;
            _obstacleResolver = obstacleResolver;
        }

        /// <summary>
        /// 캐릭터를 등록한다.
        /// </summary>
        /// <returns>이미 등록되어 있으면 false</returns>
        public bool Add(CharacterMotion motion)
        {
            if (motion == null) throw new ArgumentNullException(nameof(motion));
            if (_motions.Contains(motion)) return false;

            motion.Tier = CharacterTier.Far;
            motion.FarTime = 0.0f;
            motion.BodyAttached = false;
            _motions.Add(motion);
            return true;
        }

        /// <summary>
        /// 캐릭터를 뺀다. 캡슐이 올라가 있으면 영역에서도 뺀다.
        /// </summary>
        /// <returns>등록되어 있지 않았으면 false</returns>
        public bool Remove(CharacterMotion motion)
        {
            if (motion == null || !_motions.Remove(motion)) return false;

            DetachBody(motion);
            motion.Tier = CharacterTier.Far;
            return true;
        }

        /// <summary>
        /// 캐릭터를 모두 뺀다. 올라가 있던 캡슐은 영역에서도 뺀다.
        /// </summary>
        public void Clear()
        {
            for (int i = 0; i < _motions.Count; i++)
            {
                DetachBody(_motions[i]);
                _motions[i].Tier = CharacterTier.Far;
            }
            _motions.Clear();
        }

        /// <summary>
        /// 캐릭터 하나를 읽는다.
        /// </summary>
        /// <param name="index">0 이상 `Count` 미만</param>
        public CharacterMotion GetAt(int index)
        {
            return _motions[index];
        }

        /// <summary>
        /// 프레임 한 번의 캐릭터 충돌을 처리한다.
        /// </summary>
        /// <param name="duration">이번 프레임의 시간 (초)</param>
        public void Update(float duration)
        {
            if (duration < MIN_DURATION) return;

            Vertex3f origin = _area.WorldOrigin;

            // 1. 등급 판정과 이번 갱신의 시작 위치 기억
            _near.Clear();
            for (int i = 0; i < _motions.Count; i++)
            {
                CharacterMotion m = _motions[i];
                m.PrevFoot = m.FootWorld;
                UpdateTier(m, origin);
                if (m.Tier == CharacterTier.Near) _near.Add(m);
            }

            // 2. 가까움: 이동, 지형, 나무
            for (int i = 0; i < _near.Count; i++)
            {
                CharacterMotion m = _near[i];
                Vertex3f foot = m.FootWorld;
                m.SetFoot(new Vertex3f(foot.x + m.DesiredVelocity.x * duration, foot.y + m.DesiredVelocity.y * duration, foot.z));
                ResolveGround(m);
            }

            // 3. 가까움끼리 서로 밀기 (밀린 뒤 나무에 박히지 않게 다시 나무와 지형을 처리한다)
            for (int iter = 0; iter < PUSH_ITERATIONS; iter++)
            {
                if (!PushPairs()) break;

                for (int i = 0; i < _near.Count; i++) ResolveGround(_near[i]);
            }

            // 4. 멂: 시간을 모았다가 한꺼번에 이동한다
            for (int i = 0; i < _motions.Count; i++)
            {
                CharacterMotion m = _motions[i];
                if (m.Tier == CharacterTier.Far) MoveFar(m, duration);
            }

            // 5. 실제 속도 (가까움은 매 프레임, 멂은 이번에 움직였을 때만 MoveFar 가 정했다)
            for (int i = 0; i < _near.Count; i++)
            {
                CharacterMotion m = _near[i];
                m.Velocity = (m.FootWorld - m.PrevFoot) * (1.0f / duration);
            }

            // 6. 캡슐 동기화
            for (int i = 0; i < _motions.Count; i++) SyncBody(_motions[i], duration);
        }

        // 거리로 등급을 정한다. 들어올 때와 나갈 때 거리를 달리해서 경계에서 왔다 갔다 하지 않게 한다.
        private void UpdateTier(CharacterMotion m, Vertex3f origin)
        {
            float dx = m.FootWorld.x - origin.x;
            float dy = m.FootWorld.y - origin.y;
            float distanceSquared = dx * dx + dy * dy;

            if (m.Tier == CharacterTier.Far)
            {
                if (distanceSquared <= NearEnterDistance * NearEnterDistance)
                {
                    m.Tier = CharacterTier.Near;
                    m.FarTime = 0.0f;
                }
            }
            else if (distanceSquared > NearExitDistance * NearExitDistance)
            {
                m.Tier = CharacterTier.Far;
                m.FarTime = 0.0f;
            }
        }

        // 멂 등급: 모인 시간이 FarInterval 이 되면 그만큼 이동하고 지형 높이만 맞춘다.
        private void MoveFar(CharacterMotion m, float duration)
        {
            m.FarTime += duration;
            if (m.FarTime < FarInterval) return;

            float step = m.FarTime;
            m.FarTime = 0.0f;

            Vertex3f before = m.FootWorld;
            m.SetFoot(new Vertex3f(before.x + m.DesiredVelocity.x * step, before.y + m.DesiredVelocity.y * step, before.z));
            SnapHeight(m);

            m.Velocity = (m.FootWorld - before) * (1.0f / step);
        }

        // 바닥 높이를 맞추고, 장애물에 박혔으면 밀어낸 뒤 다시 높이를 맞춘다.
        private void ResolveGround(CharacterMotion m)
        {
            SnapHeight(m);

            if (_obstacleResolver == null) return;

            Vertex3f foot = m.FootWorld;
            float resolvedX, resolvedY;
            if (_obstacleResolver(foot.x, foot.y, foot.z, m.Height, m.Radius, out resolvedX, out resolvedY))
            {
                m.SetFoot(new Vertex3f(resolvedX, resolvedY, foot.z));
                SnapHeight(m);
            }
        }

        // 바닥 높이가 있으면 발 높이를 거기에 맞춘다. 없으면(타일이 아직 없다) 그대로 둔다.
        private void SnapHeight(CharacterMotion m)
        {
            Vertex3f foot = m.FootWorld;
            float? height = _groundQuery(foot.x, foot.y, foot.z);
            if (height.HasValue) m.SetFoot(new Vertex3f(foot.x, foot.y, height.Value));
        }

        // 가까운 캐릭터끼리 수평으로 겹친 만큼 떼어 놓는다. 하나라도 움직였으면 true.
        private bool PushPairs()
        {
            bool moved = false;

            for (int i = 0; i < _near.Count; i++)
            {
                CharacterMotion a = _near[i];

                for (int j = i + 1; j < _near.Count; j++)
                {
                    CharacterMotion b = _near[j];
                    if (!a.IsPushable && !b.IsPushable) continue;

                    Vertex3f fa = a.FootWorld;
                    Vertex3f fb = b.FootWorld;

                    // 높이 구간이 겹치지 않으면 지나간다 (한쪽이 다른 쪽 위나 아래에 있다)
                    if (fa.z >= fb.z + b.Height || fb.z >= fa.z + a.Height) continue;

                    float dx = fb.x - fa.x;
                    float dy = fb.y - fa.y;
                    float reach = a.Radius + b.Radius;
                    float distanceSquared = dx * dx + dy * dy;
                    if (distanceSquared >= reach * reach) continue;

                    float distance = (float)Math.Sqrt(distanceSquared);
                    float nx, ny;
                    if (distance < MIN_DISTANCE)
                    {
                        nx = 1.0f;      // 거의 같은 자리이면 한쪽 방향으로 가른다
                        ny = 0.0f;
                    }
                    else
                    {
                        nx = dx / distance;
                        ny = dy / distance;
                    }

                    float overlap = reach - distance;
                    float shareA = !a.IsPushable ? 0.0f : (!b.IsPushable ? 1.0f : 0.5f);
                    float shareB = 1.0f - shareA;

                    if (shareA > 0.0f) a.SetFoot(new Vertex3f(fa.x - nx * overlap * shareA, fa.y - ny * overlap * shareA, fa.z));
                    if (shareB > 0.0f) b.SetFoot(new Vertex3f(fb.x + nx * overlap * shareB, fb.y + ny * overlap * shareB, fb.z));
                    moved = true;
                }
            }

            return moved;
        }

        // 등급에 맞게 캡슐을 올리거나 내리고 위치를 갱신한다.
        private void SyncBody(CharacterMotion m, float duration)
        {
            if (m.Tier == CharacterTier.Far)
            {
                DetachBody(m);
                m.TeleportPending = false;
                return;
            }

            if (!m.BodyAttached || m.TeleportPending)
            {
                m.Body.Teleport(_area, m.FootWorld);   // 올릴 때와 순간이동은 속도 0 으로 놓는다
                m.BodyAttached = true;
                m.TeleportPending = false;
                return;
            }

            // 엔진이 가득 차 등록이 거절됐으면 Place 가 다시 등록을 시도한다.
            m.Body.Place(_area, m.FootWorld, duration);
        }

        // 캡슐이 올라가 있으면 영역에서 뺀다.
        private void DetachBody(CharacterMotion m)
        {
            if (!m.BodyAttached) return;

            m.Body.Release(_area);
            m.BodyAttached = false;
        }
    }
}