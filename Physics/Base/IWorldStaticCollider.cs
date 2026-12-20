using OpenGL;

namespace Physics
{
    /// <summary>
    /// # 월드 정적 콜라이더 (IWorldStaticCollider)
    /// 엔진이 등록하지 않는 큰 세계(지형, 나무 등)를 엔진이 질의할 수 있게 하는 연결 고리
    ///
    /// ## 왜 필요한가
    /// - 지형·나무는 수가 많고 스트리밍으로 들어오고 나간다 -> 강체로 등록하지 않고 스트리머의 색인을 그대로 읽는다
    /// - 엔진은 `Terrain` 을 참조하지 않는다 -> 구현은 두 쪽을 모두 아는 곳(앱, 또는 함수를 받는 일반 구현)에 둔다
    ///
    /// ## 정적 강체와 다른 점
    /// | | 정적 강체 (`BodyType.Static`) | 월드 정적 콜라이더 |
    /// |---|---|---|
    /// | 엔진에 등록 | 한다 (`AddRigidBody`) | 하지 않는다 (`AddWorldStaticCollider`) |
    /// | 그리드 | 정적층에 들어간다 | 들어가지 않는다 |
    /// | 접촉을 만드는 길 | 광역 쌍 검사 -> `FineTest` | `CollideWorld` 가 동적 강체마다 직접 묻는다 |
    ///
    /// ## 좌표
    /// - 엔진 안의 좌표는 모두 `PhysicsActiveArea.WorldOrigin` 을 기준으로 한 지역 좌표이다
    /// - `worldOrigin` 은 그 `WorldOrigin` 이다. 지역 좌표의 (0, 0, 0) 이 놓인 월드 좌표이다
    /// - 월드 좌표 = 지역 좌표 + `worldOrigin`
    /// - `Collide` 가 만드는 접촉점과 법선은 지역 좌표로 돌려준다
    ///
    /// ## 엔진이 부르는 때
    /// | 때 | 함수 | 하는 일 |
    /// |---|---|---|
    /// | 적분 전 | `HasHeightData` | false 이면 그 강체는 이번 갱신에 적분하지 않고 멈춘다 |
    /// | 광역 쌍 검사 뒤 | `Collide` | 깨어 있는 동적 강체마다 접촉을 만든다 (상대는 null) |
    ///
    /// ---
    /// > 접촉의 두 번째 강체는 null 이다. 해소기는 null 을 움직일 수 없는 상대로 다룬다
    /// > 접촉 법선은 월드(상대)에서 강체를 향한다
    /// ! `Collide` 는 매 갱신 강체마다 불리므로 할당하지 않는다
    /// ! `HasHeightData` 가 false 인 강체는 힘도 받지 않는다 (누적된 힘은 버려진다)
    /// </summary>
    public interface IWorldStaticCollider
    {
        /// <summary>
        /// 이 위치 둘레에 충돌할 데이터가 있는지 (예: 지형 높이가 로드되어 있는지)
        /// - false 이면 엔진은 그 강체를 적분하지 않고 제자리에 둔다
        /// </summary>
        /// <param name="position">강체의 위치 (지역 좌표)</param>
        /// <param name="worldOrigin">엔진 영역의 월드 원점 (`PhysicsActiveArea.WorldOrigin`)</param>
        bool HasHeightData(Vertex3f position, Vertex3f worldOrigin);

        /// <summary>
        /// 강체가 이 월드와 닿는 접촉을 버퍼에 추가한다.
        /// </summary>
        /// <param name="body">검사할 동적 강체</param>
        /// <param name="worldOrigin">엔진 영역의 월드 원점 (`PhysicsActiveArea.WorldOrigin`)</param>
        /// <param name="buffer">접촉을 담을 버퍼</param>
        /// <returns>추가한 접촉 수</returns>
        uint Collide(RigidBody body, Vertex3f worldOrigin, ContactPoolBuffer buffer);
    }
}