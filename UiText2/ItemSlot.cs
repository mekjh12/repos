using OpenGL;
using System;

namespace UiText2
{
    /// <summary>
    /// 핫바의 칸 하나. 배경 → 아이콘(텍스처 또는 색 사각형+글자) → 테두리/선택 테두리 → 쿨다운 막
    /// → 이름(아래) → 수량(우하단) → 단축키 번호(좌상단) 순으로 그린다. 데이터는 받아서 그리기만 한다.
    /// 왼쪽 클릭하면 소속 SlotBar 에 알린다(ClickHandler).
    /// 내용물이 있는 칸은 끌어서 다른 칸에 놓을 수 있다: 빈 칸이면 이동, 차 있으면 맞바꿈.
    /// 놓을 칸은 Root 에서 HitTest 로 찾으므로 다른 핫바·창 안의 칸에도 같은 방식으로 놓인다.
    /// 드래그했다면 버튼을 뗄 때의 클릭("사용")은 무시한다. 마우스를 UI 가 받는 UI 모드에서만 동작한다.
    /// 값 대입은 GL 호출 없이 문자열만 바꾸므로 어느 시점에 불러도 된다.
    /// </summary>
    public class ItemSlot : UiControl
    {
        // ── 상수 ──
        private const float ICON_INSET = 0.12f;             // 아이콘이 칸 가장자리에서 안쪽으로 들어가는 비율
        private const float COUNT_TEXT_RATIO = 0.28f;       // 수량 글자 높이 / 칸 높이
        private const float KEY_TEXT_RATIO = 0.24f;         // 단축키 글자 높이 / 칸 높이
        private const float ICON_TEXT_OF_ICON_RATIO = 0.6f; // 아이콘 대용 글자 높이 / 아이콘 영역 높이
        private const float TEXT_MARGIN = 0.06f;            // 수량·단축키 글자가 칸 가장자리에서 떨어지는 비율
        private const float CAPTION_RATIO = 0.30f;          // 이름이 차지하는 높이 / 칸 높이
        private const float CAPTION_MARGIN = 0.03f;         // 이름과 칸 가장자리 사이의 비율
        private const float SELECT_THICKNESS = 0.004f;      // 선택·드롭 대상 테두리 두께 (화면 높이 대비)
        private const float DRAG_THRESHOLD = 0.008f;        // 드래그가 시작되는 이동 거리 (화면 높이 대비)
        private const int COUNT_MAX_CHARS = 8;              // 수량 글자 최대 길이
        private const int KEY_MAX_CHARS = 4;                // 단축키 글자 최대 길이
        private const int CAPTION_MAX_CHARS = 24;           // 이름 한 줄의 최대 길이
        private const int ICON_MAX_CHARS = 4;               // 아이콘 대용 글자 최대 길이
        private static readonly Vertex4f COOLDOWN_COLOR = new Vertex4f(0f, 0f, 0f, 0.55f);    // 쿨다운 막 색
        private static readonly Vertex4f DRAG_SOURCE_DIM = new Vertex4f(0f, 0f, 0f, 0.5f);    // 끌고 있는 출발 칸을 어둡게 덮는 색

        // ── 멤버변수 ──
        private readonly TextControl _countText;   // 수량 글자 (우하단)
        private readonly TextControl _keyText;     // 단축키 번호 글자 (좌상단)
        private readonly TextControl _iconText;    // 텍스처가 없을 때의 아이콘 대용 글자 (가운데)
        private readonly TextControl[] _captionTexts = new TextControl[3];      // 이름: 한 줄로 쓴 것, 두 줄로 나눈 것의 위와 아래
        private string _caption = string.Empty;    // 이름
        private UiStyle _style;                    // 외형 (null 이 되지 않는다)
        private uint _iconTexture;                 // 아이콘 텍스처 id (0 = 없음)
        private Vertex4f _iconColor;               // 텍스처가 없을 때 칠하는 색
        private int _count;                        // 수량 (1 이하면 표시하지 않는다)
        private float _cooldown;                   // 쿨다운 남은 비율 0~1 (0 = 없음)
        private bool _pressed;                     // 왼쪽 버튼을 누른 채인가 (드래그 시작 판정용)
        private float _pressX;                     // 누른 위치 X (0~1)
        private float _pressY;                     // 누른 위치 Y (0~1)
        private bool _suppressClick;               // 드래그를 했으므로 뗄 때의 클릭을 무시한다
        internal int Index;                        // SlotBar 안에서의 번호 (SlotBar 가 설정)
        internal Action<int> ClickHandler;         // 왼쪽 클릭 알림 (SlotBar 가 설정, 한 번만 만든 델리게이트)

