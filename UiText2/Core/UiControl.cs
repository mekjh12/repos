using System;

namespace UiText2
{
    /// <summary>
    /// 모든 UI 컨트롤의 추상 베이스.
    /// Bounds 는 부모 기준 0~1 상대좌표, World 는 마지막 Arrange 로 계산된 화면 기준 0~1 절대좌표.
    /// 한 프레임 = Arrange(위치 계산) → Render(그리기). 입력 판정도 World 를 쓴다.
    /// 마우스 입력은 UiRoot 가 히트테스트 후 On* 가상함수로 전달한다.
    /// </summary>
    public abstract class UiControl : IDisposable
    {
        // ── 멤버변수 ─────────────────────────────────────────────────

        private UiControlState _state; // UiRoot 가 설정한 Hover/Pressed/Focused 비트

        // ── 속성 ─────────────────────────────────────────────────────

        /// <summary>식별 이름</summary>
        public string Name { get; }

        /// <summary>부모 기준 0~1 상대 영역</summary>
        public Rect Bounds { get; set; } = Rect.Full;

        /// <summary>표시 여부</summary>
        public bool IsVisible { get; set; } = true;

        /// <summary>마지막 Arrange 로 계산된 화면 기준 0~1 영역 (Y top-down)</summary>
        public Rect World { get; protected set; } = Rect.Full;

        /// <summary>부모 컨테이너. Panel.Add 가 설정하고 Remove/Clear 가 비운다.</summary>
        public UiControl Parent { get; internal set; }

        /// <summary>입력을 받을 수 있는가(자신만). 부모까지 포함한 유효 값은 IsEffectivelyEnabled.</summary>
        public bool IsEnabled { get; set; } = true;

        /// <summary>자신과 모든 부모가 켜져 있는가.</summary>
        public bool IsEffectivelyEnabled
        {
            get
            {
                for (UiControl c = this; c != null; c = c.Parent)
                    if (!c.IsEnabled) return false;
                return true;
            }
        }

        /// <summary>자신과 모든 부모가 보이는가.</summary>
        public bool IsEffectivelyVisible
        {
            get
            {
                for (UiControl c = this; c != null; c = c.Parent)
                    if (!c.IsVisible) return false;
                return true;
            }
        }

        /// <summary>히트테스트 대상인가. 기본 false — 글자·진행바·타일격자는 클릭을 통과시킨다. Button 등은 true.</summary>
        public bool HitTestVisible { get; set; }

        /// <summary>마우스를 올리고 잠시(UiRoot.TooltipDelay) 있으면 보이는 설명. null/빈 문자열이면 없음. 히트테스트에 걸리는 컨트롤에서만 동작한다.</summary>
        public string TooltipText { get; set; }

        /// <summary>상호작용 상태. 읽을 때 IsEffectivelyEnabled 가 false 면 Disabled 비트가 붙는다. 설정은 UiRoot 만 한다.</summary>
        public UiControlState State
        {
            get
            {
                return IsEffectivelyEnabled ? _state : (_state | UiControlState.Disabled);
            }
            internal set
            {
                _state = value & ~UiControlState.Disabled; // Disabled 는 저장하지 않고 계산한다
            }
        }

        // ── 생성자 ───────────────────────────────────────────────────

        protected UiControl(string name)
        {
            Name = name;
        }

        // ── 공개함수 ─────────────────────────────────────────────────

        /// <summary>부모의 화면 영역으로 자신의 World 를 계산한다. 컨테이너는 재정의해서 자식도 Arrange 한다.</summary>
        public virtual void Arrange(Rect parentWorld)
        {
            World = ResolveWorld(parentWorld);
        }

        /// <summary>마지막 Arrange 결과(World)로 그린다.</summary>
        public abstract void Render();

        /// <summary>[호환] Arrange(parentBounds) 후 Render() 를 한 번에 호출한다.</summary>
        public void Render(Rect parentBounds)
        {
            Arrange(parentBounds);
            Render();
        }

        /// <summary>부모가 Panel 이면 자신을 형제 중 맨 위(마지막에 그려지는 위치)로 옮긴다.</summary>
        public void BringToFront()
        {
            Panel panel = Parent as Panel;
            if (panel != null)
                panel.BringChildToFront(this);
        }

        /// <summary>화면 좌표(0~1)에 닿는 최상위 컨트롤을 찾는다. 없으면 null. 비활성 컨트롤도 반환한다(클릭을 막기 위해).</summary>
        public virtual UiControl HitTest(float x, float y)
        {
            if (!IsVisible || !HitTestVisible) return null;
            return WorldContains(x, y) ? this : null;
        }

        /// <summary>마우스가 컨트롤 위로 들어옴.</summary>
        public virtual void OnMouseEnter() { }

        /// <summary>마우스가 컨트롤 밖으로 나감.</summary>
        public virtual void OnMouseLeave() { }

        /// <summary>
        /// 자신 또는 자손 컨트롤에서 마우스 버튼을 눌렀음. UiRoot 가 누른 컨트롤과 그 모든 부모에게(자식 → 부모 순) OnMouseDown 직전에 부른다.
        /// Window 가 맨 앞으로 오는 데 쓴다.
        /// </summary>
        public virtual void OnActivate() { }

        /// <summary>컨트롤 위에서 버튼을 누름 (x, y 는 화면 0~1).</summary>
        public virtual void OnMouseDown(UiMouseButton button, float x, float y) { }

        /// <summary>눌렀던 컨트롤에서 버튼을 뗌. 밖에서 떼도 호출된다.</summary>
        public virtual void OnMouseUp(UiMouseButton button, float x, float y) { }

        /// <summary>눌렀던 컨트롤 위에서 떼어 클릭이 성립함.</summary>
        public virtual void OnClick(UiMouseButton button) { }

        /// <summary>캡처 중(드래그)에 마우스가 움직임.</summary>
        public virtual void OnMouseMove(float x, float y) { }

        /// <summary>휠 회전. 처리했으면 true, false 면 부모로 전달된다.</summary>
        public virtual bool OnMouseWheel(int notches) { return false; }

        public abstract void Dispose();

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>부모 영역 안에서 내 Bounds 를 화면 좌표로 변환한다.</summary>
        protected Rect ResolveWorld(Rect parentBounds)
        {
            return new Rect(
                parentBounds.X + Bounds.X * parentBounds.W,
                parentBounds.Y + Bounds.Y * parentBounds.H,
                Bounds.W * parentBounds.W,
                Bounds.H * parentBounds.H);
        }

        /// <summary>x, y 가 World 안인가.</summary>
        protected bool WorldContains(float x, float y)
        {
            Rect w = World;
            return x >= w.X && x < w.X + w.W && y >= w.Y && y < w.Y + w.H;
        }
    }
}