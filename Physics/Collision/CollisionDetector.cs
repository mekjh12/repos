using FastMath;
using OpenGL;
using Physics.Collision;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using ZetaExt;

namespace Physics
{
    /// <summary>
    /// # 충돌 검출기 (CollisionDetector)
    /// 넓은 단계를 통과한 강체쌍을 미세 검사하고 접촉을 해소한다
    ///
    /// ## 흐름
    /// 엔진은 세 단계를 차례로 부른다. (월드 콜라이더가 없으면 `Update` 한 번으로 같다)
    /// 1. `FineTest` : 접촉 버퍼를 비우고, 쌍마다 원형 종류로 디스패치 테이블의 충돌 함수를 불러 접촉을 만든다
    ///   - 두 원형은 종류 값이 작은 쪽이 먼저 오도록 정렬한다
    ///   - `WriteDebugLog` 가 켜져 있으면 접촉 수를 로그로 남긴다
    /// 2. `CollideWorld` : 깨어 있는 동적 강체마다 월드 콜라이더(지형 등)에 질의해 접촉을 더한다 (두 번째 강체는 null)
    /// 3. `Resolve` : `ContactResolver.ResolveContacts` 로 만든 접촉을 모두 한꺼번에 해소한다
    ///
    /// ## 구성 한눈에 보기
    /// | 이름 | 설명 |
    /// |---|---|
    /// | `MAX_CONTACT_COUNT` | (상수) 한 번의 갱신에 담을 수 있는 최대 접촉 수. 1000 |
    /// | `Contacts` | 마지막 갱신의 접촉 목록 (다음 갱신에서 같은 객체가 재사용된다) |
    /// | `Resolver` | 접촉 해소기. 훑기 횟수 같은 진단 속성을 읽는 데 쓴다 |
    /// | `FineTestMilliseconds` | 마지막 갱신에서 강체쌍 미세 검사에 걸린 시간 (ms) |
    /// | `WorldMilliseconds` | 마지막 갱신에서 월드 콜라이더 질의에 걸린 시간 (ms) |
    /// | `ResolveMilliseconds` | 마지막 갱신에서 접촉 해소에 걸린 시간 (ms) |
    /// | `VisibleContactPoint` | (정적) 접촉점과 법선을 디버그로 그릴지. 기본 꺼짐 |
    /// | `WriteDebugLog` | (정적) 갱신마다 접촉 수를 로그로 남길지. 기본 꺼짐 |
    /// | `Update` | `FineTest` 와 `Resolve` 를 차례로 부른다 (월드 질의 없음) |
    /// | `FineTest` | 강체쌍을 순회하며 접촉 생성 |
    /// | `CollideWorld` | 동적 강체와 월드 콜라이더의 접촉 생성 |
    /// | `Resolve` | 접촉 해소 |
    /// | `CollideWithPlane` | (정적, `Dispatch` 파일) 원형과 평면의 충돌 함수를 바깥에서 부르는 통로 |
    ///
    /// ---
    /// > 원형 쌍별 충돌 함수는 `CollisionDetector.Dispatch.cs` (테이블)와 `CollisionDetector.Static.cs` (함수)에 있다
    /// ! `FineTest` 를 건너뛰면 `Clear` 가 불리지 않아 `Contacts` 에 직전 접촉이 남는다
    /// ! `CollideWorld` 는 `FineTest` 다음, `Resolve` 앞에 불러야 한다 (버퍼를 비우지 않고 이어 붙인다)
    /// ! `VisibleContactPoint` 를 켜면 접촉마다 디버그 객체가 만들어져 힙 할당이 생긴다
    /// ! `WriteDebugLog` 를 켜면 문자열 할당이 생긴다
    /// </summary>
    public partial class CollisionDetector
    {
        const uint MAX_CONTACT_COUNT = 1000;    // 한 번의 갱신에 담을 수 있는 최대 접촉 수

        /// <summary>접촉점과 법선을 디버그로 그릴지 여부 (기본 꺼짐. 켜면 접촉마다 디버그 객체가 만들어져 힙 할당이 생긴다)</summary>
        public static bool VisibleContactPoint = false;

        /// <summary>갱신마다 접촉 수를 디버그 로그로 남길지 여부 (기본 꺼짐. 켜면 문자열 할당이 생긴다)</summary>
        public static bool WriteDebugLog = false;

        static readonly double TICK_TO_MS = 1000.0 / Stopwatch.Frequency;   // 시계 눈금 -> 밀리초

        ContactPoolBuffer _buffer;             // 이번 갱신의 접촉을 담는 버퍼 (접촉 객체 풀 포함)
        ContactResolver _contactResolver;  // 충돌 처리

        /// <summary>마지막 갱신의 접촉 목록. 다음 갱신에서 같은 객체가 재사용된다.</summary>
        public IReadOnlyList<Contact> Contacts => _buffer.Contacts;

        /// <summary>접촉 해소기. 훑기 횟수 같은 진단 속성을 읽는 데 쓴다.</summary>
        public ContactResolver Resolver => _contactResolver;