        // ── 속성 ──

        /// <summary>외형. null 을 넣으면 UiStyle.Default.</summary>
        public UiStyle Style
        {
            get { return _style; }
            set { _style = value ?? UiStyle.Default; }
        }

        /// <summary>아이템 종류 번호 (0 = 없음). 의미는 호스트가 정하며 드래그로 칸을 옮겨도 아이콘과 함께 따라간다.</summary>
        public int ItemId { get; set; }

        /// <summary>아이콘 텍스처 id. 0 이면 IconColor + IconLabel 로 대신 그린다.</summary>
        public uint IconTexture
        {
            get { return _iconTexture; }
            set { _iconTexture = value; }
        }

        /// <summary>텍스처가 없을 때 아이콘 자리를 칠하는 색.</summary>
        public Vertex4f IconColor
        {
            get { return _iconColor; }
            set { _iconColor = value; }
        }

        /// <summary>텍스처가 없을 때 아이콘 자리에 쓰는 짧은 글자(1~4자). 아이콘 폭을 넘으면 줄여서 그린다. 같은 값이면 무시한다.</summary>
        public string IconLabel
        {
            get { return _iconText.Value; }
            set
            {
                string v = value ?? string.Empty;
                if (_iconText.Value == v) return;
                _iconText.SetText(v);
            }
        }

        /// <summary>아이콘 아래에 쓰는 이름. 길면 띄어쓰기에서 두 줄로 나누고, 그래도 넘치면 줄여서 그린다. 비우면 아이콘이 칸을 채운다</summary>
        public string Caption
        {
            get { return _caption; }
            set
            {
                string v = value ?? string.Empty;
                if (_caption == v) return;
                _caption = v;

                // 가운데에 가장 가까운 띄어쓰기에서 나눈다
                int split = -1;
                for (int i = 1; i < v.Length - 1; i++)
                    if (v[i] == ' ' && (split < 0 || Math.Abs(i * 2 - v.Length) < Math.Abs(split * 2 - v.Length))) split = i;
                _captionTexts[0].SetText(Cut(v));
                _captionTexts[1].SetText(split < 0 ? string.Empty : Cut(v.Substring(0, split)));
                _captionTexts[2].SetText(split < 0 ? string.Empty : Cut(v.Substring(split + 1)));
            }
        }

        /// <summary>수량. 1 이하면 표시하지 않는다. 값이 바뀔 때만 글자를 다시 만든다.</summary>
        public int Count
        {
            get { return _count; }
            set
            {
                if (_count == value) return;
                _count = value;
                _countText.SetText(value > 1 ? value.ToString() : string.Empty);
            }
        }

        /// <summary>단축키 번호 글자(예: "1"). null 이면 표시하지 않는다. 같은 값이면 무시한다.</summary>
        public string KeyLabel
        {
            get { return _keyText.Value; }
            set
            {
                string v = value ?? string.Empty;
                if (_keyText.Value == v) return;
                _keyText.SetText(v);
            }
        }

        /// <summary>쿨다운 남은 비율 0~1. 칸 위쪽부터 반투명 막이 줄어든다.</summary>
        public float Cooldown
        {
            get { return _cooldown; }
            set { _cooldown = value < 0f ? 0f : (value > 1f ? 1f : value); }
        }

