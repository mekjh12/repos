using System;

namespace UiText2
{
    /// <summary>
    /// 가로 슬라이더. 누르면 그 위치로 이동하고 드래그할 수 있으며(창 밖에서 놓아도 끝까지 이어진다),
    /// 휠은 한 칸씩 움직인다. 선택적으로 오른쪽에 값 글자를 표시한다.
    /// 값 변경 알림은 사용자가 조작했을 때만 발생한다: 이벤트 ValueChanged, 그리고 그 프레임에만 true 인 WasChanged.
    /// 코드에서 Value 를 대입하면 이벤트 없이 값만 바뀐다(게임 상태와 UI 를 맞추는 용도).
    /// </summary>
    public class Slider : UiControl
    {
        // ── 상수 ──
        private const float TRACK_HEIGHT_RATIO = 0.25f;  // 트랙 두께 / 컨트롤 높이
        private const float THUMB_HEIGHT_RATIO = 0.8f;   // 손잡이 높이 / 컨트롤 높이
        private const float THUMB_ASPECT = 0.5f;         // 손잡이 폭 / 손잡이 높이 (화면 픽셀 기준)
        private const float VALUE_WIDTH_RATIO = 0.22f;   // 값 글자 영역 폭 / 컨트롤 폭 (ShowValue 일 때)
        private const float VALUE_GAP_RATIO = 0.02f;     // 트랙과 값 글자 사이 간격 / 컨트롤 폭
        private const int WHEEL_STEPS = 20;              // step=0 일 때 휠 한 칸 = 범위의 1/20
        private const int VALUE_BUFFER_SIZE = 16;        // 값 글자 버퍼 크기

        // ── 멤버변수 ──
        private float _min;                       // 최소값
        private float _max;                       // 최대값 (항상 min 이상)
        private float _value;                     // 현재 값 (min~max, step 으로 정렬됨)
        private float _step;                      // 값 간격 (0 = 연속)
        private int _decimals;                    // 값 글자 소수 자릿수
        private bool _showValue;                  // 값 글자 표시 여부
        private bool _textDirty = true;           // 값 글자를 다시 포맷해야 하는가
        private bool _dragging;                   // 드래그 중
        private int _changedFrame = -1;           // 사용자 조작으로 바뀐 마지막 UiRoot.CurrentFrame
        private UiStyle _style;                   // 현재 스타일 (null 이 되지 않는다)
        private float _appliedTextRatio = -1f;    // 값 라벨 FontSize 에 반영한 TextHeightRatio
        private Rect _trackArea;                  // 트랙이 차지하는 영역 (값 글자 영역 제외, 화면 0~1)
        private float _thumbW;                    // 손잡이 폭 (화면 0~1)
        private readonly TextControl _valueLabel; // 값 글자
        private readonly char[] _valueBuffer;     // 값 글자 포맷 버퍼 (할당 방지)

        // ── 속성 ──

        /// <summary>외형. null 을 넣으면 UiStyle.Default. 바꾸려면 Clone() 한 새 인스턴스를 대입한다.</summary>
        public UiStyle Style
        {
            get { return _style; }
            set { _style = value ?? UiStyle.Default; }
        }

        /// <summary>최소값. max 보다 크게 넣으면 max 도 같이 올라간다.</summary>
        public float Min
        {
            get { return _min; }
            set
            {
                _min = value;
                if (_max < _min) _max = _min;
                ResnapValue();
            }
        }

        /// <summary>최대값. min 보다 작게 넣으면 min 도 같이 내려간다.</summary>
        public float Max
        {
            get { return _max; }
            set
            {
                _max = value;
                if (_min > _max) _min = _max;
                ResnapValue();
            }
        }

        /// <summary>현재 값. 코드에서 대입하면 이벤트 없이 바뀐다. min~max 로 제한되고 step 으로 정렬된다.</summary>
        public float Value
        {
            get { return _value; }
            set
            {
                float v = Snap(value);
                if (v == _value) return;
                _value = v;
                _textDirty = true;
            }
        }

        /// <summary>값 간격(0 이면 연속). 음수는 0.</summary>
        public float Step
        {
            get { return _step; }
            set
            {
                _step = value < 0f ? 0f : value;
                ResnapValue();
            }
        }

        /// <summary>손잡이 위치 비율 0~1.</summary>
        public float Ratio
        {
            get { return _max > _min ? (_value - _min) / (_max - _min) : 0f; }
        }

        /// <summary>값 글자를 오른쪽에 표시할지.</summary>
        public bool ShowValue
        {
            get { return _showValue; }
            set
            {
                if (_showValue == value) return;
                _showValue = value;
                _textDirty = true;
            }
        }

