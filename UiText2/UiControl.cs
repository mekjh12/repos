using System;

namespace UiText2
{
    /// <summary>
    /// 모든 UI 컨트롤의 추상 베이스.
    /// Bounds는 부모 기준 0~1 상대좌표.
    /// </summary>
    public abstract class UiControl : IDisposable
    {
        public string Name { get; }
        public Rect Bounds { get; set; } = Rect.Full;
        public bool IsVisible { get; set; } = true;

        protected UiControl(string name)
        {
            Name = name;
        }

        /// <summary>
        /// 부모의 실제 화면 Bounds를 받아 렌더링한다.
        /// </summary>
        public abstract void Render(Rect parentBounds);

        public abstract void Dispose();

        /// <summary>
        /// 부모 Bounds 안에서 내 Bounds를 실제 화면 좌표로 변환한다.
        /// </summary>
        protected Rect ResolveWorld(Rect parentBounds)
        {
            return new Rect(
                parentBounds.X + Bounds.X * parentBounds.W,
                parentBounds.Y + Bounds.Y * parentBounds.H,
                Bounds.W * parentBounds.W,
                Bounds.H * parentBounds.H);
        }
    }
}