        /// <summary>선택된 칸인가. SlotBar 가 설정한다.</summary>
        public bool IsSelected { get; internal set; }

        /// <summary>슬롯에 아이템이 들어 있는가 (아이콘 텍스처나 IconLabel 이 있으면 true).</summary>
        public bool HasItem
        {
            get { return _iconTexture != 0 || !string.IsNullOrEmpty(_iconText.Value); }
        }

        /// <summary>이 칸의 내용물을 끌어갈 수 있는가. 기본 true.</summary>
        public bool CanDrag { get; set; }

        /// <summary>다른 칸의 내용물을 이 칸에 놓을 수 있는가. 기본 true.</summary>
        public bool CanDrop { get; set; }

        // ── 이벤트 ──

        /// <summary>사용자의 드래그 앤 드롭으로 이 칸의 내용물이 바뀌었을 때 발생한다 (출발 칸과 도착 칸 모두). 코드 대입으로는 발생하지 않는다.</summary>
        public event Action<ItemSlot> ContentChangedByUser;

        // ── 생성자 ──
        public ItemSlot(string name)
            : base(name)
        {
            HitTestVisible = true;
            CanDrag = true;
            CanDrop = true;
            _style = UiStyle.Default;
            _iconColor = new Vertex4f(0.5f, 0.5f, 0.5f, 1f);

            float fullLineFont = (float)(1.0 / TextMeshCreator.LINE_HEIGHT);   // 글자 줄 높이 = 컨트롤 높이

            _countText = new TextControl(name + "_count", COUNT_MAX_CHARS, fullLineFont);
            _countText.HAlign = UiHAlign.Right;
            _countText.VAlign = UiVAlign.Bottom;
            _countText.FontFamily = FontFamilySet.Fallback;
            _countText.SetText(string.Empty);

            _keyText = new TextControl(name + "_key", KEY_MAX_CHARS, fullLineFont);
            _keyText.HAlign = UiHAlign.Left;
            _keyText.VAlign = UiVAlign.Top;
            _keyText.FontFamily = FontFamilySet.Fallback;
            _keyText.SetText(string.Empty);

            _iconText = new TextControl(name + "_icon", ICON_MAX_CHARS, fullLineFont);
            _iconText.HAlign = UiHAlign.Center;
            _iconText.VAlign = UiVAlign.Middle;
            _iconText.FontFamily = FontFamilySet.Fallback;
            _iconText.SetText(string.Empty);

            for (int i = 0; i < _captionTexts.Length; i++)
            {
                _captionTexts[i] = new TextControl(name + "_caption" + i, CAPTION_MAX_CHARS, fullLineFont);
                _captionTexts[i].HAlign = UiHAlign.Center;
                _captionTexts[i].VAlign = UiVAlign.Middle;
                _captionTexts[i].FontFamily = FontFamilySet.Fallback;
                _captionTexts[i].SetText(string.Empty);
            }
        }

        // ── 공개함수 ──

        /// <summary>현재 내용물을 묶음으로 돌려준다.</summary>
        public SlotContent GetContent()
        {
            SlotContent c;
            c.ItemId = ItemId;
            c.IconTexture = _iconTexture;
            c.IconColor = _iconColor;
            c.IconLabel = _iconText.Value;
            c.Caption = _caption;
            c.Count = _count;
            c.Cooldown = _cooldown;
            c.Tooltip = TooltipText;
            return c;
        }

        /// <summary>내용물을 묶음째로 바꾼다. 이벤트는 발생하지 않는다(코드 대입).</summary>
        public void SetContent(SlotContent c)
        {
            ItemId = c.ItemId;
            IconTexture = c.IconTexture;
            IconColor = c.IconColor;
            IconLabel = c.IconLabel;
            Caption = c.Caption;
            Count = c.Count;
            Cooldown = c.Cooldown;
            TooltipText = c.Tooltip;
        }

