using OpenGL;
using System;

namespace UiText2
{
    /// <summary>
    /// 칸을 여러 줄로 늘어놓고 위에 제목을 쓰는 판. 핫바 위에 펼쳐 한 묶음의 아이템을 모두 보인다.
    /// 화면 전체를 덮는 투명 패널이라 칸이 아닌 곳은 클릭이 게임으로 통과한다. 칸의 그림, 이름, 누르는 키는 ItemSlot 이 그린다.
    /// 첫 칸이 왼쪽 위이고, 칸 수에 맞춰 줄 수가 정해진다. 아래쪽 끝의 높이(Bottom)는 그대로 있다.
    /// 사용자가 칸을 고르면(클릭, SelectByKey) SlotActivated 가 발생한다. SelectedIndex 를 대입하면 이벤트 없이 값만 바뀐다.
    /// </summary>
    public class SlotGrid : Panel
    {
        // ── 상수 ──
        public const int COLUMNS = 10;               // 한 줄의 칸 수
        private const float SLOT_HEIGHT = 0.112f;    // 칸 한 개의 높이 (화면 높이 대비)
        private const float SLOT_WIDTH = 0.108f;     // 칸 한 개의 폭 (화면 높이 대비. 가로는 Aspect 로 보정한다)
        private const float SLOT_GAP = 0.005f;       // 칸 사이의 간격 (화면 높이 대비)
        private const float TITLE_HEIGHT = 0.034f;   // 제목 줄의 높이 (화면 높이 대비)
        private const float PADDING = 0.010f;        // 판의 가장자리와 칸 사이의 간격 (화면 높이 대비)
        private const int TITLE_MAX_CHARS = 100;     // 제목의 최대 글자 수
        private static readonly Vertex4f BACK_COLOR = new Vertex4f(0.05f, 0.06f, 0.09f, 0.72f);     // 판의 색

        // ── 멤버변수 ──
        private readonly ItemSlot[] _slots;          // 칸들 (생성 후 개수 고정)
        private readonly TextControl _title;         // 제목
        private int _selectedIndex = -1;             // 선택된 칸 (-1 = 없음)
        private int _visibleCount;                   // 앞에서부터 보이는 칸 수

        // ── 속성 ──

        /// <summary>칸의 개수</summary>
        public int SlotCount
        {
            get { return _slots.Length; }
        }

        /// <summary>앞에서부터 보이는 칸 수 (1 ~ SlotCount). 줄 수가 이것으로 정해진다</summary>
        public int VisibleCount
        {
            get { return _visibleCount; }
            set
            {
                _visibleCount = Math.Max(1, Math.Min(value, _slots.Length));
                for (int i = 0; i < _slots.Length; i++)
                    _slots[i].IsVisible = i < _visibleCount;
            }
        }

        /// <summary>판의 가운데 위치 (화면 0 ~ 1, 기본 0.5). 화면 밖으로 나가지 않게 안쪽으로 밀린다</summary>
        public float CenterX { get; set; } = 0.5f;

        /// <summary>판의 아래쪽 끝을 화면 아래에서 띄우는 높이 (화면 높이 대비)</summary>
        public float Bottom { get; set; }

        /// <summary>제목</summary>
        public string Title
        {
            get { return _title.Value; }
            set
            {
                string v = value ?? string.Empty;
                _title.SetText(v.Length > TITLE_MAX_CHARS ? v.Substring(0, TITLE_MAX_CHARS) : v);
            }
        }

        /// <summary>선택된 칸. 코드에서 대입하면 이벤트 없이 값만 바뀐다. -1 이면 선택 없음. 범위 밖 값은 무시한다</summary>
        public int SelectedIndex
        {
            get { return _selectedIndex; }
            set
            {
                if (value < -1 || value >= _slots.Length) return;

                _selectedIndex = value;
                for (int i = 0; i < _slots.Length; i++)
                    _slots[i].IsSelected = i == value;
            }
        }

        // ── 이벤트 ──

        /// <summary>사용자가 칸을 골랐을 때 매번 발생한다 (인자: 이 판, 칸 번호)</summary>
        public event Action<SlotGrid, int> SlotActivated;

        // ── 생성자 ──

