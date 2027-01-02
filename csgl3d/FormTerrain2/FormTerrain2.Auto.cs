using System;
using System.Windows.Forms;
using UiText2;
using OpenGL;

namespace csgl3d
{
    // 핫바 11번째 칸 "자동": 한 번에 만드는 일과 한꺼번에 지우는 일을 모은 곳
    // - 앞의 9개가 만들기, 뒤의 9개가 지우기이다 (AUTO_MAKE_COUNT)
    // - 고르고 왼쪽 클릭하면 실행한다. 지우기는 확인 창을 거친다
    // - 만드는 중인 것은 같은 아이템을 다시 클릭하면 멈춘다
    public partial class FormTerrain2
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const int ITEM_AUTO = 170;          // 아이템 번호: 첫 자동 아이템. CreateAutoActions 의 순서대로 이어진다
        private const int AUTO_COUNT = 18;          // 자동 아이템의 수
        private const int AUTO_MAKE_COUNT = 9;      // 그 가운데 만들기의 수 (나머지는 지우기)
        private static readonly Vertex4f AUTO_MAKE_COLOR = new Vertex4f(0.24f, 0.46f, 0.32f, 1f);     // 만들기의 아이콘 색
        private static readonly Vertex4f AUTO_REMOVE_COLOR = new Vertex4f(0.58f, 0.26f, 0.22f, 1f);   // 지우기의 아이콘 색

        // ── 구조체 ───────────────────────────────────────────────────

        /// <summary>자동 아이템 하나</summary>
        private struct AutoAction
        {
            public string Name;         // 칸에 쓰는 이름
            public string Label;        // 아이콘 대용 글자
            public string Description;  // 하는 일 (HUD 문구)
            public string Question;     // 실행하기 전에 물을 말 (null = 묻지 않음)
            public Action Run;          // 실행

            public AutoAction(string name, string label, string description, Action run, string question = null)
            {
                Name = name;
                Label = label;
                Description = description;
                Run = run;
                Question = question;
            }
        }

        // ── 멤버변수 ─────────────────────────────────────────────────
        private AutoAction[] _autoActions;          // 자동 아이템 (번호 = 아이템 번호 - ITEM_AUTO)

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>자동 아이템을 만든다. 핫바보다 먼저 부른다.</summary>
        private void CreateAutoActions()
        {
            _autoActions = new[]
            {
                new AutoAction("마을 만들기", "마을", "둘레에 마을 하나를 만듭니다. 만드는 중에 다시 쓰면 멈춥니다", RequestVillage),
                new AutoAction("도성 만들기", "도성", "좋은 자리를 찾아 성벽과 성문, 궁, 마을을 한 번에 만듭니다. 만드는 중에 다시 쓰면 멈춥니다", RequestCity),
                new AutoAction("월드 마을", "월드", "월드 곳곳에 마을을 놓습니다. 놓는 중에 다시 쓰면 멈춥니다", RequestWorldVillages),
                new AutoAction("주막 놓기", "주막", "둘레의 큰길 갈림목과 나루터에 주막을 놓습니다 (한 번에 네 채까지)", RequestInns),
                new AutoAction("다리 놓기", "다리", "길이 강을 건너는 곳마다 다리나 나루터를 놓습니다. 놓는 중에 다시 쓰면 멈춥니다", RequestWorldBridges),
                new AutoAction("길 이어 주기", "길", "둘레의 성문과 마을을 가장 가까운 길에 잇습니다. 하는 중에 다시 쓰면 멈춥니다", RequestRoadLinks),
                new AutoAction("논밭 만들기", "논밭", "월드의 마을 둘레에 논과 밭을 만듭니다. 만드는 중에 다시 쓰면 멈춥니다", RequestFarms),
                new AutoAction("말 세우기", "말", "캐릭터 둘레에 말 10마리를 세웁니다", () => _physicsRequest = Keys.Z),
                new AutoAction("여인 세우기", "여인", "한복 입은 여인을 캐릭터 앞에 한 명 세웁니다", RequestWoman),

                new AutoAction("마을 지우기", "마을", "둘레에 자동으로 놓은 집과 나무를 지웁니다. 손으로 지은 것은 남습니다", RemoveVillages, "둘레에 자동으로 놓은 마을을 지울까요?"),
                new AutoAction("도성 지우기", "도성", "캐릭터가 안에 있거나 가까이 있는 성벽과 그 안의 궁, 마을을 지웁니다. 고른 땅은 남습니다", RequestCityRemoval, "캐릭터가 있는 성벽과 그 안의 궁, 마을을 모두 지울까요?"),
                new AutoAction("월드 마을 지우기", "월드", "월드에 자동으로 놓은 마을을 모두 지웁니다", StartWorldVillageRemoval, "월드에 자동으로 놓은 마을을 모두 지울까요?"),
                new AutoAction("다리 지우기", "다리", "저절로 놓은 다리와 나루터, 나룻배를 모두 지웁니다. 손으로 놓은 것은 남습니다", StartWorldBridgeRemoval, "저절로 놓은 다리와 나루터, 나룻배를 모두 지울까요?"),
                new AutoAction("이은 길 지우기", "길", "길 이어 주기로 놓은 길을 모두 지웁니다. 손으로 놓은 길은 남습니다", RemoveRoadLinks, "저절로 이은 길을 모두 지울까요?"),
                new AutoAction("논밭 지우기", "논밭", "마을에 자동으로 만든 논밭을 모두 지웁니다. 땅은 원래대로 돌아갑니다", RemoveFarms, "마을의 논밭을 모두 지울까요?"),
                new AutoAction("물체 지우기", "물체", "던진 물체를 모두 지웁니다", ClearThrown, "던진 물체를 모두 지울까요?"),
                new AutoAction("말 지우기", "말", "세운 말을 모두 지웁니다", () => _physicsRequest = Keys.G, "세운 말을 모두 지울까요?"),
                new AutoAction("여인 보내기", "여인", "세운 여인을 모두 보냅니다", RequestClearWomen, "세운 여인을 모두 보낼까요?"),
            };
        }

        /// <summary>자동 아이템의 번호 (CreateAutoActions 의 순서). 자동 아이템이 아니면 -1.</summary>
        private static int GetAutoIndex(int itemId)
        {
            int index = itemId - ITEM_AUTO;
            return index >= 0 && index < AUTO_COUNT ? index : -1;
        }

        /// <summary>고른 자동 아이템을 실행한다. 물을 것이 있으면 확인 창을 먼저 띄운다.</summary>
        private void RunAutoAction(int itemId)
        {
            int index = GetAutoIndex(itemId);
            if (index < 0) return;

            AutoAction action = _autoActions[index];
            if (action.Question == null) action.Run();
            else Confirm(action.Question, action.Run);
        }
    }
}
