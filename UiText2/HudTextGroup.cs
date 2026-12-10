using System;
using System.Collections.Generic;

namespace UiText2
{
    /// <summary>
    /// 2D UI 텍스트 요소들을 string 키로 관리하는 그룹 클래스.
    /// </summary>
    public class HudTextGroup : IDisposable
    {
        private UiText2.FontRenderer _fontRenderer = new UiText2.FontRenderer();
        private readonly Dictionary<string, Text> _items = new Dictionary<string, Text>();
        private bool _isVisible = true;
        private bool _disposed = false;
        private int _screenW, _screenH;
        public Rect Bounds { get; set; } = Rect.Full;

        public HudTextGroup(int screenWidth, int screenHeight)
        {
            _screenW = screenWidth;
            _screenH = screenHeight;
            UiScreen.Resize(screenWidth, screenHeight);
        }

        /// <summary>그룹 전체 표시 여부</summary>
        public bool IsVisible
        {
            get => _isVisible;
            set
            {
                _isVisible = value;
                foreach (var item in _items.Values)
                    item.IsVisible = value;
            }
        }

        /// <summary>현재 등록된 텍스트 수</summary>
        public int Count => _items.Count;

        // ─────────────────────────────────────────
        // 추가
        // ─────────────────────────────────────────

        /// <summary>
        /// Text2d 인스턴스를 키와 함께 추가합니다.
        /// </summary>
        public T Add<T>(string key, T item) where T : Text
        {
            if (string.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));
            if (item == null) throw new ArgumentNullException(nameof(item));
            if (_items.ContainsKey(key)) throw new InvalidOperationException($"이미 존재하는 키: '{key}'");

            _items[key] = item;
            item.IsVisible = _isVisible;
            return item;
        }

        /// <summary>
        /// Text를 생성하고 그룹에 추가합니다.
        /// x, y는 0~1 정규화 좌표 (Y 는 top-down: 0,0 = 좌상단)
        /// </summary>
        public Text AddText(
            string key, string initialText = "",
            float x = 0.0f, float y = 0.0f,
            int maxChars = 64,
            float fontSize = 1.0f,
            OpenGL.Vertex4f? color = null,
            FontFamily fontFamily = null)
        {
            var text = new Text(key, maxChars, fontSize);
            text.Position = new OpenGL.Vertex2f(x, y);  // 이미 정규화된 값 그대로
            text.FontFamily = fontFamily ?? FontFamilySet.Fallback;
            if (color.HasValue) text.Color = color.Value;

            // 메시 생성은 렌더 직전(EnsureMesh)에 일어난다.
            text.SetText(string.IsNullOrEmpty(initialText) ? key : initialText);

            return Add(text.Name, text);
        }

        // ─────────────────────────────────────────
        // 삭제
        // ─────────────────────────────────────────

        /// <summary>
        /// 키로 항목을 제거하고 Dispose합니다.
        /// </summary>
        public bool Remove(string key)
        {
            if (_items.TryGetValue(key, out var item))
            {
                _items.Remove(key);
                item.Dispose();
                return true;
            }
            return false;
        }

        /// <summary>
        /// 전체 초기화 (모두 Dispose 후 목록 비움)
        /// </summary>
        public void Clear()
        {
            foreach (var item in _items.Values)
                item.Dispose();
            _items.Clear();
        }

        // ─────────────────────────────────────────
        // 업데이트
        // ─────────────────────────────────────────

        /// <summary>
        /// 키로 텍스트 내용을 변경합니다.
        /// </summary>
        public void UpdateText(string key, string text)
        {
            if (_items.TryGetValue(key, out var item))
                item.SetText(text);
            else
                throw new KeyNotFoundException($"키를 찾을 수 없음: '{key}'");
        }

        /// <summary>
        /// 키로 텍스트 내용을 변경합니다. (char[] 버전 — string 할당 없음)
        /// </summary>
        public void UpdateText(string key, char[] source, int length)
        {
            if (_items.TryGetValue(key, out var item))
                item.SetText(source, length);
            else
                throw new KeyNotFoundException($"키를 찾을 수 없음: '{key}'");
        }

        public void Position(string key, int x, int y)
        {
            if (_items.TryGetValue(key, out var item))
                item.Position = new OpenGL.Vertex2f(
                    _screenW > 0 ? (float)x / _screenW : 0f,
                    _screenH > 0 ? (float)y / _screenH : 0f);
            else
                throw new KeyNotFoundException($"키를 찾을 수 없음: '{key}'");
        }

        /// <summary>
        /// 키로 항목을 가져옵니다. 없으면 null 반환.
        /// </summary>
        public Text Get(string key)
            => _items.TryGetValue(key, out var item) ? item : null;

        /// <summary>
        /// 키로 항목을 가져옵니다. (타입 캐스팅 포함)
        /// </summary>
        public T Get<T>(string key) where T : Text
            => _items.TryGetValue(key, out var item) ? item as T : null;

        /// <summary>
        /// 키 존재 여부 확인
        /// </summary>
        public bool Contains(string key) => _items.ContainsKey(key);

        /// <summary>
        /// 화면 크기 변경 시 호출합니다. 글자 크기·비율은 렌더 시점에 uniform 으로 반영되므로
        /// 메시를 다시 만들지 않습니다.
        /// </summary>
        public void OnScreenResize(int width, int height)
        {
            _screenW = width;
            _screenH = height;
            UiScreen.Resize(width, height);
        }

        /// <summary>
        /// 전체 투명도를 일괄 설정합니다.
        /// </summary>
        public void SetAlpha(float alpha)
        {
            foreach (var item in _items.Values)
                item.Alpha = alpha;
        }

        // ─────────────────────────────────────────
        // 렌더링
        // ─────────────────────────────────────────

        /// <summary>
        /// 그룹 내 모든 텍스트를 렌더링합니다.
        /// GL 상태는 그룹 전체에 대해 한 번만 저장·복원합니다.
        /// </summary>
        public void Render()
        {
            if (!_isVisible) return;

            UiRenderState.Begin();
            try
            {
                foreach (var item in _items.Values)
                {
                    _fontRenderer.Render(item, Bounds);
                }
            }
            finally
            {
                UiRenderState.End();
            }
        }

        // ─────────────────────────────────────────
        // 인덱서
        // ─────────────────────────────────────────

        /// <summary>string 키로 항목 접근</summary>
        public Text this[string key] => _items[key];

        // ─────────────────────────────────────────
        // Dispose
        // ─────────────────────────────────────────

        public void Dispose()
        {
            if (_disposed) return;
            Clear();
            _disposed = true;
        }
    }
}