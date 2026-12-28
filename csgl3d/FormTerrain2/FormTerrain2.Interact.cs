using System.Windows.Forms;
using UiText2;

namespace csgl3d
{
    // 왼쪽 클릭. 고른 도구와 앞에 있는 것을 보고 할 일을 하나 정한다 (GetLeftClickAction)
    // 1. 부재, 도면, 터, 논밭, 절벽, 다리, 나무를 골라 미리보기가 보이면 = 놓기. 문 옆에 벽을 세울 때 문이 열리지 않게 가장 먼저 본다
    // 2. 문 앞에서 문을 보고 있으면 = 여닫기 (FormTerrain2.Door.cs)
    // 3. 곡괭이를 골랐으면 = 땅 파기, 던질 것을 골랐으면 = 던지기
    // 4. 고른 것이 없고 앞에도 아무것도 없으면 = 아무것도 하지 않는다. 켰을 때와 Esc 를 눌렀을 때 고른 것이 없다
    // 앞에 있는 것을 다루는 일을 더할 때: LeftClickAction 에 하나를 더하고, GetLeftClickAction 의 문 다음과 HandleLeftMouseDown 에 넣는다
    public partial class FormTerrain2
    {
        // ── 열거형 ───────────────────────────────────────────────────

        /// <summary>왼쪽 클릭이 할 일</summary>
        private enum LeftClickAction
        {
            None,       // 할 것이 없음
            Place,      // 부재, 도면, 터, 논밭, 절벽, 다리, 나무 놓기
            Door,       // 앞에 있는 문 여닫기
            Dig,        // 땅 파기 (누르고 있으면 반복)
            Throw       // 물체 던지기
        }

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>
        /// 왼쪽 마우스를 눌렀으면 지금 할 일을 하고 true. 폼의 MouseDown 에서 부른다.
        /// 땅 파기는 누르고 있으면 반복하고, 나머지는 한 번 누를 때 한 번 한다.
        /// </summary>
        private bool HandleLeftMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || _uiHotbar == null) return false;

            CloseSubBar();   // 고르지 않고 쓰면 칸에 들어 있던 아이템을 쓴다
            switch (GetLeftClickAction())
            {
                case LeftClickAction.Place:
                    RequestPlaceStructure();
                    break;
                case LeftClickAction.Door:
                    _doorToggleRequested = true;
                    break;
                case LeftClickAction.Dig:
                    HandleActorMouseDown(e);
                    break;
                case LeftClickAction.Throw:
                    RequestThrow(THROW_KEYS[GetSelectedItem() - ITEM_THROW]);
                    break;
                default:
                    _hudGroup.SetText("culled", "고른 것이 없음 (숫자 1 ~ 0 = 고르기)");
                    break;
            }
            return true;
        }

        /// <summary>지금 왼쪽 클릭이 할 일을 정한다. 칸 번호가 아니라 칸 안의 아이템으로 정하므로 칸을 옮겨도 따라간다.</summary>
        private LeftClickAction GetLeftClickAction()
        {
            int itemId = GetSelectedItem();
            if (GetPieceKind(itemId) != null || itemId == ITEM_BLUEPRINT || itemId == ITEM_PAD || IsFarmSelected()
                || GetSelectedCragKind().HasValue || GetSelectedBridgeKind().HasValue || GetSelectedTreeSpecies() >= 0) return LeftClickAction.Place;
            if (_nearDoor.IsFound) return LeftClickAction.Door;
            if (itemId == ITEM_PICKAXE) return LeftClickAction.Dig;
            return itemId >= ITEM_THROW && itemId < ITEM_THROW + THROW_KEYS.Length ? LeftClickAction.Throw : LeftClickAction.None;
        }

        /// <summary>핫바에서 고른 칸의 아이템 번호. 고른 칸이 없거나 빈 칸이면 0.</summary>
        private int GetSelectedItem()
        {
            ItemSlot slot = _uiHotbar?.GetSlot(_uiHotbar.SelectedIndex);
            return slot?.ItemId ?? 0;
        }
    }
}