        /// <summary>자신의 World 를 계산하고 수량·단축키 글자 영역을 정한다. (아이콘 대용 글자는 그릴 때 정한다)</summary>
        public override void Arrange(Rect parentWorld)
        {
            base.Arrange(parentWorld);

            Rect w = World;
            float marginX = w.W * TEXT_MARGIN;
            float marginY = w.H * TEXT_MARGIN;
            float textW = w.W - 2f * marginX;

            // 수량: 우하단
            float textH = Math.Min(w.H, w.W * UiScreen.Aspect);      // 이름이 있는 큰 칸에서도 글자의 크기가 폭을 따른다
            float countH = textH * COUNT_TEXT_RATIO;
            _countText.Arrange(new Rect(w.X + marginX, w.Y + w.H - marginY - countH, textW, countH));

            // 단축키: 좌상단
            float keyH = textH * KEY_TEXT_RATIO;
            _keyText.Arrange(new Rect(w.X + marginX, w.Y + marginY, textW, keyH));
        }

        /// <summary>배경 → 아이콘 → (끌고 있으면 어둡게) → 테두리 → 선택/드롭 테두리 → 쿨다운 → 이름 → 수량 → 단축키 순으로 그린다.</summary>
        public override void Render()
        {
            if (!IsVisible) return;

            Rect world = World;
            if (world.W <= 0f || world.H <= 0f) return;

            UiControlState state = State;
            UiStyle style = _style;
            RectRenderer rr = RectRenderer.Shared;

            // 배경
            rr.Draw(world, style.BackColors.Get(state));

            // 아이콘 (끌고 있는 출발 칸은 어둡게)
            Rect iconRect = GetIconRect(world);
            DrawIcon(iconRect, state, 1f);
            if (UiDrag.Source == this)
                rr.Draw(iconRect, DRAG_SOURCE_DIM);

            // 테두리, 선택 테두리, 지금 놓으면 받게 될 칸의 강조 테두리
            if (style.BorderThickness > 0f)
                rr.DrawOutline(world, style.BorderColors.Get(state), style.BorderThickness);
            if (IsSelected)
                rr.DrawOutline(world, style.AccentColors.Normal, SELECT_THICKNESS);
            if (UiDrag.Target == this)
                rr.DrawOutline(world, style.AccentColors.Hover, SELECT_THICKNESS);

            DrawCooldown(world);
            DrawCaption(world, style.TextColors.Get(state));

            // 수량 (1 이하면 글자가 비어 있다), 단축키
            _countText.Color = style.TextColors.Get(state);
            _countText.Render();
            _keyText.Color = style.TextColors.Get(state);
            _keyText.Render();
        }

        /// <summary>왼쪽 버튼을 누른 위치를 기억한다 (드래그 시작 판정용).</summary>
        public override void OnMouseDown(UiMouseButton button, float x, float y)
        {
            if ((button & UiMouseButton.Left) == UiMouseButton.None) return;

            _suppressClick = false;
            _pressed = IsEffectivelyEnabled && CanDrag;
            _pressX = x;
            _pressY = y;
        }

        /// <summary>누른 채 일정 거리 이상 움직이면 드래그를 시작하고, 이후엔 커서와 놓을 후보 칸을 갱신한다.</summary>
        public override void OnMouseMove(float x, float y)
        {
            if (!_pressed) return;

            if (UiDrag.Source != this)
            {
                float dx = (x - _pressX) * UiScreen.Aspect;   // 가로를 높이 단위로 환산
                float dy = y - _pressY;
                if (dx * dx + dy * dy < DRAG_THRESHOLD * DRAG_THRESHOLD) return;

                if (GetContent().IsEmpty)
                {
                    _pressed = false;   // 빈 칸은 끌 수 없다
                    return;
                }

                UiDrag.Begin(this, x, y);
                _suppressClick = true;
            }

            UiDrag.Move(x, y, FindDropTarget(x, y));
        }

