using System;
using System.Collections.Generic;

namespace UiText2
{
    /// <summary>
    /// RadioButton 묶음. 하나만 선택되도록 관리한다(화면에 그려지지 않는다, 컨트롤이 아니다).
    /// 선택 상태는 각 RadioButton 의 IsChecked 가 가지며, 선택 번호는 거기서 읽는다.
    /// RadioButton 자체를 패널에 붙이는 것은 호출자(Panel.AddRadioButton)의 일이다.
    /// </summary>
    public class RadioGroup
    {
        // ── 멤버변수 ──
        private readonly List<RadioButton> _items = new List<RadioButton>(); // 소속 버튼들 (추가 순서 = 번호)

        // ── 속성 ──

        /// <summary>선택된 번호(없으면 -1). 코드에서 대입하면 이벤트 없이 바뀐다.</summary>
        public int SelectedIndex
        {
            get
            {
                for (int i = 0; i < _items.Count; i++)
                    if (_items[i].IsChecked) return i;
                return -1;
            }
            set
            {
                for (int i = 0; i < _items.Count; i++)
                    _items[i].SetCheckedSilent(i == value);
            }
        }

        /// <summary>선택된 버튼(없으면 null).</summary>
        public RadioButton Selected
        {
            get { return GetItem(SelectedIndex); }
        }

        /// <summary>소속 버튼 수.</summary>
        public int Count
        {
            get { return _items.Count; }
        }

        // ── 이벤트 ──

        /// <summary>사용자 조작으로 선택이 바뀌었을 때만 발생한다. 인자: 그룹, 새 번호.</summary>
        public event Action<RadioGroup, int> Changed;

        // ── 공개함수 ──

        /// <summary>버튼을 그룹에 넣는다. 다른 그룹에 있었다면 거기서 뺀다. 이미 켜진 버튼이면 나머지를 이벤트 없이 끈다.</summary>
        public void Add(RadioButton item)
        {
            if (item == null) throw new ArgumentNullException("item");
            if (item.Group == this) return;

            if (item.Group != null)
                item.Group.Remove(item);

            _items.Add(item);
            item.Group = this;

            if (item.IsChecked)
                SelectSilent(item);
        }

        /// <summary>버튼을 그룹에서 뺀다(선택 상태는 그대로).</summary>
        public void Remove(RadioButton item)
        {
            if (item == null) return;
            if (_items.Remove(item))
                item.Group = null;
        }

        /// <summary>번호로 버튼을 얻는다. 범위 밖이면 null.</summary>
        public RadioButton GetItem(int index)
        {
            if (index < 0 || index >= _items.Count) return null;
            return _items[index];
        }

        // ── 내부함수 ──

        /// <summary>RadioButton 이 사용자 클릭으로 선택을 요청했을 때: 나머지를 끄고 item 을 켜며 이벤트를 발생시킨다.</summary>
        internal void SelectByUser(RadioButton item)
        {
            int index = _items.IndexOf(item);
            if (index < 0 || item.IsChecked) return;

            for (int i = 0; i < _items.Count; i++)
                if (_items[i] != item)
                    _items[i].SetCheckedSilent(false);

            item.SetCheckedByUser(true);   // 버튼의 Changed 먼저

            Action<RadioGroup, int> handler = Changed;
            if (handler != null)
                handler(this, index);
        }

        /// <summary>item 만 켜고 나머지를 이벤트 없이 끈다(코드 대입 경로).</summary>
        internal void SelectSilent(RadioButton item)
        {
            for (int i = 0; i < _items.Count; i++)
                _items[i].SetCheckedSilent(_items[i] == item);
        }
    }
}