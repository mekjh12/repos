using OpenGL;
using System;

namespace UiText2
{
    /// <summary>
    /// 화면 하단 가운데에 슬롯 N개(최대 10)를 한 줄로 늘어놓는 핫바. 화면 전체를 덮는 투명 패널이라 슬롯이 아닌 곳은 클릭이 게임으로 통과한다.
    /// 슬롯은 정사각형(폭 = 높이 / UiScreen.Aspect)이고 전체가 가운데 정렬된다.
    /// 번호 키 선택은 호스트가 SelectByKey 로 넘긴다.
    /// 위치(CenterX, Bottom)와 보이는 칸 수(VisibleCount)를 바꿔, 다른 핫바 위에 펼치는 세부 줄로도 쓴다.
    /// 사용자 조작(슬롯 클릭, SelectByKey)이면 SlotActivated 가 매번 발생하고, 선택 칸이 바뀐 경우에만 SelectionChanged 도 발생한다.
    /// 코드에서 SelectedIndex 를 대입하면 이벤트 없이 값만 바뀐다(게임 상태와 UI 를 맞추는 용도).
    /// </summary>
    public class SlotBar : Panel
    {
        // ── 상수 ──
        public const int MAX_SLOTS = 16;             // 슬롯 최대 개수 (키 글자는 10칸까지 1~9, 0. 그 뒤는 쓰는 쪽에서 정한다)
        public const float SLOT_HEIGHT = 0.085f;     // 슬롯 한 칸 높이 (화면 높이 대비)
        private const float SLOT_GAP = 0.004f;       // 슬롯 사이 간격 (화면 높이 대비, 폭 방향은 Aspect 로 보정)
        public const float BOTTOM_MARGIN = 0.012f;   // 화면 아래쪽 여백 (화면 높이 대비)

        // ── 멤버변수 ──
        private readonly ItemSlot[] _slots;          // 슬롯들 (생성 후 개수 고정)
        private readonly Action<int> _slotClicked;   // 슬롯 클릭 처리 (한 번만 만든 델리게이트)
        private UiStyle _slotStyle;                  // 모든 슬롯에 적용한 외형 (null 이 되지 않는다)
        private int _selectedIndex;                  // 선택된 칸 (-1 = 없음)
        private int _visibleCount;                   // 앞에서부터 보이는 칸 수
        private int _changedFrame = -1;              // 사용자 조작으로 선택이 바뀐 마지막 UiRoot.CurrentFrame

        // ── 속성 ──

        /// <summary>슬롯 개수.</summary>
        public int SlotCount
        {
            get { return _slots.Length; }
        }

        /// <summary>앞에서부터 보이는 칸 수 (1~SlotCount, 기본 SlotCount). 나머지 칸은 숨고 번호 키로도 고를 수 없다.</summary>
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

        /// <summary>줄의 가운데 위치 (화면 0~1, 기본 0.5). 화면 밖으로 나가지 않게 안쪽으로 밀린다.</summary>
        public float CenterX { get; set; } = 0.5f;

        /// <summary>화면 아래쪽에서 띄우는 높이 (화면 높이 대비, 기본 BOTTOM_MARGIN).</summary>
        public float Bottom { get; set; } = BOTTOM_MARGIN;

        /// <summary>선택된 칸. 코드에서 대입하면 이벤트 없이 값만 바뀐다. -1 이면 선택 없음. 범위 밖 값은 무시한다.</summary>
        public int SelectedIndex
        {
            get { return _selectedIndex; }
            set { ApplySelection(value, false); }
        }

        /// <summary>이번 프레임에 사용자가 선택을 바꿨는가.</summary>
        public bool WasChanged
        {
            get { return _changedFrame == UiRoot.CurrentFrame; }
        }

