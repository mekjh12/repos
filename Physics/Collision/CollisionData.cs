using System.Collections.Generic;

namespace Physics.Collision
{
    /// <summary>
    /// 한 스텝의 접촉 데이터 집합.<br/>
    /// 접촉 객체는 생성 때 최대 개수만큼 미리 만들어 두고 Acquire로 빌려 쓴다.
    /// Clear는 사용 개수만 되돌리므로 매 스텝 힙 할당이 없다.
    /// </summary>
    public class CollisionData
    {
        readonly Contact[] _pool;         // 미리 만들어 둔 접촉 객체
        readonly List<Contact> _contacts; // 이번 스텝에 사용 중인 접촉 (풀의 앞부분과 같은 객체)
        uint _contactLeft;                // 더 빌려줄 수 있는 접촉의 수
        uint _contactMaxCount = 0;        // 한 스텝에 담을 수 있는 최대 접촉 수

        /// <summary>
        /// 이번 스텝에 사용 중인 접촉 목록. 다음 Clear 이후에는 같은 객체가 다른 접촉으로 재사용된다.
        /// </summary>
        public List<Contact> Contacts
        {
            get => _contacts;
        }

        /// <summary>
        /// 충돌데이터의 저장할 수 있는 데이터의 수
        /// </summary>
        public uint ContactLeft
        {
            get => _contactLeft;
        }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="contactMaxCount"></param>
        public CollisionData(uint contactMaxCount)
        {
            _contactMaxCount = contactMaxCount;
            _contactLeft = contactMaxCount;

            _pool = new Contact[contactMaxCount];
            for (int i = 0; i < _pool.Length; i++)
            {
                _pool[i] = new Contact();
            }

            _contacts = new List<Contact>((int)contactMaxCount);
        }

        /// <summary>
        /// 풀에서 비어 있는 접촉을 하나 빌려 목록에 올린다. 내용은 초기화되어 있다.<br/>
        /// 더 이상 담을 수 없으면 null을 반환한다.
        /// 값을 모두 확정한 뒤에 호출해야 한다. (빌린 접촉은 곧바로 해소 대상이 된다.)
        /// </summary>
        /// <returns>접촉 또는 null</returns>
        public Contact Acquire()
        {
            if (_contactLeft == 0) return null;

            Contact contact = _pool[_contacts.Count];
            contact.Reset();
            _contacts.Add(contact);
            _contactLeft--;
            return contact;
        }

        /// <summary>
        /// 사용 중인 접촉을 모두 반납한다. 객체는 풀에 그대로 남는다.
        /// </summary>
        public void Clear()
        {
            _contacts.Clear();
            _contactLeft = _contactMaxCount;
        }
    }
}