        /// <summary>왼쪽 버튼을 떼면: 드래그 중이었고 놓을 칸이 있으면 내용물을 맞바꾼다.</summary>
        public override void OnMouseUp(UiMouseButton button, float x, float y)
        {
            if ((button & UiMouseButton.Left) == UiMouseButton.None) return;

            bool wasDragging = UiDrag.Source == this;
            _pressed = false;
            if (!wasDragging) return;

            ItemSlot target = FindDropTarget(x, y);
            UiDrag.End();

            if (target != null)
                SwapWith(target);
        }

        /// <summary>왼쪽 버튼 클릭이면 소속 SlotBar 에 알린다. 드래그했다면 무시한다.</summary>
        public override void OnClick(UiMouseButton button)
        {
            if ((button & UiMouseButton.Left) == UiMouseButton.None) return;

            if (_suppressClick)
            {
                _suppressClick = false;
                return;
            }
            if (!IsEffectivelyEnabled) return;

            Action<int> handler = ClickHandler;
            if (handler != null)
                handler(Index);
        }

        public override void Dispose()
        {
            if (UiDrag.Source == this)
                UiDrag.Cancel();

            ClickHandler = null;
            ContentChangedByUser = null;
            _countText.Dispose();
            _keyText.Dispose();
            _iconText.Dispose();
            for (int i = 0; i < _captionTexts.Length; i++) _captionTexts[i].Dispose();
        }

        // ── 비공개함수 ──

        /// <summary>
        /// 아이콘(텍스처, 또는 색 사각형 + 글자)을 iconRect 에 그린다. alpha 는 전체 불투명도.
        /// UiDrag 의 드래그 아이콘도 이 함수로 그린다 (아이콘 대용 글자는 여기서 iconRect 에 맞춰 배치한다).
        /// </summary>
        internal void DrawIcon(Rect iconRect, UiControlState state, float alpha)
        {
            if (_iconTexture != 0)
            {
                ImageRenderer.Shared.Draw(iconRect, _iconTexture, new Vertex4f(1f, 1f, 1f, alpha));
            }
            else if (!string.IsNullOrEmpty(_iconText.Value))
            {
                Vertex4f fill = _iconColor;
                fill.w *= alpha;
                RectRenderer.Shared.Draw(iconRect, fill);

                float textH = iconRect.H * ICON_TEXT_OF_ICON_RATIO;
                float textW = _iconText.MeasureWidth(textH);
                if (textW > iconRect.W) textH *= iconRect.W / textW;   // 여러 글자면 칸 폭에 맞춰 줄인다
                _iconText.Arrange(new Rect(iconRect.X, iconRect.Y + (iconRect.H - textH) * 0.5f, iconRect.W, textH));

                Vertex4f textColor = _style.TextColors.Get(state);
                textColor.w *= alpha;
                _iconText.Color = textColor;
                _iconText.Render();
            }
        }

        /// <summary>드래그 아이콘을 (cx, cy) 를 가운데로 해서 그린다. 크기는 이 칸의 아이콘과 같다. UiDrag.Render 가 부른다.</summary>
        internal void DrawGhost(float cx, float cy, float alpha)
        {
            Rect w = World;
            if (w.W <= 0f || w.H <= 0f) return;

            Rect slotRect = new Rect(cx - w.W * 0.5f, cy - w.H * 0.5f, w.W, w.H);
            DrawIcon(GetIconRect(slotRect), default(UiControlState), alpha);
        }

        /// <summary>아이콘의 자리. 이름이 있으면 그 위의 가운데에 놓인 정사각형이다</summary>
        private Rect GetIconRect(Rect box)
        {
            if (_caption.Length == 0) return Inset(box, ICON_INSET);

            float height = box.H * (1f - CAPTION_RATIO - CAPTION_MARGIN);
            float width = height / UiScreen.Aspect;
            if (width > box.W)
            {
                width = box.W;
                height = width * UiScreen.Aspect;
            }
            return new Rect(box.X + (box.W - width) * 0.5f, box.Y + box.H * CAPTION_MARGIN, width, height);
        }