        /// <summary>슬롯 외형. null 을 넣으면 UiStyle.Default. 모든 슬롯에 적용한다.</summary>
        public UiStyle SlotStyle
        {
            get { return _slotStyle; }
            set
            {
                _slotStyle = value ?? UiStyle.Default;
                for (int i = 0; i < _slots.Length; i++)
                    _slots[i].Style = _slotStyle;
            }
        }

        // ── 이벤트 ──

        /// <summary>사용자 조작으로 선택 칸이 바뀌었을 때만 발생한다 (인자: 이 핫바, 새 인덱스).</summary>
        public event Action<SlotBar, int> SelectionChanged;

        /// <summary>사용자가 칸을 골랐을 때 매번 발생한다 (같은 칸을 다시 눌러도). "사용" 동작을 연결하는 용도.</summary>
        public event Action<SlotBar, int> SlotActivated;

        // ── 생성자 ──

        /// <param name="slotCount">슬롯 개수 (1~MAX_SLOTS, 기본 9: 1~9 번호 키)</param>
        public SlotBar(string name, int slotCount = 9)
            : base(name)
        {
            if (slotCount < 1) slotCount = 1;
            if (slotCount > MAX_SLOTS) slotCount = MAX_SLOTS;

            Bounds = Rect.Full;   // 화면 전체 (배경 투명 → 슬롯 밖은 클릭 통과)
            _slotStyle = UiStyle.Default;
            _slotClicked = OnSlotClicked;
            _selectedIndex = 0;

            _slots = new ItemSlot[slotCount];
            for (int i = 0; i < slotCount; i++)
            {
                ItemSlot slot = new ItemSlot(name + "_slot" + i);
                slot.Index = i;
                slot.ClickHandler = _slotClicked;
                slot.KeyLabel = i == 9 ? "0" : (i + 1).ToString();
                slot.IsSelected = i == 0;
                _slots[i] = slot;
                Add("slot" + i, slot);
            }
            _visibleCount = slotCount;
        }

        // ── 공개함수 ──

        /// <summary>index 칸의 표시 내용을 한 번에 정한다 (아이콘 텍스처 없이 색+글자 버전).</summary>
        public void SetSlot(int index, string iconLabel, Vertex4f iconColor, int count = 1, string tooltip = null, int itemId = 0)
        {
            ItemSlot slot = GetSlot(index);
            if (slot == null) return;

            slot.ItemId = itemId;
            slot.IconTexture = 0;
            slot.IconColor = iconColor;
            slot.IconLabel = iconLabel;
            slot.Count = count;
            slot.Cooldown = 0f;
            slot.TooltipText = tooltip;
        }

        /// <summary>index 칸의 표시 내용을 정한다 (아이콘 텍스처 버전).</summary>
        public void SetSlotTexture(int index, uint iconTexture, int count = 1, string tooltip = null, int itemId = 0)
        {
            ItemSlot slot = GetSlot(index);
            if (slot == null) return;

            slot.ItemId = itemId;
            slot.IconTexture = iconTexture;
            slot.IconLabel = string.Empty;
            slot.Count = count;
            slot.Cooldown = 0f;
            slot.TooltipText = tooltip;
        }

        /// <summary>index 칸을 비운다.</summary>
        public void ClearSlot(int index)
        {
            ItemSlot slot = GetSlot(index);
            if (slot == null) return;

            slot.ItemId = 0;
            slot.IconTexture = 0;
            slot.IconLabel = string.Empty;
            slot.Count = 0;
            slot.Cooldown = 0f;
            slot.TooltipText = null;
        }

        /// <summary>index 칸의 수량과 쿨다운만 갱신한다 (매 프레임 불러도 값이 같으면 글자를 다시 만들지 않는다).</summary>
        public void UpdateSlot(int index, int count, float cooldown)
        {
            ItemSlot slot = GetSlot(index);
            if (slot == null) return;

            slot.Count = count;
            slot.Cooldown = cooldown;
        }

