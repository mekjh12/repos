using Common.Abstractions;
using OpenGL;
using Structures;
using System.Windows.Forms;

namespace csgl3d
{
    // 여닫는 문의 폼 쪽 연결. 찾기, 상태, 문짝의 움직임은 Structures 의 StructureDoors.cs 에 있다
    // 문 앞(1.9 m 안)에 서면 화면 아래에 안내가 나온다. 가운데 마우스 단추나 Enter = 여닫기
    // 방문(창호문, 방문, 널문)은 처음에 닫혀 있고, 대문과 사립문은 열려 있다. 닫힌 문은 지나갈 수 없다
    // 여닫은 것은 구조물과 함께 저장된다. 문 사이에 서 있으면 닫을 수 없다
    public partial class FormTerrain2
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const Keys DOOR_KEY = Keys.Enter;                       // 문을 여닫는 키. 가운데 마우스 단추도 같다. 바꾸면 아래 이름도 바꾼다
        private const string DOOR_KEY_NAME = "가운데 단추 / Enter";     // 안내 글에 쓰는 이름

        // ── 멤버변수 ─────────────────────────────────────────────────
        private StructureDoors _doors;                          // 문 찾기와 여닫기
        private StructureDoor _nearDoor;                        // 지금 앞에 있는 문 (없으면 IsFound = false)
        private bool _doorToggleRequested;                      // 여닫기 요청 (캐릭터 자리가 필요하므로 Update 에서 처리)
        private bool _isDoorKeyDown;                            // 키를 누르고 있는가. 누르고 있는 동안의 반복 입력을 거른다
        private string _doorHint = " ";                         // 지금 화면에 있는 안내 (빈칸 = 없음)

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>문 키를 누르면 여닫기를 요청하고 true. 폼의 KeyDown 에서 부른다.</summary>
        private bool HandleDoorKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode != DOOR_KEY || e.Alt) return false;     // Alt + Enter 는 전체 화면에 쓰는 일이 많다

            if (!_isDoorKeyDown) _doorToggleRequested = true;
            _isDoorKeyDown = true;
            return true;
        }

        /// <summary>문 키를 떼면 true. 폼의 KeyUp 에서 부른다.</summary>
        private bool HandleDoorKeyUp(KeyEventArgs e)
        {
            if (e.KeyCode != DOOR_KEY) return false;

            _isDoorKeyDown = false;
            return true;
        }

        /// <summary>가운데 마우스 단추를 누르면 여닫기를 요청하고 true. 폼의 MouseDown 에서 부른다.</summary>
        private bool HandleDoorMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Middle) return false;

            _doorToggleRequested = true;
            return true;
        }

        /// <summary>앞에 있는 문을 찾아 안내하고, 요청이 있으면 여닫고, 도는 문짝을 움직인다. 캐릭터 자리가 정해진 뒤에 매 프레임 부른다.</summary>
        private void UpdateDoors(float duration, Camera camera)
        {
            if (_doors == null) return;

            bool isRequested = _doorToggleRequested;
            _doorToggleRequested = false;
            if (_glControl3.IsUi2dMode) _isDoorKeyDown = false;     // UI 모드에서는 키를 떼도 알 수 없다

            Vertex3f pivot = camera.PivotPosition;   // 발에서 ACTOR_CAMERA_HEIGHT 위에 있다
            GetHorizontalForward(camera, out float dirX, out float dirY);
            _nearDoor = _doors.FindNear(pivot.x, pivot.y, pivot.z - ACTOR_CAMERA_HEIGHT, dirX, dirY);

            if (isRequested && !_nearDoor.IsFound) _hudGroup.SetText("culled", "앞에 문이 없음");
            else if (isRequested && !_doors.Toggle(_nearDoor, pivot.x, pivot.y, ACTOR_COLLISION_RADIUS)) _hudGroup.SetText("culled", "문 사이에 서 있어 닫을 수 없음");
            _doors.Update(duration, _structureRenderer.SetDoorOpen);

            string hint = !_nearDoor.IsFound || _glControl3.IsUi2dMode ? " " : $"{_nearDoor.Kind.Name} {(_nearDoor.IsOpen ? "닫기" : "열기")} ({DOOR_KEY_NAME})";
            if (hint == _doorHint) return;

            _doorHint = hint;
            _hudGroup.SetText("doorHint", hint);
        }
    }
}