using System;
using System.Collections.Generic;
using System.Drawing;

namespace Ui3d
{
    /// <summary>
    /// 2D UI 텍스트 요소들을 string 키로 관리하는 그룹 클래스.
    /// </summary>
    public class HudTextGroup : IDisposable
    {
        private readonly Dictionary<string, Text2d> _items = new Dictionary<string, Text2d>();
        private bool _isVisible = true;
        private bool _disposed = false;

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
        public T Add<T>(string key, T item) where T : Text2d
        {
            if (string.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));
            if (item == null) throw new ArgumentNullException(nameof(item));
            if (_items.ContainsKey(key)) throw new InvalidOperationException($"이미 존재하는 키: '{key}'");

            _items[key] = item;
            item.IsVisible = _isVisible;
            return item;
        }

        /// <summary>
        /// Text2d를 생성하면서 바로 그룹에 추가합니다.
        /// </summary>
        public Text2d AddText(
            string key, string text,
            float x, float y,
            int screenWidth, int screenHeight,
            Color? color,
            Text2d.TextAlignment alignment = Text2d.TextAlignment.Left | Text2d.TextAlignment.Top,
            float heightInPixels = 24.0f, float fontSize = 11.0f)
        {
            if (color == null) color = Color.Yellow;
            var item = new Text2d(text, x, y, screenWidth, screenHeight, alignment, heightInPixels);
            item.Color = (Color)color;
            item.Scale = fontSize;
            return Add(key, item);
        }

        /// <summary>
        /// BackgroundText2d를 생성하면서 바로 그룹에 추가합니다.
        /// </summary>
        public BackgroundText2d AddBackgroundText(
            string key, string text,
            float x, float y,
            int screenWidth, int screenHeight,
            Color? color,
            Text2d.TextAlignment alignment = Text2d.TextAlignment.Left | Text2d.TextAlignment.Top,
            float heightInPixels = 24.0f)
        {
            if (color==null) color = Color.Yellow;
            var item = new BackgroundText2d(text, x, y, screenWidth, screenHeight, alignment, heightInPixels);
            item.Color = (Color)color;
            return Add(key, item);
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
                item.Text = text;
            else
                throw new KeyNotFoundException($"키를 찾을 수 없음: '{key}'");
        }

        public void Position(string key, int x, int y)
        {
            if (_items.TryGetValue(key, out var item))
                item.SetPosition(x, y);
            else
                throw new KeyNotFoundException($"키를 찾을 수 없음: '{key}'");
        }

        /// <summary>
        /// 키로 항목을 가져옵니다. 없으면 null 반환.
        /// </summary>
        public Text2d Get(string key)
            => _items.TryGetValue(key, out var item) ? item : null;

        /// <summary>
        /// 키로 항목을 가져옵니다. (타입 캐스팅 포함)
        /// </summary>
        public T Get<T>(string key) where T : Text2d
            => _items.TryGetValue(key, out var item) ? item as T : null;

        /// <summary>
        /// 키 존재 여부 확인
        /// </summary>
        public bool Contains(string key) => _items.ContainsKey(key);

        /// <summary>
        /// 화면 크기 변경 시 전체 항목에 전파합니다.
        /// </summary>
        public void OnScreenResize(int width, int height)
        {
            foreach (var item in _items.Values)
                item.OnScreenResize(width, height);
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
        /// </summary>
        public void Render()
        {
            if (!_isVisible) return;

            foreach (var item in _items.Values)
                item.Render();
        }

        // ─────────────────────────────────────────
        // 인덱서
        // ─────────────────────────────────────────

        /// <summary>string 키로 항목 접근</summary>
        public Text2d this[string key] => _items[key];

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