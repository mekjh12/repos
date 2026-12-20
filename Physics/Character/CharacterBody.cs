using OpenGL;
using ZetaExt;

namespace Physics.Characters
{
    /// <summary>
    /// # 캐릭터 몸체 (CharacterBody)
    /// 캐릭터를 물리 세계에 올리는 키네마틱 캡슐. 게임이 정한 발 위치를 따라가고, 다른 강체를 밀어낸다
    ///
    /// ## 동작
    /// 1. 게임(폼)이 매 프레임 캐릭터의 월드 발 위치를 정한다 (`Place`)
    /// 2. 캡슐 중심 = 발 + 위쪽으로 `Height / 2`, 자세는 항상 똑바로 선 상태
    /// 3. 이동량 / 시간으로 속도를 정해 둔다 -> 해소기가 이 속도로 상대를 밀어낸다
    /// 4. 월드 좌표에서 속도를 구하므로 `Recenter` 가 일어나도 속도가 튀지 않는다
    ///
    /// ## 속성 한눈에 보기
    /// | 이름 | 설명 |
    /// |---|---|
    /// | `Body` | 엔진에 등록할 키네마틱 캡슐 강체 |
    /// | `Radius` / `Height` | 캡슐 반지름 / 전체 높이 |
    /// | `MaxSpeed` | 속도 상한 (순간이동으로 상대가 튕겨 나가지 않게 한다) |
    /// | `Visible` | 디버그 그리기에 캡슐을 그릴지. 기본 false (충돌은 그대로 처리된다) |
    ///
    /// ---
    /// ! 엔진이 가득 차면 수명이 유한한 동적 강체부터 밀어내므로 키네마틱인 이 몸체는 밀려나지 않는다 (`Place` 가 등록 여부는 계속 확인한다)
    /// ! 위치를 크게 옮길 때(순간이동, 최초 배치)는 `Teleport` 를 쓴다. 속도가 0 이 된다
    /// > 캐릭터와 지형·나무의 충돌은 폼이 따로 처리한다 (이 몸체는 지형 콜라이더와 충돌하지 않는다)
    /// </summary>
    public class CharacterBody
    {
        const float MIN_STEP = 1.0e-4f;          // 이보다 짧은 시간 간격이면 속도를 갱신하지 않는다 (초)

        readonly RigidCapsule _body;             // 키네마틱 캡슐
        Vertex3f _lastFoot;                      // 지난번 발 위치 (월드)
        bool _hasLast;                           // 지난번 위치가 있는가

        /// <summary>엔진에 등록할 키네마틱 캡슐 강체</summary>
        public RigidCapsule Body => _body;

        /// <summary>캡슐 반지름</summary>
        public float Radius => _body.Radius;

        /// <summary>캡슐 전체 높이</summary>
        public float Height => _body.Height;

        /// <summary>속도 상한 (m/s). 이보다 빨리 움직여도 상대에게 주는 속도는 이 값으로 자른다.</summary>
        public float MaxSpeed { get; set; } = 12.0f;

        /// <summary>디버그 그리기에 캡슐을 그릴지 여부. 기본 false (그리지 않아도 충돌은 그대로 처리된다)</summary>
        public bool Visible
        {
            get => _body.Visible;
            set => _body.Visible = value;
        }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="radius">캡슐 반지름</param>
        /// <param name="height">캡슐 전체 높이 (반구 포함)</param>
        public CharacterBody(float radius, float height)
        {
            _body = new RigidCapsule(new MatterTree(), radius, height);
            _body.BodyType = BodyType.Kinematic;
            _body.Life = float.MaxValue;
            _body.Color = new Vertex3f(0.3f, 1.0f, 0.4f);
            _body.Visible = false;
        }

        /// <summary>
        /// 발 위치를 정하고 속도를 갱신한다. 엔진에서 밀려났으면 다시 등록한다.
        /// </summary>
        /// <param name="physicsActiveArea">물리 활성 영역</param>
        /// <param name="footWorld">발 위치 (월드 좌표)</param>
        /// <param name="duration">지난 시간 (초)</param>
        public void Place(PhysicsActiveArea physicsActiveArea, Vertex3f footWorld, float duration)
        {
            Vertex3f velocity = Vertex3f.Zero;
            if (_hasLast && duration > MIN_STEP)
            {
                velocity = (footWorld - _lastFoot) * (1.0f / duration);

                float speed = velocity.Magnitude();
                if (speed > MaxSpeed) velocity = velocity * (MaxSpeed / speed);
            }

            Apply(physicsActiveArea, footWorld, velocity);
        }

        /// <summary>
        /// 속도 없이 발 위치를 정한다. (최초 배치, 순간이동)
        /// </summary>
        /// <param name="physicsActiveArea">물리 활성 영역</param>
        /// <param name="footWorld">발 위치 (월드 좌표)</param>
        public void Teleport(PhysicsActiveArea physicsActiveArea, Vertex3f footWorld)
        {
            Apply(physicsActiveArea, footWorld, Vertex3f.Zero);
        }

        /// <summary>
        /// 지난번 위치 기억을 지운다. (엔진을 비우거나 오래 껐다 켜서 다시 올릴 때 속도가 튀지 않도록)
        /// </summary>
        public void Reset()
        {
            _hasLast = false;
        }

        /// <summary>
        /// 몸체를 엔진에서 빼고 지난번 위치 기억을 지운다. 영역에서 멀어진 캐릭터에 쓴다.
        /// - 등록되어 있지 않으면 기억만 지운다
        /// </summary>
        /// <param name="physicsActiveArea">물리 활성 영역</param>
        public void Release(PhysicsActiveArea physicsActiveArea)
        {
            if (_body.IsRegistered) physicsActiveArea.RemoveRigidBody(_body);
            _hasLast = false;
        }

        /// <summary>
        /// 위치와 속도를 몸체에 적용한다.
        /// </summary>
        private void Apply(PhysicsActiveArea physicsActiveArea, Vertex3f footWorld, Vertex3f velocity)
        {
            _lastFoot = footWorld;
            _hasLast = true;

            Vertex3f center = physicsActiveArea.ToLocal(footWorld + new Vertex3f(0.0f, 0.0f, _body.Height * 0.5f));
            _body.Position = center;
            _body.Velocity = velocity;

            bool wasRegistered = _body.IsRegistered;
            if (!wasRegistered) physicsActiveArea.AddRigidBody(_body);   // 등록하면서 파생 데이터도 계산한다
            else _body.RefreshDerivedData();                  // 이미 등록되어 있으면 위치만 바뀌었으니 AABB 와 자세를 다시 계산한다
        }
    }
}