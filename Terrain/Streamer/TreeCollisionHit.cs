namespace Terrain.Streamer
{
    /// <summary>
    /// 나무 충돌 질의 결과 (<see cref="TreeStreamer.ResolveCircle"/>).
    /// 호출 쪽은 위치를 (X, Y) 로 바꾸고, 속도에서 법선 (NormalX, NormalY) 방향 성분을 지운다.
    /// </summary>
    public struct TreeCollisionHit
    {
        // =================================================================
        //  멤버변수
        // =================================================================

        public float X;             // 밀어낸 뒤 X [m]. 부딪히지 않았으면 입력 그대로
        public float Y;             // 밀어낸 뒤 Y [m]
        public float NormalX;       // 가장 깊이 겹친 나무가 밀어낸 방향 (나무 → 캐릭터, 단위 벡터). 부딪히지 않았으면 0
        public float NormalY;
        public float Penetration;   // 가장 깊이 겹친 값 [m]
        public int Count;           // 밀어낸 횟수 (반복 포함). 0 이면 부딪히지 않음
    }
}