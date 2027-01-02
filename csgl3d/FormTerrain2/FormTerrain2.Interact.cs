using Common.Abstractions;
using OpenGL;
using System.Windows.Forms;
using UiText2;

namespace csgl3d
{
    // 앞에 있는 것 다루기(왼쪽 클릭, Enter)와 고른 도구 쓰기(왼쪽 클릭)
    // Enter = 앞에 있는 문 여닫기, 말의 고삐 잡기와 놓기, 배에 오르기와 노 잡기. 부재를 놓는 중에도 된다
    // 왼쪽 클릭은 고른 도구와 앞에 있는 것을 보고 할 일을 하나 정한다 (GetLeftClickAction)
    // 1. 부재, 도면, 터, 논밭, 절벽, 다리, 나무를 골라 미리보기가 보이면 = 놓기. 문 옆에 벽을 세울 때 문이 열리지 않게 가장 먼저 본다
    // 2. 문 앞에서 문을 보고 있으면 = 여닫기 (FormTerrain2.Door.cs)
    // 3. 말 곁에서 말을 보고 있으면 = 고삐 잡기 (FormTerrain2.Halter.cs). 배 곁이면 오르기, 배의 뒤쪽이면 노 잡기 (FormTerrain2.BoatRide.cs)
    // 4. 곡괭이를 골랐으면 = 땅 파기, 던질 것을 골랐으면 = 던지기
    // 5. 고른 것이 없고 말을 끌고 있으면 = 고삐 놓기
    // 6. 고른 것이 없고 앞에도 아무것도 없으면 = 아무것도 하지 않는다. 켰을 때와 Esc 를 눌렀을 때 고른 것이 없다
    // 앞에 있는 것을 다루는 일을 더할 때: LeftClickAction 에 하나를 더하고, GetLeftClickAction, HandleLeftMouseDown, UpdateInteract 에 넣는다
    public partial class FormTerrain2
    {
        // ── 열거형 ───────────────────────────────────────────────────

        /// <summary>왼쪽 클릭이 할 일</summary>
        private enum LeftClickAction
        {
            None,       // 할 것이 없음
            Place,      // 부재, 도면, 터, 논밭, 절벽, 다리, 나무 놓기
            Auto,       // 자동 만들기와 지우기
            Door,       // 앞에 있는 문 여닫기
            Halter,     // 말의 고삐 잡기, 놓기
            Boat,       // 배에 오르기, 노 잡기와 놓기
            Dig,        // 땅 파기 (누르고 있으면 반복)
            Throw       // 물체 던지기
        }

        // ── 상수 ─────────────────────────────────────────────────────
        private const Keys INTERACT_KEY = Keys.Enter;                   // 앞에 있는 것을 다루는 키. 바꾸면 아래 이름도 바꾼다
        private const string INTERACT_KEY_NAME = "Enter";               // 안내 글에 쓰는 키의 이름

