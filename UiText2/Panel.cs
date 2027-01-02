using OpenGL;
using System;
using System.Collections.Generic;

namespace UiText2
{
    /// <summary>
    /// 자식 UiControl들을 담는 컨테이너.
    /// 배경색을 가지며 자식을 재귀적으로 Arrange / Render 한다.
    ///
    /// 자식은 Dictionary(조회용) + List(렌더 순서용) 두 자료구조로 관리한다.
    /// Dictionary 열거 순서는 보장되지 않아 z-order 가 흔들리기 때문.
    /// List&lt;T&gt; 의 foreach 는 struct 열거자라 힙 할당이 없다.
    /// </summary>
    public class Panel : UiControl
    {
        private readonly Dictionary<string, UiControl> _map
            = new Dictionary<string, UiControl>();

        private readonly List<UiControl> _order = new List<UiControl>();

        public Vertex4f BackgroundColor { get; set; } = new Vertex4f(0f, 0f, 0f, 0f); // 기본 투명

        public int ChildCount => _order.Count;

        public Panel(string name) : base(name) { }

        // ─────────────────────────────────────────
        // 자식 관리
        // ─────────────────────────────────────────

        public T Add<T>(string key, T control) where T : UiControl
        {
            if (string.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));
            if (control == null) throw new ArgumentNullException(nameof(control));
            if (_map.ContainsKey(key)) throw new InvalidOperationException($"이미 존재하는 키: '{key}'");
            if (control.Parent != null) throw new InvalidOperationException($"이미 다른 컨테이너에 속한 컨트롤: '{control.Name}'");

            _map[key] = control;
            _order.Add(control);          // 추가 순서 = 렌더 순서 (뒤에 올수록 위에 그려짐)
            control.Parent = this;
            return control;
        }

        public TextControl AddText(
            string key,
            string initialText = "",
            float x = 0f, float y = 0f,
            float w = 1f, float h = 1f,
            int maxChars = 64,
            float fontSize = 1.0f,
            Vertex4f? color = null,
            FontFamily fontFamily = null)
        {
            var ctrl = new TextControl(key, maxChars, fontSize);
            ctrl.Bounds = new Rect(x, y, w, h);
            ctrl.FontFamily = fontFamily ?? FontFamilySet.Fallback;
            if (color.HasValue) ctrl.Color = color.Value;
            ctrl.SetText(string.IsNullOrEmpty(initialText) ? key : initialText);
            return Add(key, ctrl);
        }

        public ProgressBar AddProgressBar(string key, Rect bounds, Vertex4f? fillColor = null, Vertex4f? backColor = null)
        {
            var bar = new ProgressBar(key);
            bar.Bounds = bounds;
            if (fillColor.HasValue) bar.FillColor = fillColor.Value;
            if (backColor.HasValue) bar.BackColor = backColor.Value;
            return Add(key, bar);
        }

        public void SetText(string key, string text)
        {
            Get<TextControl>(key)?.SetText(text);
        }

        /// <summary>메시는 렌더 직전에 자동으로 만들어지므로 할 일이 없다.</summary>
        [Obsolete("메시는 렌더 직전에 자동으로 만들어집니다. 호출할 필요가 없습니다.")]
        public void RebuildAll()
        {
        }

        public TileGridControl AddTileGrid(
            string key,
            Rect bounds,
            int division = 9,
            int labelLines = 0,
            int maxCharsPerLine = 64,
            float fontSize = -1f,
            FontFamily fontFamily = null)
        {
            var grid = new TileGridControl(key, division, labelLines, maxCharsPerLine, fontSize);
            grid.Bounds = bounds;
            grid.FontFamily = fontFamily ?? FontFamilySet.Fallback;
            return Add(key, grid);
        }

        public Panel AddPanel(string key, Rect bounds, Vertex4f? backgroundColor = null)
        {
            var panel = new Panel(key);
            panel.Bounds = bounds;
            if (backgroundColor.HasValue) panel.BackgroundColor = backgroundColor.Value;
            return Add(key, panel);
        }