        /// <summary>마지막 갱신에서 강체쌍 미세 검사(접촉 만들기)에 걸린 시간 (ms)</summary>
        public double FineTestMilliseconds { get; private set; }

        /// <summary>마지막 갱신에서 월드 콜라이더 질의에 걸린 시간 (ms)</summary>
        public double WorldMilliseconds { get; private set; }

        /// <summary>마지막 갱신에서 접촉 해소에 걸린 시간 (ms)</summary>
        public double ResolveMilliseconds { get; private set; }

        /// <summary>
        /// 생성자
        /// </summary>
        public CollisionDetector()
        {
            _buffer = new ContactPoolBuffer(MAX_CONTACT_COUNT);
            _contactResolver = new ContactResolver();
        }

        /// <summary>
        /// 미세 충돌 검사를 하고 접촉을 해소한다. (월드 콜라이더 질의는 하지 않는다.)
        /// </summary>
        /// <param name="paired">넓은 단계를 통과한 강체쌍 목록</param>
        /// <param name="duration">시간 간격(초)</param>
        public void Update(List<RigidBodyPair> paired, float duration)
        {
            FineTest(paired);
            WorldMilliseconds = 0.0;
            Resolve(duration);
        }

        /// <summary>
        /// 접촉 버퍼를 비우고, 광역 충돌검사를 통과한 강체쌍을 미세 충돌 검사한다.
        /// </summary>
        /// <param name="paired">넓은 단계를 통과한 강체쌍 목록</param>
        public void FineTest(List<RigidBodyPair> paired)
        {
            long start = Stopwatch.GetTimestamp();

            FineCollisionTest(paired);

            FineTestMilliseconds = (Stopwatch.GetTimestamp() - start) * TICK_TO_MS;
        }

        /// <summary>
        /// 깨어 있는 동적 강체마다 월드 콜라이더에 질의해 접촉을 버퍼에 더한다. (두 번째 강체는 null)
        /// - 정적·키네마틱, 잠든 강체, 경계가 없는 강체는 건너뛴다
        /// </summary>
        /// <param name="bodies">강체 슬롯 배열 (빈 슬롯은 null)</param>
        /// <param name="colliders">월드 콜라이더 목록</param>
        /// <param name="origin">엔진의 월드 원점</param>
        public void CollideWorld(RigidBody[] bodies, List<IWorldStaticCollider> colliders, Vertex3f origin)
        {
            WorldMilliseconds = 0.0;
            if (colliders == null || colliders.Count == 0) return;

            long start = Stopwatch.GetTimestamp();

            // 강체마다 순회하면서 깨어있고, 동적객체, 지형값가지면 
            for (int i = 0; i < bodies.Length; i++)
            {
                RigidBody body = bodies[i];
                if (body == null) continue;
                if (body.BodyType != BodyType.Dynamic || !body.IsAwake || !body.HasBounds) continue;

                // 해당되는 강체는 모든 월드콜리더와 충돌을 검사한다.
                for (int c = 0; c < colliders.Count; c++)
                {
                    colliders[c].Collide(body, origin, _buffer);
                }
            }

            WorldMilliseconds = (Stopwatch.GetTimestamp() - start) * TICK_TO_MS;
        }

        /// <summary>
        /// 만든 접촉을 모두 해소한다.
        /// </summary>
        /// <param name="duration">시간 간격(초)</param>
        public void Resolve(float duration)
        {
            long start = Stopwatch.GetTimestamp();

            _contactResolver.ResolveContacts(_buffer.Contacts, duration);

            ResolveMilliseconds = (Stopwatch.GetTimestamp() - start) * TICK_TO_MS;
        }

        /// <summary>
        /// 강체쌍을 모두 순회하면서 미세 충돌을 검사한다.
        /// - 두 원형을 종류 값이 작은 쪽이 먼저 오도록 정렬한 뒤, 디스패치 테이블의 함수를 호출한다
        /// </summary>
        /// <param name="paired">넓은 단계를 통과한 강체쌍 목록</param>
        protected void FineCollisionTest(List<RigidBodyPair> paired)
        {
            _buffer.Clear();

            for (int i = 0; i < paired.Count; i++)
            {
                RigidBodyPair pair = paired[i];
                CollisionPrimitive a = pair.RigidBodyA.Primitive;
                CollisionPrimitive b = pair.RigidBodyB.Primitive;
                if (a == null || b == null) continue;

                // 종류 값이 작은 쪽이 a가 되도록 한다. (테이블은 a <= b 인 칸만 채운다.)
                if (a.Type > b.Type)
                {
                    CollisionPrimitive temp = a;
                    a = b;
                    b = temp;
                }

                CollideFunc func = DISPATCH[(int)a.Type, (int)b.Type];
                if (func != null) func(a, b, _buffer);
            }

            // 문자열을 만들므로 켠 경우에만 남긴다.
            if (WriteDebugLog) ZetaExt.Debug.Write("충돌점=" + _buffer.Contacts.Count);
        }
    }
}