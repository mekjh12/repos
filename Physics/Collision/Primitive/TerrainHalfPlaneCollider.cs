using OpenGL;
using Physics.Collision;
using Physics.Mathematics;
using System;

namespace Physics
{
    /// <summary>
    /// # 지형 반평면 콜라이더 (TerrainHalfPlaneCollider)
    /// 높이를 돌려주는 함수만 있으면 되는 지형 콜라이더. 강체 아래의 땅을 평면 한 장으로 근사해 기존 평면 충돌 함수에 맡긴다
    ///
    /// ## 동작 (`Collide`)
    /// 1. 강체 중심의 월드 (x, y) 에서 높이를 구한다. 없으면 접촉 없음
    /// 2. 강체가 땅에서 충분히 높이 떠 있으면 건너뛴다 (몸체 크기의 2배보다 높을 때)
    /// 3. 중심 둘레 ±0.5 m 네 점의 높이로 법선을 구한다 (없는 점은 중심 높이로 대신한다)
    /// 4. 중심 아래의 땅을 지나는 반평면 한 장을 만든다 (법선, 거리)
    /// 5. 그 평면과 강체 원형의 충돌 함수(구, 상자, 원기둥, 원뿔)를 불러 접촉을 만든다
    /// 6. 만든 접촉의 마찰·반발계수를 이 콜라이더의 값으로 덮어쓴다
    ///
    /// ## 속성 한눈에 보기
    /// | 이름 | 설명 |
    /// |---|---|
    /// | `Friction` | 땅의 마찰계수. 기본 0.6 |
    /// | `Restitution` | 땅의 반발계수. 기본 0.35 |
    ///
    /// ---
    /// > 높이 함수는 월드 좌표 (x, y) 를 받아 높이를 돌려주고, 데이터가 없으면 null 을 돌려준다
    /// > 마찰·반발은 강체의 물질과 섞지 않고 이 콜라이더의 값을 그대로 쓴다
    /// ! 땅을 평면 한 장으로 보므로 몸체가 땅의 기복보다 크면 부정확하다 (지금 물체는 0.3 m 수준)
    /// ! 접촉점은 평면 기준이라 몸체 모서리마다 땅 높이를 따로 읽지는 않는다
    /// TODO: 큰 몸체는 접촉 후보점마다 높이를 읽는 방식으로 바꾼다
    /// </summary>
    public class TerrainHalfPlaneCollider : IWorldStaticCollider
    {
        const float NORMAL_STEP = 0.5f;     // 법선을 구하는 차분 간격 (m)
        const float SKIP_FACTOR = 2.0f;     // 몸체 가장 긴 변의 몇 배보다 높이 떠 있으면 검사를 건너뛸지

        readonly Func<float, float, float?> _sampler;               // 월드 (x, y) -> 높이. 데이터가 없으면 null
        readonly CollisionPlane _scratch = new CollisionPlane(null); // 땅 평면 (재사용. 강체가 없으므로 접촉의 두 번째 강체가 null 이 된다)

        /// <summary>땅의 마찰계수 (강체의 물질과 섞지 않고 이 값을 쓴다)</summary>
        public float Friction { get; set; } = 0.6f;

        /// <summary>땅의 반발계수 (강체의 물질과 섞지 않고 이 값을 쓴다)</summary>
        public float Restitution { get; set; } = 0.35f;

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="sampler">월드 (x, y) 를 받아 높이를 돌려주는 함수. 데이터가 없으면 null 을 돌려준다</param>
        public TerrainHalfPlaneCollider(Func<float, float, float?> sampler)
        {
            if (sampler == null) throw new ArgumentNullException(nameof(sampler));

            _sampler = sampler;
            _scratch.IsHalfPlane = true;
        }

        /// <summary>
        /// 강체 중심 아래의 높이가 로드되어 있는지
        /// </summary>
        public bool HasHeightData(Vertex3f position, Vertex3f origin)
        {
            return _sampler(position.x + origin.x, position.y + origin.y).HasValue;
        }

        /// <summary>
        /// 강체가 땅과 닿는 접촉을 버퍼에 추가한다. 접촉의 두 번째 강체는 null 이다.
        /// </summary>
        public uint Collide(RigidBody body, Vertex3f origin, ContactPoolBuffer buffer)
        {
            if (body == null || body.Primitive == null) return 0;
            if (buffer.Remaining == 0) return 0;

            Vertex3f p = body.Position;
            float x = p.x + origin.x;
            float y = p.y + origin.y;

            float? h = _sampler(x, y);
            if (!h.HasValue) return 0;

            // 땅에서 충분히 높이 떠 있으면 평면 검사를 건너뛴다. (법선을 구하려는 높이 읽기 네 번도 아낀다.)
            float groundLocal = h.Value - origin.z;
            Aabb box = body.AABB;
            Vertex3f extent = box.Max - box.Min;
            float size = Math.Max(extent.x, Math.Max(extent.y, extent.z));
            if (box.Min.z - groundLocal > SKIP_FACTOR * size) return 0;

            // 중심 둘레의 높이 차이로 법선을 구한다. (데이터가 없는 점은 중심 높이로 대신한다.)
            float hx0 = _sampler(x - NORMAL_STEP, y) ?? h.Value;
            float hx1 = _sampler(x + NORMAL_STEP, y) ?? h.Value;
            float hy0 = _sampler(x, y - NORMAL_STEP) ?? h.Value;
            float hy1 = _sampler(x, y + NORMAL_STEP) ?? h.Value;

            Vertex3f normal = new Vertex3f((hx0 - hx1) / (2.0f * NORMAL_STEP), (hy0 - hy1) / (2.0f * NORMAL_STEP), 1.0f);
            _scratch.Normal = normal;   // 설정할 때 정규화된다
            _scratch.Distance = _scratch.Normal * new Vertex3f(p.x, p.y, groundLocal);

            // 기존 평면 충돌 함수로 접촉을 만들고, 땅의 마찰·반발로 덮어쓴다.
            int first = buffer.Contacts.Count;
            uint added = CollisionDetector.CollideWithPlane(body.Primitive, _scratch, buffer);

            for (int i = first; i < buffer.Contacts.Count; i++)
            {
                buffer.Contacts[i].Friction = Friction;
                buffer.Contacts[i].Restitution = Restitution;
            }

            return added;
        }
    }
}