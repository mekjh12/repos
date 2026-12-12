namespace UiText2
{
    /// <summary>
    /// 진행 중인 드래그 하나의 상태와 드래그 아이콘 그리기.
    /// UI 는 하나만 쓴다는 전제로 static 이다 (UiRoot.CurrentFrame 과 같은 방식).
    /// ItemSlot 이 Begin/Move/End 를 부르고, UiRoot 가 Render(맨 위에 그림)와 Cancel(캡처 강제 해제 때)을 부른다.
    /// GC 할당은 없다.
    /// </summary>
    public static class UiDrag
    {
        // ── 상수 ──
        private const float GHOST_ALPHA = 0.75f;   // 드래그 아이콘 불투명도

        // ── 멤버변수 ──
        private static ItemSlot _source;           // 끌고 있는 출발 칸 (null = 드래그 아님)
        private static ItemSlot _target;           // 지금 커서 아래의 놓을 수 있는 칸 (없으면 null)
        private static float _x;                   // 커서 X (0~1)
        private static float _y;                   // 커서 Y (0~1)

        // ── 속성 ──

        /// <summary>드래그 중인가.</summary>
        public static bool IsDragging
        {
            get { return _source != null; }
        }

        /// <summary>끌고 있는 출발 칸. 드래그 중이 아니면 null.</summary>
        public static ItemSlot Source
        {
            get { return _source; }
        }

        /// <summary>지금 놓으면 받게 될 칸(강조 표시용). 없으면 null.</summary>
        public static ItemSlot Target
        {
            get { return _target; }
        }

        // ── 정적함수 ──

        /// <summary>드래그를 시작한다.</summary>
        public static void Begin(ItemSlot source, float x, float y)
        {
            _source = source;
            _target = null;
            _x = x;
            _y = y;
        }

        /// <summary>커서 위치와 놓을 후보 칸을 갱신한다. 드래그 중이 아니면 무시.</summary>
        public static void Move(float x, float y, ItemSlot target)
        {
            if (_source == null) return;

            _x = x;
            _y = y;
            _target = target;
        }

        /// <summary>드래그를 끝낸다 (놓기 처리는 호출자가 한다).</summary>
        public static void End()
        {
            _source = null;
            _target = null;
        }

        /// <summary>드래그를 취소한다 (놓기 없음). 입력이 취소되거나 출발 칸이 제거될 때.</summary>
        public static void Cancel()
        {
            _source = null;
            _target = null;
        }

        /// <summary>드래그 아이콘을 커서 위치에 그린다. UiRoot.Render 에서 모든 UI 위에, 커서 아래에 부른다.</summary>
        public static void Render()
        {
            if (_source == null) return;

            _source.DrawGhost(_x, _y, GHOST_ALPHA);
        }
    }
}