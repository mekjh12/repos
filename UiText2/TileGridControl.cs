using OpenGL;
using System;

namespace UiText2
{
    /// <summary>
    /// n×n 타일 격자 + 격자 아래 텍스트 라벨 줄들을 묶은 UI 컨트롤.
    ///
    ///  ┌─────────────────┐  ← Bounds
    ///  │                 │
    ///  │   n×n 격자       │   높이 = Bounds.H - (라벨 줄 수 × LabelLineHeight)
    ///  │                 │
    ///  ├─────────────────┤
    ///  │ 라벨 0           │   각 줄 높이 = LabelLineHeight × Bounds.H
    ///  │ 라벨 1           │
    ///  └─────────────────┘
    ///
    /// 셀 인덱스는 TileGridColor 상수를 쓴다.
    /// row 0 은 격자의 아래쪽 행이다. (원본 gl_FragCoord 기준과 동일)
    ///
    /// GC: 셀 배열·라벨 TextControl 을 모두 생성 시 한 번만 할당한다.
    ///     SetLabel 은 값이 바뀐 경우에만 라벨을 다시 설정한다.
    /// </summary>
    public class TileGridControl : UiControl
    {
        // ── 상수 ─────────────────────────────────────────────────────
        public const int MaxDivision = TileGridShader.MAX_DIVISION;   // 분할 수 상한
        public const int MaxCells = TileGridShader.MAX_CELLS;         // 셀 수 상한

        // ── 멤버변수 ─────────────────────────────────────────────────
        private readonly int[] _cells = new int[MaxCells];   // 셀 색상 인덱스 (row 0 = 아래쪽)
        private int _division;                                // 분할 수 n

        private readonly TextControl[] _labels;               // 라벨 줄들
        private readonly string[] _labelText;                 // 줄별 현재 문자열 (같은 값 재설정 방지)
        private FontFamily _fontFamily;                       // 라벨 폰트

        private Rect _gridWorld;                              // Arrange 에서 계산한 격자 영역

        // ── 속성 ─────────────────────────────────────────────────────

        /// <summary>분할 수 n. 1 ~ MaxDivision 으로 클램프된다.</summary>
        public int Division
        {
            get => _division;
            set
            {
                int v = value < 1 ? 1 : (value > MaxDivision ? MaxDivision : value);
                if (v == _division) return;
                _division = v;
                Clear();
            }
        }

        public int CellCount => _division * _division;

        /// <summary>라벨 한 줄의 높이 (Bounds.H 대비 비율).</summary>
        public float LabelLineHeight { get; set; } = 0.08f;

        /// <summary>라벨 왼쪽 들여쓰기 (Bounds.W 대비 비율).</summary>
        public float LabelIndent { get; set; } = 0.0f;

        public int LabelCount => _labels.Length;

        /// <summary>라벨 폰트. 설정하면 모든 라벨에 전달된다. null 이면 Fallback 을 쓴다.</summary>
        public FontFamily FontFamily
        {
            get => _fontFamily;
            set
            {
                _fontFamily = value;
                for (int i = 0; i < _labels.Length; i++)
                    _labels[i].FontFamily = value;
            }
        }

        /// <summary>격자 영역 뒤에 깔 배경색. 알파 0 이면 그리지 않는다.</summary>
        public Vertex4f BackgroundColor { get; set; } = new Vertex4f(0f, 0f, 0f, 0f);

        // ── 생성자 ───────────────────────────────────────────────────

        public TileGridControl(
            string name,
            int division = 9,
            int labelLines = 0,
            int maxCharsPerLine = 64,
            float fontSize = -1f)
            : base(name)
        {
            _division = division < 1 ? 1 : (division > MaxDivision ? MaxDivision : division);

            // 라벨 폰트 크기: 글자 줄 높이 = 라벨 줄 높이의 80%
            if (fontSize <= 0f)
                fontSize = (1f / (float)TextMeshCreator.LINE_HEIGHT) * 0.8f;

            int lines = labelLines < 0 ? 0 : labelLines;
            _labels = new TextControl[lines];
            _labelText = new string[lines];

            for (int i = 0; i < lines; i++)
            {
                _labels[i] = new TextControl($"{name}_label{i}", maxCharsPerLine, fontSize);
                _labels[i].Bounds = Rect.Full;   // 줄 영역을 그대로 사용
                _labelText[i] = "";
            }
        }

