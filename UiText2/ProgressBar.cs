using OpenGL;
using System;

namespace UiText2
{
    /// <summary>
    /// 진행 바 + 바 안 라벨 + 오른쪽 설명.
    ///
    /// GC 주의사항:
    ///  - 라벨 문자열("42%", "3 / 10")은 char[] 에 직접 찍는다. 문자열 보간을
    ///    매 프레임 돌리면 프레임당 string 2~3개가 Gen0 에 쌓인다.
    ///  - 표시값이 바뀌지 않았으면 메시 재생성과 GPU 업로드를 통째로 건너뛴다.
    ///  - RectRenderer 는 공용 인스턴스를 쓴다. (컨트롤마다 VAO/VBO 생성 금지)
    /// </summary>
    public class ProgressBar : UiControl
    {
        private readonly TextControl _label;   // 바 안 진행값
        private readonly TextControl _desc;    // 바 오른쪽 설명

        public float Value { get; set; } = 0f;
        public float MaxValue { get; set; } = 1f;
        public bool ShowText { get; set; } = true;

        public Vertex4f FillColor { get; set; } = new Vertex4f(0f, 0.8f, 0f, 1f);
        public Vertex4f BackColor { get; set; } = new Vertex4f(0.2f, 0.2f, 0.2f, 0.8f);
        public Vertex4f TextColor { get; set; } = new Vertex4f(1f, 1f, 1f, 1f);
        public Vertex4f DescColor { get; set; } = new Vertex4f(1f, 1f, 0f, 1f);

        /// <summary>바가 차지하는 너비 비율 (0~1). 나머지 오른쪽이 설명.</summary>
        public float BarRatio { get; set; } = 0.6f;

        private string _descText = "";
        private bool _descDirty = false;

        // ── 라벨 무할당 포맷 버퍼 ────────────────────────────────────
        private readonly char[] _fmt = new char[24];
        private long _labelKey = long.MinValue;   // 마지막으로 그린 라벨의 식별값
        private float _labelBoundsH = -1f;        // 높이가 바뀌면 메시를 다시 만들어야 함

        public string Description
        {
            get => _descText;
            set
            {
                if (_descText == value) return;   // 같은 값이면 무시
                _descText = value;
                _descDirty = true;
            }
        }

        public ProgressBar(string name) : base(name)
        {
            float fillFontSize = (1f / (float)TextMeshCreator.LINE_HEIGHT) * 0.8f;

            _label = new TextControl(name + "_label", maxChars: 24, fontSize: fillFontSize);
            _label.Bounds = new Rect(0.01f, 0.1f, 0.98f, 0.8f);

            _desc = new TextControl(name + "_desc", maxChars: 64, fontSize: fillFontSize);
            _desc.Bounds = new Rect(0.01f, 0.1f, 0.98f, 0.8f);
        }

        public void SetValue(float value)
        {
            Value = value;
            // MaxValue 건드리지 않음
        }

        public void SetValueWithMax(float value, float max)
        {
            Value = value;
            MaxValue = max;
        }

        public override void Render(Rect parentBounds)
        {
            if (!IsVisible) return;

            RectRenderer rr = RectRenderer.Shared;

            if (_label.FontFamily == null)
                _label.FontFamily = FontFamilySet.Fallback;
            if (_desc.FontFamily == null)
                _desc.FontFamily = FontFamilySet.Fallback;

            _label.Color = TextColor;
            _desc.Color = DescColor;

            Rect world = ResolveWorld(parentBounds);

            // ── 바 영역 / 설명 영역 분리 ──────────────────────────────
            float gap = world.W * 0.01f;
            float barW = world.W * BarRatio;
            float descW = world.W * (1f - BarRatio) - gap;

            Rect barWorld = new Rect(world.X, world.Y, barW, world.H);
            Rect descWorld = new Rect(world.X + barW + gap, world.Y, descW, world.H);

            // ── 배경 ──────────────────────────────────────────────────
            // (기존의 world 전체 Draw 는 설명 영역까지 덮던 중복 호출이라 제거)
            rr.Draw(barWorld, BackColor);
            rr.DrawOutline(barWorld, new Vertex4f(0.6f, 0.6f, 0.6f, 1f), 0.001f);

            // ── 진행 채움 ─────────────────────────────────────────────
            float ratio = MaxValue > 0f ? Value / MaxValue : 0f;
            if (ratio < 0f) ratio = 0f;
            else if (ratio > 1f) ratio = 1f;

            if (ratio > 0f)
                rr.Draw(new Rect(barWorld.X, barWorld.Y, barWorld.W * ratio, barWorld.H), FillColor);

            // ── 바 안 텍스트 (표시값이 바뀐 경우에만 재생성) ──────────
            if (ShowText)
            {
                long key = BuildLabelKey(ratio);
                if (key != _labelKey || world.H != _labelBoundsH)
                {
                    int len = FormatLabel(ratio);
                    _label.SetText(_fmt, len, world.H);   // string 할당 없음
                    _labelKey = key;
                    _labelBoundsH = world.H;
                }
                _label.Render(barWorld);
            }

            // ── 오른쪽 설명 텍스트 ────────────────────────────────────
            if (!string.IsNullOrEmpty(_descText))
            {
                if (_descDirty)
                {
                    _desc.SetText(_descText, world.H);
                    _descDirty = false;
                }
                _desc.Render(descWorld);
            }
        }

        // ─────────────────────────────────────────────────────────────
        //  무할당 라벨 포맷
        // ─────────────────────────────────────────────────────────────

        /// <summary>표시 내용이 실제로 바뀌었는지 판별하는 식별값.</summary>
        private long BuildLabelKey(float ratio)
        {
            if (MaxValue == 1f)
                return (long)(int)(ratio * 100f);

            return ((long)(int)Value << 32) ^ (uint)(int)MaxValue;
        }

        /// <summary>_fmt 에 라벨을 찍고 길이를 반환한다.</summary>
        private int FormatLabel(float ratio)
        {
            int p = 0;
            if (MaxValue == 1f)
            {
                p = WriteInt(_fmt, p, (int)(ratio * 100f));
                _fmt[p++] = '%';
            }
            else
            {
                p = WriteInt(_fmt, p, (int)Value);
                _fmt[p++] = ' ';
                _fmt[p++] = '/';
                _fmt[p++] = ' ';
                p = WriteInt(_fmt, p, (int)MaxValue);
            }
            return p;
        }

        /// <summary>정수를 char[] 에 직접 기록한다. (int.ToString 할당 회피)</summary>
        private static int WriteInt(char[] buf, int pos, int value)
        {
            if (value < 0)
            {
                buf[pos++] = '-';
                value = -value;
            }

            int start = pos;
            do
            {
                buf[pos++] = (char)('0' + (value % 10));
                value /= 10;
            } while (value > 0 && pos < buf.Length);

            // 자릿수를 역순으로 찍었으므로 뒤집는다
            for (int a = start, b = pos - 1; a < b; a++, b--)
            {
                char t = buf[a]; buf[a] = buf[b]; buf[b] = t;
            }
            return pos;
        }

        public override void Dispose()
        {
            // RectRenderer.Shared 는 공용이므로 여기서 해제하지 않는다.
            _label?.Dispose();
            _desc?.Dispose();
        }
    }
}