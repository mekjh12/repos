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
    ///     SetCell / SetLabel 은 값이 바뀐 경우에만 메시를 다시 만든다.
    /// </summary>
    public class TileGridControl : UiControl
    {
        public const int MaxDivision = TileGridShader.MAX_DIVISION;
        public const int MaxCells = TileGridShader.MAX_CELLS;

        // ── 격자 ─────────────────────────────────────────────────────
        private readonly int[] _cells = new int[MaxCells];
        private int _division;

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

        // ── 라벨 ─────────────────────────────────────────────────────
        private readonly TextControl[] _labels;
        private readonly string[] _labelText;
        private bool _labelsDirty = true;
        private float _lastLineH = -1f;

        /// <summary>라벨 한 줄의 높이 (Bounds.H 대비 비율).</summary>
        public float LabelLineHeight { get; set; } = 0.08f;

        /// <summary>라벨 왼쪽 들여쓰기 (Bounds.W 대비 비율).</summary>
        public float LabelIndent { get; set; } = 0.0f;

        public int LabelCount => _labels.Length;

        public FontFamily FontFamily { get; set; }

        /// <summary>격자 영역 뒤에 깔 배경색. 알파 0 이면 그리지 않는다.</summary>
        public Vertex4f BackgroundColor { get; set; } = new Vertex4f(0f, 0f, 0f, 0f);

        // ─────────────────────────────────────────────────────────────

        public TileGridControl(
            string name,
            int division = 9,
            int labelLines = 0,
            int maxCharsPerLine = 64,
            float fontSize = -1f)
            : base(name)
        {
            _division = division < 1 ? 1 : (division > MaxDivision ? MaxDivision : division);

            // ProgressBar 와 같은 폰트 크기 규약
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
        /// 같은 문자열이면 아무 일도 하지 않는다 (메시 재생성 생략).
        /// </summary>
        public void SetLabel(int line, string text)
        {
            if (line < 0 || line >= _labelText.Length) return;
            if (text == null) text = "";
            if (string.Equals(_labelText[line], text, StringComparison.Ordinal)) return;

            _labelText[line] = text;
            _labelsDirty = true;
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

        // ── 렌더 ─────────────────────────────────────────────────────

        public override void Render(Rect parentBounds)
        {
            if (!IsVisible) return;

            Rect world = ResolveWorld(parentBounds);
            if (world.W <= 0f || world.H <= 0f) return;

            float lineH = LabelLineHeight * world.H;
            float labelsH = _labels.Length * lineH;
            float gridH = world.H - labelsH;
            if (gridH <= 0f) gridH = world.H;   // 라벨이 너무 크면 격자 우선

            Rect gridWorld = new Rect(world.X, world.Y, world.W, gridH);

            if (BackgroundColor.w > 0f)
                RectRenderer.Shared.Draw(gridWorld, BackgroundColor);

            TileGridRenderer.Shared.Draw(gridWorld, _cells, _division);

            if (_labels.Length == 0) return;

            // 줄 높이가 바뀌었거나 문자열이 바뀐 경우에만 메시를 다시 만든다.
            // (boundsH 는 월드 높이로 통일 — 상대/월드 혼용 방지)
            if (_labelsDirty || lineH != _lastLineH)
            {
                for (int i = 0; i < _labels.Length; i++)
                {
                    if (_labels[i].FontFamily == null)
                        _labels[i].FontFamily = FontFamily ?? FontFamilySet.Fallback;

                    _labels[i].SetText(_labelText[i], lineH);
                }
                _labelsDirty = false;
                _lastLineH = lineH;
            }

            float indent = LabelIndent * world.W;
            for (int i = 0; i < _labels.Length; i++)
            {
                Rect lineWorld = new Rect(
                    world.X + indent,
                    world.Y + gridH + i * lineH,
                    world.W - indent,
                    lineH);

                _labels[i].Render(lineWorld);
            }
        }

        public override void Dispose()
        {
            // 공용 렌더러는 여기서 해제하지 않는다.
            for (int i = 0; i < _labels.Length; i++) _labels[i]?.Dispose();
        }
    }
}