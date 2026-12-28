using OpenGL;

namespace Characters
{
    /// <summary>
    /// 시험 NPC 하나의 임시 두뇌 상태. `TestNpcSystem` 만 쓴다.
    /// </summary>
    internal class TestNpc
    {
        public Character Character;     // 캐릭터
        public Vertex3f Home;           // 세운 자리 (월드)
        public float Timer;             // 방향을 바꾸기까지 남은 시간 (초)
        public float Speed;             // 걷는 속도 (m/s)
        public Vertex3f Direction;      // 지금 가는 방향 (수평 단위 벡터)
    }
}