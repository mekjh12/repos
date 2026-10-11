using OpenGL;
using System;
using System.Collections.Generic;

namespace UiText2
{
    /// <summary>
    /// 자식 UiControl들을 담는 컨테이너.
    /// 배경색을 가지며 자식을 재귀적으로 렌더링한다.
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

            _map[key] = control;
            _order.Add(control);          // 추가 순서 = 렌더 순서 (뒤에 올수록 위에 그려짐)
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
            ctrl.SetText(string.IsNullOrEmpty(initialText) ? key : initialText, h);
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

        public void RebuildAll()
        {
            for (int i = 0; i < _order.Count; i++)
            {
                UiControl child = _order[i];
                if (child is TextControl tc) tc.Rebuild();
                else if (child is Panel p) p.RebuildAll();
            }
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
            c.Dispose();
            return true;
        }

        public void Clear()
        {
            for (int i = 0; i < _order.Count; i++) _order[i].Dispose();
            _order.Clear();
            _map.Clear();
        }

        // ─────────────────────────────────────────
        // 렌더
        // ─────────────────────────────────────────

        public override void Render(Rect parentBounds)
        {
            if (!IsVisible) return;
            Rect world = ResolveWorld(parentBounds);

            // 배경 그리기 (알파 > 0 일 때만)
            if (BackgroundColor.w > 0f)
                RectRenderer.Shared.Draw(world, BackgroundColor);

            for (int i = 0; i < _order.Count; i++)
                _order[i].Render(world);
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