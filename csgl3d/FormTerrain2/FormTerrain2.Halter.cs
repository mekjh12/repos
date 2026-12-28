using Characters;
using OpenGL;
using Structures;
using System.Collections.Generic;

namespace csgl3d
{
    // 말의 고삐를 잡고 끌기, 등에 짐 싣기의 폼 쪽 연결. 따라오는 움직임은 Characters 의 Animal.cs (Lead, UpdateLed) 에 있다
    // 말 곁에서 말을 보고 왼쪽 클릭이나 Enter = 고삐 잡기 (매여 있으면 줄을 푼다). 한 번에 한 마리만 끈다
    // 끄는 중에 Enter = 놓기. 제 말뚝 곁이면 다시 매기. 핫바에서 고른 것이 없으면 왼쪽 클릭도 된다
    // 끄는 중에 장작더미, 짚가리, 헛간, 곳간 앞에서 Enter = 장작, 볏단, 볏섬 싣기. 이미 실었으면 내리기 (어느 곳에나 내릴 수 있다)
    //   짐을 실은 말은 달리지 못한다. 놓거나 매어도 짐은 그대로 있다. 쌓아 둔 것은 줄거나 늘지 않는다
    // 줄이 팽팽하면 사람도 더 가지 못한다. 아주 빨리 움직이면(이동 속도 50, 800) 고삐를 놓친다
    // 놓은 말은 그 자리에 있다가, 200 m 넘게 멀어지면 사라지고 제 말뚝에 다시 매여 있다. 저장하지 않는다
    public partial class FormTerrain2
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const float HALTER_REACH = 1.3f;                 // 말의 몸 둘레에서 이 거리 안이면 고삐를 잡을 수 있다 (m)
        private const float HALTER_STAKE_REACH = 2.5f;           // 말뚝에서 이 거리 안에 서면 다시 맬 수 있다 (m)
        private const float HALTER_LEASH = 4.6f;                 // 사람과 말의 몸 가운데가 벌어질 수 있는 거리 (m). 줄이 팽팽해진다
        private const float HALTER_ROPE_LENGTH = 2.9f;           // 끄는 줄의 길이 (m)
        private const float HALTER_SLIP_SPEED = 20.0f;           // 이보다 빨리 움직이면 고삐를 놓친다 (m/s)
        private const float HALTER_SLIP_DISTANCE = 9.0f;         // 이보다 멀어지면 고삐를 놓친다 (m). 떨어지거나 순간이동했을 때이다
        private const float HALTER_HINT_TIME = 5.0f;             // 고삐를 잡은 뒤 놓는 법을 보이는 시간 (초)

        private static readonly string[] PACK_LOAD_NAMES = { "", "볏섬", "볏단", "장작" };     // 짐의 이름 (PackLoad 의 순서)

        // ── 멤버변수 ─────────────────────────────────────────────────
        private Animal _ledAnimal;                               // 끌고 가는 말 (null = 없음)
        private Animal _nearAnimal;                              // 고삐를 잡을 수 있는 말 (null = 없음)
        private PackPlaceFinder _packPlaces;                     // 짐을 싣고 내리는 곳 찾기
        private PackLoad _nearPack;                              // 끄는 중에 앞에 있는 곳에서 싣는 짐 (None = 없음)
        private readonly List<Animal> _loadedAnimals = new List<Animal>();        // 그릴 짐을 실은 말 (재사용)
        private float _halterTime;                               // 고삐를 잡은 뒤 지난 시간 (초)

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>
        /// 고삐를 잡은 동안 사람이 줄보다 멀리 가지 못하게 하고, 놓친 것을 알아챈다. 플레이어의 원하는 속도를 정한 뒤, 캐릭터 갱신보다 먼저 부른다.
        /// </summary>
        private void HoldHalter(float duration, Character player)
        {
            if (_ledAnimal == null || player == null) return;

            _halterTime += duration;
            Vertex3f gap = _ledAnimal.Character.FootWorld - player.FootWorld;
            Vertex3f velocity = player.Motion.DesiredVelocity;
            bool isFast = velocity.x * velocity.x + velocity.y * velocity.y > HALTER_SLIP_SPEED * HALTER_SLIP_SPEED;
            bool isFar = gap.x * gap.x + gap.y * gap.y + gap.z * gap.z > HALTER_SLIP_DISTANCE * HALTER_SLIP_DISTANCE;
            if (!_ledAnimal.Character.IsAlive || !_ledAnimal.IsLed || isFast || isFar)
            {
                ReleaseHalter("고삐를 놓침");
                return;
            }

            player.Motion.TetherCenter = _ledAnimal.Character.FootWorld;
            player.Motion.TetherLength = HALTER_LEASH;
        }