        /// <summary>아이콘 아래에 이름을 쓴다. 한 줄에 들어가지 않으면 띄어쓰기에서 나눈 두 줄, 나눌 곳이 없으면 줄인 한 줄이다</summary>
        private void DrawCaption(Rect box, Vertex4f color)
        {
            const float ONE_LINE = 0.85f;       // 한 줄일 때 글자의 높이 (이름 자리의 높이에 대한 비율)
            if (_caption.Length == 0) return;

            float margin = box.W * CAPTION_MARGIN;
            Rect area = new Rect(box.X + margin, box.Y + box.H * (1f - CAPTION_RATIO), box.W - margin * 2f, box.H * (CAPTION_RATIO - CAPTION_MARGIN));
            float oneHeight = Math.Min(area.H * ONE_LINE, area.W * UiScreen.Aspect * 0.26f);
            bool isOneLine = string.IsNullOrEmpty(_captionTexts[2].Value) || _captionTexts[0].MeasureWidth(oneHeight) <= area.W;
            if (isOneLine) DrawCaptionLine(_captionTexts[0], area, oneHeight, color);
            else
            {
                float half = area.H * 0.5f;
                DrawCaptionLine(_captionTexts[1], new Rect(area.X, area.Y, area.W, half), half, color);
                DrawCaptionLine(_captionTexts[2], new Rect(area.X, area.Y + half, area.W, half), half, color);
            }
        }

        /// <summary>이름 한 줄. 폭을 넘으면 줄인다</summary>
        private static void DrawCaptionLine(TextControl text, Rect line, float height, Vertex4f color)
        {
            float width = text.MeasureWidth(height);
            if (width > line.W) height *= line.W / width;
            text.Arrange(new Rect(line.X, line.Y + (line.H - height) * 0.5f, line.W, height));
            text.Color = color;
            text.Render();
        }

        /// <summary>쿨다운 막을 그린다 (칸 위쪽에서 Cooldown 비율만큼).</summary>
        private void DrawCooldown(Rect box)
        {
            if (_cooldown <= 0f) return;

            RectRenderer.Shared.Draw(new Rect(box.X, box.Y, box.W, box.H * _cooldown), COOLDOWN_COLOR);
        }

        /// <summary>화면 (x, y) 에 놓을 수 있는 칸을 찾는다. 부모 끝(Root)에서 HitTest 하므로 다른 핫바·창 안의 칸도 찾는다. 없으면 null.</summary>
        private ItemSlot FindDropTarget(float x, float y)
        {
            UiControl top = this;
            while (top.Parent != null)
                top = top.Parent;

            ItemSlot slot = top.HitTest(x, y) as ItemSlot;
            if (slot == null || slot == this) return null;
            if (!slot.CanDrop || !slot.IsEffectivelyEnabled) return null;
            return slot;
        }

        /// <summary>other 와 내용물을 맞바꾸고 두 칸 모두 ContentChangedByUser 를 발생시킨다 (빈 칸이면 결과적으로 이동).</summary>
        private void SwapWith(ItemSlot other)
        {
            SlotContent mine = GetContent();
            SlotContent theirs = other.GetContent();

            SetContent(theirs);
            other.SetContent(mine);

            Action<ItemSlot> handler = ContentChangedByUser;
            if (handler != null)
                handler(this);

            handler = other.ContentChangedByUser;
            if (handler != null)
                handler(other);
        }

        // ── 정적함수 ──

        /// <summary>한 줄에 쓸 수 있는 길이로 자른다</summary>
        private static string Cut(string text)
        {
            return text.Length > CAPTION_MAX_CHARS ? text.Substring(0, CAPTION_MAX_CHARS) : text;
        }

        /// <summary>사각형을 가장자리에서 ratio(0~0.5) 만큼 안쪽으로 줄인다. (비율은 각 변 길이 기준)</summary>
        private static Rect Inset(Rect r, float ratio)
        {
            return new Rect(
                r.X + r.W * ratio,
                r.Y + r.H * ratio,
                r.W * (1f - 2f * ratio),
                r.H * (1f - 2f * ratio));
        }
    }
}