using System.Collections.Generic;

namespace Physics
{
    /// <summary>
    /// # 접촉 버퍼 (ContactPoolBuffer)
    /// 물리 갱신 한 번(`PhysicsActiveArea.Update` 호출 한 번)의 접촉을 담는다
    ///
    /// ## 동작
    /// 1. 접촉 객체는 생성 때 최대 개수만큼 미리 만들어 둔다
    /// 2. `Acquire` 로 빌려 쓴다
    /// 3. `Clear` 는 사용 개수만 되돌린다 -> 매 갱신 힙 할당이 없다
    ///
    /// ## 속성 한눈에 보기
    /// | 이름 | 설명 |
    /// |---|---|
    /// | `Contacts` | 이번 갱신에 사용 중인 접촉 목록 |
    /// | `Remaining` | 더 빌려줄 수 있는 접촉의 수 (읽기 전용) |
    ///
    /// ---
    /// ! `Contacts` 의 객체는 다음 `Clear` 뒤에 다른 접촉으로 재사용된다
    /// ! `Update` 를 건너뛰면 `Clear` 도 불리지 않아 직전 갱신의 접촉이 그대로 남는다
    /// ! 한 프레임에 `Update` 를 여러 번 부르면 프레임 끝에는 마지막 갱신의 접촉만 남는다
    /// </summary>
    public class ContactPoolBuffer
    {
        readonly Contact[] _pool;   // 미리 만들어 둔 접촉 객체 (길이 = 한 번의 갱신에 담을 수 있는 최대 접촉 수)

        /// <summary>이번 갱신에 사용 중인 접촉 목록 (풀의 앞부분과 같은 객체)</summary>
        public List<Contact> Contacts { get; }

        /// <summary>더 빌려줄 수 있는 접촉의 수</summary>
        public uint Remaining => (uint)(_pool.Length - Contacts.Count);

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="maxCount">한 번의 갱신에 담을 수 있는 최대 접촉 수</param>
        public ContactPoolBuffer(uint maxCount)
        {
            _pool = new Contact[maxCount];
            for (int i = 0; i < _pool.Length; i++)
            {
                _pool[i] = new Contact();
            }

            Contacts = new List<Contact>((int)maxCount);
        }

        /// <summary>
        /// 풀에서 비어 있는 접촉을 하나 빌려 목록에 올린다. 내용은 초기화되어 있다.
        /// - 더 이상 담을 수 없으면 null 을 반환한다
        /// ! 값을 모두 확정한 뒤에 호출해야 한다 (빌린 접촉은 곧바로 해소 대상이 된다)
        /// </summary>
        /// <returns>접촉 또는 null</returns>
        public Contact Acquire()
        {
            if (Contacts.Count >= _pool.Length) return null;

            Contact contact = _pool[Contacts.Count];
            contact.Reset();
            Contacts.Add(contact);
            return contact;
        }

        /// <summary>
        /// 사용 중인 접촉을 모두 반납한다. 객체는 풀에 그대로 남는다.
        /// </summary>
        public void Clear()
        {
            Contacts.Clear();
        }
    }
}