        /// <summary>값 글자 소수 자릿수(0~6).</summary>
        public int Decimals
        {
            get { return _decimals; }
            set
            {
                int d = value < 0 ? 0 : (value > UiFormat.MAX_DECIMALS ? UiFormat.MAX_DECIMALS : value);
                if (_decimals == d) return;
                _decimals = d;
                _textDirty = true;
            }
        }

        /// <summary>값 글자 폰트. null 이면 FontFamilySet.Fallback.</summary>
        public FontFamily FontFamily
        {
            get { return _valueLabel.FontFamily; }
            set { _valueLabel.FontFamily = value; }
        }

        /// <summary>드래그 중인가.</summary>
        public bool IsDragging
        {
            get { return _dragging; }
        }

        /// <summary>이번 프레임에 사용자가 값을 바꿨는가.</summary>
        public bool WasChanged
        {
            get { return _changedFrame == UiRoot.CurrentFrame; }
        }

        // ── 이벤트 ──

        /// <summary>사용자 조작(클릭·드래그·휠)으로 값이 바뀔 때마다 발생한다. 코드 대입으로는 발생하지 않는다.</summary>
        public event Action<Slider> ValueChanged;

        // ── 생성자 ──

        /// <param name="step">값 간격(0=연속). 1 이상의 정수 간격이면 값 글자는 소수 0자리, 아니면 2자리가 기본.</param>
        public Slider(string name, float min = 0f, float max = 1f, float value = 0f, float step = 0f)
            : base(name)
        {
            HitTestVisible = true;
            _style = UiStyle.Default;

            _min = min;
            _max = max < min ? min : max;
            _step = step < 0f ? 0f : step;
            _decimals = (_step >= 1f && _step == (float)Math.Floor(_step)) ? 0 : 2;

            _valueBuffer = new char[VALUE_BUFFER_SIZE];
            _valueLabel = new TextControl(name + "_value", VALUE_BUFFER_SIZE, 1f);
            _valueLabel.HAlign = UiHAlign.Right;
            _valueLabel.VAlign = UiVAlign.Middle;
            _valueLabel.Bounds = Rect.Full;

            _value = Snap(value);
        }

        // ── 공개함수 ──

        /// <summary>자신의 World 를 계산하고 트랙 영역·손잡이 폭·값 글자 영역을 정한다.</summary>
        public override void Arrange(Rect parentWorld)
        {
            base.Arrange(parentWorld);

            Rect w = World;
            float areaW = w.W;

            if (_showValue)
            {
                float valueW = w.W * VALUE_WIDTH_RATIO;
                float gap = w.W * VALUE_GAP_RATIO;
                areaW = w.W - valueW - gap;
                if (areaW < 0f) areaW = 0f;

                _valueLabel.Arrange(new Rect(w.X + w.W - valueW, w.Y, valueW, w.H));
            }

            _trackArea = new Rect(w.X, w.Y, areaW, w.H);

            // 손잡이: 높이의 THUMB_HEIGHT_RATIO, 폭은 화면 픽셀 기준으로 높이의 THUMB_ASPECT 배
            float thumbH = w.H * THUMB_HEIGHT_RATIO;
            _thumbW = thumbH * THUMB_ASPECT / UiScreen.Aspect;
            if (_thumbW > areaW) _thumbW = areaW;
        }

        /// <summary>트랙 → 채움 → 손잡이 → 값 글자 순으로 그린다.</summary>
        public override void Render()
        {
            if (!IsVisible) return;

            Rect world = World;
            if (world.W <= 0f || world.H <= 0f) return;

            Rect area = _trackArea;
            if (area.W <= 0f) return;

            UiControlState state = State;
            if (_dragging) state |= UiControlState.Pressed;   // 밖으로 나가도 드래그 중에는 눌린 색

            UiStyle style = _style;
            RectRenderer rr = RectRenderer.Shared;

            // 트랙
            float trackH = world.H * TRACK_HEIGHT_RATIO;
            Rect track = new Rect(area.X, area.Y + (area.H - trackH) * 0.5f, area.W, trackH);
            rr.Draw(track, style.BackColors.Get(state));
            if (style.BorderThickness > 0f)
                rr.DrawOutline(track, style.BorderColors.Get(state), style.BorderThickness);

            // 손잡이 중심 X
            float range = area.W - _thumbW;
            float centerX = area.X + _thumbW * 0.5f + Ratio * (range > 0f ? range : 0f);

            // 채움 (트랙 왼쪽 ~ 손잡이 중심)
            float fillW = centerX - track.X;
            if (fillW > 0f)
                rr.Draw(new Rect(track.X, track.Y, fillW, track.H), style.AccentColors.Get(state));

            // 손잡이
            float thumbH = world.H * THUMB_HEIGHT_RATIO;
            Rect thumb = new Rect(centerX - _thumbW * 0.5f, area.Y + (area.H - thumbH) * 0.5f, _thumbW, thumbH);
            rr.Draw(thumb, style.AccentColors.Get(state));
            if (style.BorderThickness > 0f)
                rr.DrawOutline(thumb, style.BorderColors.Get(state), style.BorderThickness);

            // 값 글자
            if (_showValue)
            {
                if (_textDirty)
                    UpdateValueText();

                SyncValueFontSize();
                _valueLabel.Color = style.TextColors.Get(state);
                _valueLabel.Render();
            }
        }

