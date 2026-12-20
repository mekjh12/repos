namespace Terrain.Streamer
{
    /// <summary>
    /// # 나무 충돌 결과 (TreeCollisionHit)
    /// `TreeStreamer.ResolveCircle` 이 돌려주는 결과
    ///
    /// ## 호출 쪽이 하는 일
    /// 1. 위치를 (`X`, `Y`) 로 바꾼다
    /// 2. 속도에서 법선 (`NormalX`, `NormalY`) 방향 성분을 지운다
    ///
    /// ---
    /// > 부딪히지 않았으면 `Count` 는 0, `X`, `Y` 는 입력 그대로, 법선은 0 이다
    /// > 여러 나무와 겹치면 가장 깊이 겹친 나무 기준으로 법선과 `Penetration` 을 채운다
    /// </summary>
    public struct TreeCollisionHit
    {
        public float X;             // 밀어낸 뒤 X (m). 부딪히지 않았으면 입력 그대로
        public float Y;             // 밀어낸 뒤 Y (m). 부딪히지 않았으면 입력 그대로
        public float NormalX;       // 밀어낸 방향 X (나무 -> 캐릭터, 단위 벡터). 부딪히지 않았으면 0
        public float NormalY;       // 밀어낸 방향 Y (나무 -> 캐릭터, 단위 벡터). 부딪히지 않았으면 0
        public float Penetration;   // 가장 깊이 겹친 값 (m)
        public int Count;           // 밀어낸 횟수 (반복 포함). 0 이면 부딪히지 않음
    }
}