        /// <summary>앞에 있는 말을 찾는다. 이미 끌고 있으면 말 대신 짐을 싣고 내리는 곳을 찾는다.</summary>
        private void FindNearAnimal(Vertex3f foot, float dirX, float dirY)
        {
            _nearAnimal = _ledAnimal == null ? _animals?.FindNear(foot, new Vertex3f(dirX, dirY, 0.0f), HALTER_REACH) : null;
            _nearPack = _ledAnimal != null && _packPlaces != null ? _packPlaces.FindNear(foot.x, foot.y, dirX, dirY) : PackLoad.None;
        }

        /// <summary>고삐를 잡거나, 짐을 싣고 내리거나, 말뚝에 매거나, 놓는다. 할 것이 없으면 false.</summary>
        private bool UseHalter()
        {
            if (_ledAnimal != null)
            {
                if (_nearPack != PackLoad.None) TogglePack();
                else if (IsNearStake() && _livestock.TieBack(_ledAnimal)) ReleaseHalter("말뚝에 맴");
                else ReleaseHalter("고삐를 놓음");
                return true;
            }
            if (_nearAnimal == null || _characters?.Player == null) return false;

            _ledAnimal = _nearAnimal;
            _nearAnimal = null;
            _halterTime = 0.0f;
            _ledAnimal.Lead(_characters.Player);
            _hudGroup.SetText("culled", "고삐를 잡음");
            return true;
        }

        /// <summary>빈 등이면 앞에 있는 곳의 짐을 싣고, 실었으면 내린다.</summary>
        private void TogglePack()
        {
            bool isLoading = _ledAnimal.LoadId == 0;
            string name = PACK_LOAD_NAMES[isLoading ? (int)_nearPack : _ledAnimal.LoadId];
            _ledAnimal.LoadId = isLoading ? (int)_nearPack : 0;
            _hudGroup.SetText("culled", isLoading ? $"{name}을 실음 (느리게 걷는다)" : $"{name}을 내림");
        }

        /// <summary>고삐를 놓고 사람을 줄에서 푼다.</summary>
        private void ReleaseHalter(string message)
        {
            _ledAnimal?.LetGo();     // 매었거나 이미 뿌리쳤으면 아무것도 하지 않는다
            _ledAnimal = null;
            if (_characters?.Player != null) _characters.Player.Motion.TetherLength = 0.0f;
            _hudGroup.SetText("culled", message);
        }

        /// <summary>끌고 가는 말의 제 말뚝 곁에 서 있는가</summary>
        private bool IsNearStake()
        {
            if (_livestock == null || !_livestock.TryGetStake(_ledAnimal, out Vertex3f stake)) return false;

            Vertex3f foot = _characters.Player.FootWorld;
            float dx = stake.x - foot.x, dy = stake.y - foot.y;
            return dx * dx + dy * dy < HALTER_STAKE_REACH * HALTER_STAKE_REACH;
        }

        /// <summary>고삐로 할 수 있는 일의 안내. 없으면 빈칸.</summary>
        private string GetHalterHint()
        {
            string use = GetLeftClickAction() == LeftClickAction.Halter ? "왼쪽 클릭" : INTERACT_KEY_NAME;
            if (_nearAnimal != null) return $"{use} : {(_nearAnimal.IsTethered ? "줄을 풀고 고삐 잡기" : "고삐 잡기")}";
            if (_ledAnimal == null) return " ";
            if (_nearPack != PackLoad.None) return _ledAnimal.LoadId == 0 ? $"{use} : {PACK_LOAD_NAMES[(int)_nearPack]} 싣기" : $"{use} : {PACK_LOAD_NAMES[_ledAnimal.LoadId]} 내리기";
            if (IsNearStake()) return $"{use} : 말뚝에 매기";
            if (_ledAnimal.IsAtFloor) return $"말은 집 안에 들어가지 않음 ({use} : 고삐 놓기)";
            if (_ledAnimal.IsLeadStuck) return $"말이 막혀 있음 ({use} : 고삐 놓기)";
            return _halterTime < HALTER_HINT_TIME ? $"{use} : 고삐 놓기" : " ";
        }

        /// <summary>보이는 말의 등에 실은 짐을 그릴 것에 더한다. PrepareTethers 가 부른다.</summary>
        private void AddPackLoads()
        {
            _animals.CollectLoaded(_loadedAnimals);
            for (int i = 0; i < _loadedAnimals.Count; i++)
                if (_loadedAnimals[i].TryGetSaddle(out Matrix4x4f saddle)) _tetherRenderer.AddLoad((PackLoad)_loadedAnimals[i].LoadId, saddle);
        }

        /// <summary>끄는 줄을 그릴 것에 더한다. PrepareTethers 가 부른다.</summary>
        private void AddHalterRope()
        {
            if (_ledAnimal == null || _human == null || _characters.Player == null || !_ledAnimal.TryGetHalter(out Vertex3f halter)) return;

            _tetherRenderer.AddLeadRope(_human.GetRightHandPosition(), halter, _characters.Player.FootWorld.z, _ledAnimal.Character.FootWorld.z, HALTER_ROPE_LENGTH);
        }
    }
}
