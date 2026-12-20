using Characters;

namespace csgl3d
{
    // 시험용 NPC 의 폼 쪽 연결. 본체는 Characters.TestNpcSystem 이고, 여기서는 HUD 문구와 캡슐 표시만 맡는다.
    // 진짜 AI 가 정해지면 이 파일은 지운다. (키: Z = 10마리 세우기, G = 모두 지우기)
    public partial class FormTerrain2
    {
        /// <summary>플레이어 둘레에 시험 NPC 를 세운다. 시스템이나 플레이어가 없으면 아무것도 하지 않는다.</summary>
        private void SpawnTestNpcs()
        {
            if (_testNpcSystem == null || _characters == null || _characters.Player == null) return;

            int created = _testNpcSystem.Spawn();
            ApplyCharacterBodyVisibility();
            _hudGroup.SetText("culled", $"시험 NPC {created}마리 세움 (전체 {_characters.Count}명)");
        }

        /// <summary>시험 NPC 를 모두 지운다. 플레이어와 처음 세운 당나귀는 남긴다.</summary>
        private void ClearTestNpcs()
        {
            if (_testNpcSystem == null || _characters == null) return;

            _testNpcSystem.Clear();
            _hudGroup.SetText("culled", $"시험 NPC 삭제 (전체 {_characters.Count}명)");
        }

        /// <summary>시험 NPC 의 원하는 속도를 정한다. UpdateActors 가 캐릭터 갱신보다 먼저 부른다.</summary>
        private void UpdateTestNpcs(float duration)
        {
            _testNpcSystem?.Update(duration);
        }
    }
}