        /// <summary>버튼을 만들어 추가한다. style 이 null 이면 UiStyle.Default. 글자 수 버퍼는 text 길이에 맞춰 최소 32.</summary>
        public Button AddButton(
            string key,
            Rect bounds,
            string text = "",
            UiStyle style = null,
            FontFamily fontFamily = null)
        {
            int maxChars = Math.Max(32, text != null ? text.Length : 0);
            var btn = new Button(key, text, maxChars);
            btn.Bounds = bounds;
            if (style != null) btn.Style = style;
            btn.FontFamily = fontFamily ?? FontFamilySet.Fallback;
            return Add(key, btn);
        }

        /// <summary>체크박스를 만들어 추가한다. style 이 null 이면 UiStyle.Default.</summary>
        public CheckBox AddCheckBox(
            string key,
            Rect bounds,
            string text = "",
            bool isChecked = false,
            UiStyle style = null,
            FontFamily fontFamily = null)
        {
            int maxChars = Math.Max(32, text != null ? text.Length : 0);
            var chk = new CheckBox(key, text, isChecked, maxChars);
            chk.Bounds = bounds;
            if (style != null) chk.Style = style;
            chk.FontFamily = fontFamily ?? FontFamilySet.Fallback;
            return Add(key, chk);
        }

        /// <summary>
        /// 라디오 버튼을 만들어 추가하고 group 에 넣는다(group 이 null 이면 단독 버튼).
        /// 한 그룹의 버튼들은 호출 순서대로 번호(0, 1, 2 …)가 매겨진다.
        /// </summary>
        public RadioButton AddRadioButton(
            string key,
            Rect bounds,
            string text,
            RadioGroup group,
            UiStyle style = null,
            FontFamily fontFamily = null)
        {
            int maxChars = Math.Max(32, text != null ? text.Length : 0);
            var radio = new RadioButton(key, text, maxChars);
            radio.Bounds = bounds;
            if (style != null) radio.Style = style;
            radio.FontFamily = fontFamily ?? FontFamilySet.Fallback;

            Add(key, radio);        // 키 중복 등으로 실패하면 그룹에 넣기 전에 예외가 난다
            if (group != null)
                group.Add(radio);
            return radio;
        }

        /// <summary>가로 슬라이더를 만들어 추가한다. showValue 면 오른쪽에 값 글자를 표시한다.</summary>
        public Slider AddSlider(
            string key,
            Rect bounds,
            float min,
            float max,
            float value,
            float step = 0f,
            UiStyle style = null,
            bool showValue = false,
            FontFamily fontFamily = null)
        {
            var slider = new Slider(key, min, max, value, step);
            slider.Bounds = bounds;
            if (style != null) slider.Style = style;
            slider.ShowValue = showValue;
            slider.FontFamily = fontFamily ?? FontFamilySet.Fallback;
            return Add(key, slider);
        }

        /// <summary>핫바(슬롯 줄)를 만들어 추가한다. 화면 전체를 덮는 투명 패널이며 슬롯은 화면 하단 가운데에 놓인다. style 이 null 이면 UiStyle.Default.</summary>
        public SlotBar AddSlotBar(string key, int slotCount = 9, UiStyle style = null)
        {
            var bar = new SlotBar(key, slotCount);
            if (style != null) bar.SlotStyle = style;
            return Add(key, bar);
        }

        /// <summary>칸을 여러 줄로 늘어놓은 판을 만들어 추가한다. keyLabels 는 칸마다 누르는 키의 이름이고, 그 수만큼 칸이 생긴다</summary>
        public SlotGrid AddSlotGrid(string key, string[] keyLabels)
        {
            return Add(key, new SlotGrid(key, keyLabels));
        }