        /// <summary>왼쪽 버튼: 드래그를 시작하고 누른 위치로 값을 옮긴다.</summary>
        public override void OnMouseDown(UiMouseButton button, float x, float y)
        {
            if ((button & UiMouseButton.Left) == UiMouseButton.None) return;
            if (!IsEffectivelyEnabled) return;

            _dragging = true;
            SetValueByUser(XToValue(x));
        }

        /// <summary>드래그 중이면 마우스 X 로 값을 갱신한다(컨트롤 밖에 있어도).</summary>
        public override void OnMouseMove(float x, float y)
        {
            if (!_dragging) return;

            SetValueByUser(XToValue(x));
        }

        /// <summary>왼쪽 버튼을 떼면 드래그를 끝낸다(밖에서 떼도, 입력이 취소돼도 호출된다).</summary>
        public override void OnMouseUp(UiMouseButton button, float x, float y)
        {
            if ((button & UiMouseButton.Left) != UiMouseButton.None)
                _dragging = false;
        }

        /// <summary>휠 한 칸 = step (step=0 이면 범위의 1/WHEEL_STEPS). 위로 굴리면 증가. 처리했으면 true.</summary>
        public override bool OnMouseWheel(int notches)
        {
            float range = _max - _min;
            if (range <= 0f) return false;

            float unit = _step > 0f ? _step : range / WHEEL_STEPS;
            SetValueByUser(_value + notches * unit);
            return true;
        }

        public override void Dispose()
        {
            ValueChanged = null;
            _valueLabel.Dispose();
        }

        // ── 비공개함수 ──

        /// <summary>화면 X(0~1) → 값. 손잡이 중심이 움직이는 구간으로 환산하고 min~max 로 제한한다(step 정렬은 Snap).</summary>
        private float XToValue(float x)
        {
            float range = _trackArea.W - _thumbW;
            if (range <= 0f) return _min;

            float r = (x - _trackArea.X - _thumbW * 0.5f) / range;
            if (r < 0f) r = 0f;
            else if (r > 1f) r = 1f;

            return _min + r * (_max - _min);
        }

        /// <summary>min~max 로 제한하고 step 이 있으면 min 기준 격자에 맞춘다.</summary>
        private float Snap(float v)
        {
            if (_step > 0f)
                v = _min + (float)Math.Floor((v - _min) / _step + 0.5f) * _step;

            if (v < _min) v = _min;
            else if (v > _max) v = _max;
            return v;
        }

        /// <summary>범위나 step 이 바뀐 뒤 현재 값을 다시 맞춘다(이벤트 없음).</summary>
        private void ResnapValue()
        {
            float v = Snap(_value);
            if (v == _value) return;
            _value = v;
            _textDirty = true;
        }

        /// <summary>사용자 조작으로 값을 바꾼다. 실제로 바뀌었을 때만 changedFrame 기록 + ValueChanged 발생.</summary>
        private void SetValueByUser(float v)
        {
            v = Snap(v);
            if (v == _value) return;

            _value = v;
            _textDirty = true;
            _changedFrame = UiRoot.CurrentFrame;

            Action<Slider> handler = ValueChanged;
            if (handler != null)
                handler(this);
        }

        /// <summary>값을 버퍼에 포맷해 라벨에 넣는다(할당 없음).</summary>
        private void UpdateValueText()
        {
            int length = UiFormat.WriteFloat(_valueBuffer, 0, _value, _decimals);
            _valueLabel.SetText(_valueBuffer, length);
            _textDirty = false;
        }

        /// <summary>스타일의 TextHeightRatio 가 바뀌었으면 값 라벨 FontSize 를 다시 계산한다.</summary>
        private void SyncValueFontSize()
        {
            float ratio = _style.TextHeightRatio;
            if (ratio == _appliedTextRatio) return;

            _appliedTextRatio = ratio;
            _valueLabel.FontSize = ratio > 0f ? (float)(ratio / TextMeshCreator.LINE_HEIGHT) : 0f;
        }
    }
}