        /// <param name="keyLabels">칸마다 누르는 키의 이름. 이 수만큼 칸을 만든다</param>
        public SlotGrid(string name, string[] keyLabels)
            : base(name)
        {
            if (keyLabels == null || keyLabels.Length == 0) throw new ArgumentException("칸이 하나는 있어야 합니다", nameof(keyLabels));

            Bounds = Rect.Full;
            _title = new TextControl(name + "_title", TITLE_MAX_CHARS, (float)(1.0 / TextMeshCreator.LINE_HEIGHT) * 0.75f);
            _title.FontFamily = FontFamilySet.Fallback;
            _title.VAlign = UiVAlign.Middle;
            _title.SetText(string.Empty);
            Add("title", _title);

            Action<int> clicked = OnSlotClicked;
            _slots = new ItemSlot[keyLabels.Length];
            for (int i = 0; i < _slots.Length; i++)
            {
                ItemSlot slot = new ItemSlot(name + "_slot" + i);
                slot.Index = i;
                slot.ClickHandler = clicked;
                slot.KeyLabel = keyLabels[i];
                slot.CanDrag = false;
                slot.CanDrop = false;
                _slots[i] = slot;
                Add("slot" + i, slot);
            }
            _visibleCount = _slots.Length;
        }

        // ── 공개함수 ──

        /// <summary>index 칸 컨트롤을 돌려준다 (범위 밖이면 null)</summary>
        public ItemSlot GetSlot(int index)
        {
            return index < 0 || index >= _slots.Length ? null : _slots[index];
        }

        /// <summary>키로 고른다 (0 = 첫째 칸). 보이지 않는 칸이면 무시한다. 사용자 조작이므로 이벤트가 발생한다</summary>
        public void SelectByKey(int index)
        {
            if (index >= 0 && index < _visibleCount) OnSlotClicked(index);
        }

        /// <summary>판과 칸의 자리를 계산하고 자식을 Arrange 한다</summary>
        public override void Arrange(Rect parentWorld)
        {
            Rect self = ResolveWorld(parentWorld);
            if (self.W > 0f && self.H > 0f)
            {
                Rect box = GetBox();
                float aspect = UiScreen.Aspect;
                _title.Bounds = ToLocal(new Rect(box.X + PADDING / aspect, box.Y + PADDING * 0.5f, box.W - 2f * PADDING / aspect, TITLE_HEIGHT), self);
                for (int i = 0; i < _slots.Length; i++)
                {
                    float x = box.X + (PADDING + i % COLUMNS * (SLOT_WIDTH + SLOT_GAP)) / aspect;
                    float y = box.Y + PADDING * 0.5f + TITLE_HEIGHT + i / COLUMNS * (SLOT_HEIGHT + SLOT_GAP);
                    _slots[i].Bounds = ToLocal(new Rect(x, y, SLOT_WIDTH / aspect, SLOT_HEIGHT), self);
                }
            }
            base.Arrange(parentWorld);
        }

        /// <summary>판의 바탕을 깔고 칸을 그린다</summary>
        public override void Render()
        {
            if (!IsVisible) return;

            RectRenderer.Shared.Draw(GetBox(), BACK_COLOR);
            base.Render();
        }

        public override void Dispose()
        {
            SlotActivated = null;
            base.Dispose();
        }

        // ── 비공개함수 ──

        private void OnSlotClicked(int index)
        {
            SelectedIndex = index;
            Action<SlotGrid, int> handler = SlotActivated;
            if (handler != null)
                handler(this, index);
        }

        /// <summary>판이 차지하는 영역 (화면 0 ~ 1)</summary>
        private Rect GetBox()
        {
            float aspect = UiScreen.Aspect;
            int columns = Math.Min(_visibleCount, COLUMNS), rows = (_visibleCount + COLUMNS - 1) / COLUMNS;
            float width = (columns * (SLOT_WIDTH + SLOT_GAP) - SLOT_GAP + 2f * PADDING) / aspect;
            float height = rows * (SLOT_HEIGHT + SLOT_GAP) - SLOT_GAP + TITLE_HEIGHT + PADDING * 1.5f;
            float x = Math.Max(0f, Math.Min(CenterX - width * 0.5f, 1f - width));
            return new Rect(x, 1f - Bottom - height, width, height);
        }

        // ── 정적함수 ──

        /// <summary>화면 좌표의 영역을 self 기준의 비율로 바꾼다</summary>
        private static Rect ToLocal(Rect screen, Rect self)
        {
            return new Rect((screen.X - self.X) / self.W, (screen.Y - self.Y) / self.H, screen.W / self.W, screen.H / self.H);
        }
    }
}
