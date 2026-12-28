using OpenGL;
using Structures;

namespace csgl3d
{
    // 여닫는 문의 폼 쪽 연결. 찾기, 상태, 문짝의 움직임은 Structures 의 StructureDoors.cs 에 있다
    // 문 앞(1.9 m 안)에 서면 화면 아래에 안내가 나온다. 왼쪽 클릭이나 Enter = 여닫기 (FormTerrain2.Interact.cs). 부재나 나무를 놓는 중에는 Enter 만 된다
    // 방문(창호문, 방문, 널문)은 처음에 닫혀 있고, 대문과 사립문은 열려 있다. 닫힌 문은 지나갈 수 없다
    // 여닫은 것은 구조물과 함께 저장된다. 문 사이에 서 있으면 닫을 수 없다
    public partial class FormTerrain2
    {
        // ── 멤버변수 ─────────────────────────────────────────────────
        private StructureDoors _doors;                          // 문 찾기와 여닫기
        private StructureDoor _nearDoor;                        // 지금 앞에 있는 문 (없으면 IsFound = false)

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>앞에 있는 문을 찾는다.</summary>
        private void FindNearDoor(Vertex3f foot, float dirX, float dirY)
        {
            _nearDoor = _doors != null ? _doors.FindNear(foot.x, foot.y, foot.z, dirX, dirY) : new StructureDoor();
        }

        /// <summary>앞에 있는 문을 여닫는다. 문이 없으면 false.</summary>
        private bool UseDoor(Vertex3f foot)
        {
            if (!_nearDoor.IsFound) return false;

            if (!_doors.Toggle(_nearDoor, foot.x, foot.y, ACTOR_COLLISION_RADIUS)) _hudGroup.SetText("culled", "문 사이에 서 있어 닫을 수 없음");
            return true;
        }

        /// <summary>앞에 있는 문의 안내</summary>
        private string GetDoorHint()
        {
            return $"{(GetLeftClickAction() == LeftClickAction.Door ? "왼쪽 클릭" : INTERACT_KEY_NAME)} : {_nearDoor.Kind.Name} {(_nearDoor.IsOpen ? "닫기" : "열기")}";
        }
    }
}