        // ── 멤버변수 ─────────────────────────────────────────────────
        private bool _isInteractRequested;                      // 앞에 있는 것을 다루라는 요청 (캐릭터 자리가 필요하므로 Update 에서 처리)
        private bool _isInteractKeyDown;                        // 키를 누르고 있는가. 누르고 있는 동안의 반복 입력을 거른다
        private string _interactHint = " ";                     // 지금 화면에 있는 안내 (빈칸 = 없음)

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
                case LeftClickAction.Auto:
                    RunAutoAction(GetSelectedItem());
                    break;
                case LeftClickAction.Door:
                case LeftClickAction.Halter:
                case LeftClickAction.Boat:
                    _isInteractRequested = true;
                    break;
                case LeftClickAction.Dig:
                    HandleActorMouseDown(e);
                    break;
                case LeftClickAction.Throw:
                    RequestThrow(THROW_KEYS[GetSelectedItem() - ITEM_THROW]);
                    break;
                default:
                    _hudGroup.SetText("culled", "고른 것이 없음 (화면 아래 칸에 적힌 키 = 고르기)");
                    break;
            }
            return true;
        }

        /// <summary>앞에 있는 것을 다루는 키를 누르면 요청하고 true. 폼의 KeyDown 에서 부른다.</summary>
        private bool HandleInteractKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode != INTERACT_KEY || e.Alt) return false;     // Alt + Enter 는 도움말이다 (FormTerrain2.Keys.cs)

            if (!_isInteractKeyDown) _isInteractRequested = true;
            _isInteractKeyDown = true;
            return true;
        }

        /// <summary>그 키를 떼면 true. 폼의 KeyUp 에서 부른다.</summary>
        private bool HandleInteractKeyUp(KeyEventArgs e)
        {
            if (e.KeyCode != INTERACT_KEY) return false;

            _isInteractKeyDown = false;
            return true;
        }

        /// <summary>앞에 있는 문과 말을 찾아 안내하고, 요청이 있으면 다루고, 도는 문짝을 움직인다. 캐릭터 자리가 정해진 뒤에 매 프레임 부른다.</summary>
        private void UpdateInteract(float duration, Camera camera)
        {
            bool isRequested = _isInteractRequested;
            _isInteractRequested = false;
            if (_glControl3.IsUi2dMode) _isInteractKeyDown = false;     // UI 모드에서는 키를 떼도 알 수 없다

            Vertex3f foot = camera.PivotPosition;
            foot.z -= ACTOR_CAMERA_HEIGHT;     // 피봇은 발에서 ACTOR_CAMERA_HEIGHT 위에 있다
            GetHorizontalForward(camera, out float dirX, out float dirY);
            FindNearDoor(foot, dirX, dirY);
            FindNearAnimal(foot, dirX, dirY);

            FindNearBoat(_characters?.Player?.FootWorld ?? foot);        // FormTerrain2.BoatRide.cs

            bool isUsed = !isRequested || (_rowedBoat != null ? UseBoat(camera) : UseDoor(foot) || (_nearAnimal == null && UseBoat(camera)) || UseHalter());
            if (!isUsed) _hudGroup.SetText("culled", "앞에 문이나 말, 배가 없음");
            _doors?.Update(duration, _structureRenderer.SetDoorOpen);

            string hint = _glControl3.IsUi2dMode ? " " : _rowedBoat == null && _nearDoor.IsFound ? GetDoorHint() : _rowedBoat != null || (_nearAnimal == null && CanUseBoat()) ? GetBoatHint() : GetHalterHint();
            if (hint == _interactHint) return;

            _interactHint = hint;
            _hudGroup.SetText("interactHint", hint);
        }

        /// <summary>지금 왼쪽 클릭이 할 일을 정한다. 칸 번호가 아니라 칸 안의 아이템으로 정하므로 칸을 옮겨도 따라간다.</summary>
        private LeftClickAction GetLeftClickAction()
        {
            int itemId = GetSelectedItem();
            if (GetAutoIndex(itemId) >= 0) return LeftClickAction.Auto;
            if (GetPieceKind(itemId) != null || itemId == ITEM_BLUEPRINT || itemId == ITEM_PAD || itemId == ITEM_PALACE_ROOF || GetSelectedYardForm().HasValue || itemId == ITEM_PALACE || itemId == ITEM_RAMPART || itemId == ITEM_PALISADE || itemId == ITEM_BOAT || itemId == ITEM_PALACE_INTERIOR || GetSelectedRoadKind().HasValue || IsRoadEditSelected() || IsRoadLinkSelected() || IsFarmSelected()
                || GetSelectedCragKind().HasValue || GetSelectedBridgeKind().HasValue || GetSelectedTreeSpecies() >= 0) return LeftClickAction.Place;
            if (_rowedBoat != null) return LeftClickAction.Boat;
            if (_nearDoor.IsFound) return LeftClickAction.Door;
            if (_nearAnimal != null) return LeftClickAction.Halter;
            if (CanUseBoat()) return LeftClickAction.Boat;
            if (itemId == ITEM_PICKAXE) return LeftClickAction.Dig;
            if (itemId >= ITEM_THROW && itemId < ITEM_THROW + THROW_KEYS.Length) return LeftClickAction.Throw;
            return _ledAnimal != null ? LeftClickAction.Halter : LeftClickAction.None;
        }

        /// <summary>핫바에서 고른 칸의 아이템 번호. 고른 칸이 없거나 빈 칸이면 0.</summary>
        private int GetSelectedItem()
        {
            ItemSlot slot = _uiHotbar?.GetSlot(_uiHotbar.SelectedIndex);
            return slot?.ItemId ?? 0;
        }
    }
}