        /// <summary>자식을 렌더 순서의 맨 뒤(가장 위에 그려지고 히트테스트도 가장 먼저)로 옮긴다. 자식이 아니면 무시.</summary>
        public void BringChildToFront(UiControl child)
        {
            int index = _order.IndexOf(child);
            if (index < 0 || index == _order.Count - 1) return;

            _order.RemoveAt(index);
            _order.Add(child);
        }

        /// <summary>창을 만들어 추가한다(처음엔 숨김 상태가 아님). 창 안의 컨트롤은 window.Content 에 추가한다.</summary>
        public Window AddWindow(string key, Rect bounds, string title = "")
        {
            var window = new Window(key, title);
            window.Bounds = bounds;
            return Add(key, window);
        }

        public UiControl Get(string key)
            => _map.TryGetValue(key, out var c) ? c : null;

        public T Get<T>(string key) where T : UiControl
            => _map.TryGetValue(key, out var c) ? c as T : null;

        public bool Contains(string key) => _map.ContainsKey(key);

        public bool Remove(string key)
        {
            if (!_map.TryGetValue(key, out var c)) return false;

            _map.Remove(key);
            _order.Remove(c);
            c.Parent = null;
            c.Dispose();
            return true;
        }

        public void Clear()
        {
            for (int i = 0; i < _order.Count; i++)
            {
                _order[i].Parent = null;
                _order[i].Dispose();
            }
            _order.Clear();
            _map.Clear();
        }

        // ─────────────────────────────────────────
        // 배치 / 렌더 / 히트테스트
        // ─────────────────────────────────────────

        /// <summary>자신의 World 를 계산하고 모든 자식을 같은 방식으로 Arrange 한다.</summary>
        public override void Arrange(Rect parentWorld)
        {
            base.Arrange(parentWorld);

            Rect world = World;
            for (int i = 0; i < _order.Count; i++)
                _order[i].Arrange(world);
        }

        /// <summary>
        /// 배경과 자식을 그린다.
        /// UiRenderState 는 중첩이 안전하므로 가장 바깥 Panel 이 GL 상태를 한 번만 저장·복원하고,
        /// 안쪽 Panel 은 깊이만 올리고 내린다.
        /// </summary>
        public override void Render()
        {
            if (!IsVisible) return;

            UiRenderState.Begin();
            try
            {
                // 배경 그리기 (알파 > 0 일 때만)
                if (BackgroundColor.w > 0f)
                    RectRenderer.Shared.Draw(World, BackgroundColor);

                RenderChildren();
            }
            finally
            {
                UiRenderState.End();
            }
        }

        /// <summary>자식을 렌더 순서대로 그린다. (UiRenderState.Begin/End 는 호출자가 맡는다 — Window 처럼 Render 를 재정의하는 컨테이너용)</summary>
        protected void RenderChildren()
        {
            for (int i = 0; i < _order.Count; i++)
                _order[i].Render();
        }

        /// <summary>
        /// 자식을 렌더 순서의 반대(위에 그려진 것부터)로 히트테스트한다.
        /// 자식에 닿지 않으면 자신: HitTestVisible 이거나 배경 알파 > 0 이면 World 안에서 입력을 막고,
        /// 투명한 패널은 통과시켜 게임이 입력을 받게 한다.
        /// 자식은 Panel 영역 밖이어도 검사한다(클리핑은 확장 단계에서 추가).
        /// </summary>
        public override UiControl HitTest(float x, float y)
        {
            if (!IsVisible) return null;

            for (int i = _order.Count - 1; i >= 0; i--)
            {
                UiControl hit = _order[i].HitTest(x, y);
                if (hit != null) return hit;
            }

            if ((HitTestVisible || BackgroundColor.w > 0f) && WorldContains(x, y))
                return this;

            return null;
        }

        // ─────────────────────────────────────────
        // Dispose
        // ─────────────────────────────────────────

        public override void Dispose()
        {
            // RectRenderer.Shared 는 공용이므로 여기서 해제하지 않는다.
            Clear();
        }
    }
}