        /// <summary>번호 키로 선택한다 (0 = 첫째 칸). 범위 밖이면 무시. 사용자 조작이므로 이벤트가 발생한다.</summary>
        public void SelectByKey(int index)
        {
            if (index < 0 || index >= _visibleCount) return;

            ApplySelection(index, true);
        }

        /// <summary>index 칸 컨트롤을 돌려준다 (범위 밖이면 null).</summary>
        public ItemSlot GetSlot(int index)
        {
            if (index < 0 || index >= _slots.Length) return null;
            return _slots[index];
        }

        /// <summary>index 칸의 가운데 위치 (화면 0~1). 다른 줄을 이 칸 위에 맞출 때 쓴다.</summary>
        public float GetSlotCenterX(int index)
        {
            float slotW = SLOT_HEIGHT / UiScreen.Aspect;
            return GetLeft() + index * (slotW + SLOT_GAP / UiScreen.Aspect) + slotW * 0.5f;
        }

        /// <summary>화면 하단 가운데에 맞춰 슬롯 위치를 계산하고 자식을 Arrange 한다.</summary>
        public override void Arrange(Rect parentWorld)
        {
            Rect self = ResolveWorld(parentWorld);
            if (self.W > 0f && self.H > 0f)
            {
                for (int i = 0; i < _slots.Length; i++)
                    _slots[i].Bounds = SlotBounds(i, self);
            }

            base.Arrange(parentWorld);
        }

        public override void Dispose()
        {
            SelectionChanged = null;
            SlotActivated = null;
            base.Dispose();
        }

        // ── 비공개함수 ──

        /// <summary>슬롯이 클릭되었을 때: 그 칸을 선택하고 이벤트를 낸다.</summary>
        private void OnSlotClicked(int index)
        {
            ApplySelection(index, true);
        }

        /// <summary>선택을 바꾸고 슬롯들의 IsSelected 를 맞춘다. byUser 면 changedFrame 기록 + 이벤트 발생.</summary>
        private void ApplySelection(int index, bool byUser)
        {
            if (index < -1 || index >= _slots.Length) return;

            bool changed = index != _selectedIndex;
            if (changed)
            {
                _selectedIndex = index;
                for (int i = 0; i < _slots.Length; i++)
                    _slots[i].IsSelected = i == index;
            }

            if (!byUser) return;

            if (changed)
            {
                _changedFrame = UiRoot.CurrentFrame;

                Action<SlotBar, int> changedHandler = SelectionChanged;
                if (changedHandler != null)
                    changedHandler(this, index);
            }

            Action<SlotBar, int> activatedHandler = SlotActivated;
            if (activatedHandler != null)
                activatedHandler(this, index);
        }

        /// <summary>첫 칸의 왼쪽 위치 (화면 0~1).</summary>
        private float GetLeft()
        {
            float total = (_visibleCount * SLOT_HEIGHT + (_visibleCount - 1) * SLOT_GAP) / UiScreen.Aspect;
            float margin = SLOT_GAP / UiScreen.Aspect;
            return Math.Max(margin, Math.Min(CenterX - total * 0.5f, 1f - margin - total));
        }

        /// <summary>슬롯 하나의 Bounds 를 계산한다 (self 기준 0~1, 화면에서 정사각형이 되도록 Aspect 로 보정).</summary>
        private Rect SlotBounds(int index, Rect self)
        {
            float slotH = SLOT_HEIGHT;
            float slotW = SLOT_HEIGHT / UiScreen.Aspect;
            float gapX = SLOT_GAP / UiScreen.Aspect;

            // 화면(0~1) 좌표
            float screenX = GetLeft() + index * (slotW + gapX);
            float screenY = 1f - Bottom - slotH;

            // self 기준 비율로 변환
            return new Rect(
                (screenX - self.X) / self.W,
                (screenY - self.Y) / self.H,
                slotW / self.W,
                slotH / self.H);
        }
    }
}