        // ── 격자 조작 ────────────────────────────────────────────────

        /// <summary>모든 셀을 비활성(투명)으로 되돌린다.</summary>
        public void Clear()
        {
            Array.Clear(_cells, 0, _cells.Length);
        }

        /// <summary>
        /// 셀 색상 인덱스를 설정한다. row 0 = 아래쪽 행.
        /// </summary>
        public void SetCell(int col, int row, int colorIndex)
        {
            if (col < 0 || col >= _division || row < 0 || row >= _division) return;
            _cells[row * _division + col] = colorIndex;
        }

        public int GetCell(int col, int row)
        {
            if (col < 0 || col >= _division || row < 0 || row >= _division) return 0;
            return _cells[row * _division + col];
        }

        /// <summary>
        /// 중심 기준 오프셋으로 설정한다. (dx, dy = -n/2 ~ +n/2)
        /// dy 가 음수면 아래쪽 행이다.
        /// </summary>
        public void SetCellOffset(int dx, int dy, int colorIndex)
        {
            int half = _division / 2;
            SetCell(dx + half, dy + half, colorIndex);
        }

        // ── 라벨 조작 ────────────────────────────────────────────────

        /// <summary>
        /// 라벨 줄의 문자열을 설정한다.
        /// 같은 문자열이면 아무 일도 하지 않는다. (GL 호출 없음)
        /// </summary>
        public void SetLabel(int line, string text)
        {
            if (line < 0 || line >= _labelText.Length) return;
            if (text == null) text = "";
            if (string.Equals(_labelText[line], text, StringComparison.Ordinal)) return;

            _labelText[line] = text;
            _labels[line].SetText(text);
        }

        public void SetLabelColor(int line, Vertex4f color)
        {
            if (line < 0 || line >= _labels.Length) return;
            _labels[line].Color = color;
        }

        public void SetLabelColor(Vertex4f color)
        {
            for (int i = 0; i < _labels.Length; i++) _labels[i].Color = color;
        }

        public TextControl GetLabel(int line)
            => (line >= 0 && line < _labels.Length) ? _labels[line] : null;

        // ── 배치 / 렌더 ──────────────────────────────────────────────

        /// <summary>격자 영역과 라벨 줄 영역을 계산하고 라벨들을 Arrange 한다.</summary>
        public override void Arrange(Rect parentWorld)
        {
            base.Arrange(parentWorld);

            Rect world = World;

            float lineH = LabelLineHeight * world.H;
            float labelsH = _labels.Length * lineH;
            float gridH = world.H - labelsH;
            if (gridH <= 0f) gridH = world.H;   // 라벨이 너무 크면 격자 우선

            _gridWorld = new Rect(world.X, world.Y, world.W, gridH);

            float indent = LabelIndent * world.W;
            for (int i = 0; i < _labels.Length; i++)
            {
                _labels[i].Arrange(new Rect(
                    world.X + indent,
                    world.Y + gridH + i * lineH,
                    world.W - indent,
                    lineH));
            }
        }

        public override void Render()
        {
            if (!IsVisible) return;

            Rect world = World;
            if (world.W <= 0f || world.H <= 0f) return;

            if (BackgroundColor.w > 0f)
                RectRenderer.Shared.Draw(_gridWorld, BackgroundColor);

            TileGridRenderer.Shared.Draw(_gridWorld, _cells, _division);

            for (int i = 0; i < _labels.Length; i++)
                _labels[i].Render();
        }

        public override void Dispose()
        {
            // 공용 렌더러는 여기서 해제하지 않는다.
            for (int i = 0; i < _labels.Length; i++) _labels[i]?.Dispose();
        }
    }
}