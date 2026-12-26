using Characters;
using System.Windows.Forms;
using Terrain.Edit;

namespace csgl3d
{
    // 캐릭터 곡괭이질. 핫바의 도구에서 곡괭이를 고르고 (처음에는 맨손이다) 왼쪽 마우스를 누르면 곡괭이질 동작을 시작하고,
    // 곡괭이가 땅에 닿는 시점에 캐릭터 바로 앞 지형을 판다. 누르고 있으면 반복한다.
    public partial class FormTerrain2
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const float ACTOR_DIG_REACH = 1.5f;         // 캐릭터 앞 곡괭이 도달 거리 (m)
        private const float ACTOR_DIG_SWING_TIME = 1.2f;    // 곡괭이질 한 번의 전체 시간 (초) — 모션 길이에 맞출 것
        private const float ACTOR_DIG_IMPACT_TIME = 1.2f;   // 시작 후 곡괭이가 땅에 닿는 시점 (초) — 모션에 맞출 것
        private const AutoGenEnums.HUMAN_ACTION ACTOR_DIG_MOTION = AutoGenEnums.HUMAN_ACTION.DIGGING; // 곡괭이질 모션

        // ── 멤버 ─────────────────────────────────────────────────────
        private TerrainBrush _digBrush = TerrainBrush.CreateDefault(BrushMode.Dig); // 곡괭이 브러시 (기본값)
        private bool _isDigButtonPressed = false;   // 왼쪽 마우스를 누르고 있는가
        private bool _isActorDigging = false;       // 곡괭이질 동작 중인가
        private bool _isDigImpactDone = false;      // 이번 스윙에서 땅을 이미 쳤는가
        private float _actorDigTime = 0f;           // 이번 스윙 시작 후 경과 시간 (초)

        // ── 공개 함수 ────────────────────────────────────────────────
        /// <summary>
        /// 왼쪽 마우스를 눌렀으면 곡괭이질을 시작하고 true. 
        /// 핫바에서 곡괭이를 골랐을 때 HandleLeftMouseDown (FormTerrain2.Interact.cs) 이 부른다.
        /// </summary>
        private bool HandleActorMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || _human == null) return false;

            _isDigButtonPressed = true;
            StartActorDig();
            return true;
        }

        /// <summary>
        /// 왼쪽 마우스를 뗐으면 반복을 멈추고 true (진행 중인 스윙은 끝까지 한다). 
        /// 폼의 MouseUp 에서 부른다.
        /// </summary>
        private bool HandleActorMouseUp(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || !_isDigButtonPressed) return false;

            _isDigButtonPressed = false;
            return true;
        }

        /// <summary>곡괭이질 반복을 멈춘다 (진행 중인 스윙은 끝까지 한다). 핫바에서 칸을 고를 때 부른다.</summary>
        private void StopActorDigRepeat()
        {
            _isDigButtonPressed = false;
        }

        /// <summary>
        /// 매 프레임 곡괭이질 진행: 경과 시간 누적 → 임팩트 시점에 ApplyActorDigImpact → 끝나면 EndActorDig.
        /// 버튼을 계속 누르고 있으면 끝난 뒤 바로 다음 스윙을 시작한다. UpdateActor 에서 부른다.
        /// </summary>
        private void UpdateActorDig(float duration)
        {
            if (!_isActorDigging) return;

            _actorDigTime += duration;

            // 곡괭이가 땅에 닿는 시점에 지형 브러시를 적용한다. (임팩트 시점은 모션에 맞춰 조정)
            if (!_isDigImpactDone && _actorDigTime >= ACTOR_DIG_IMPACT_TIME)
            {
                _isDigImpactDone = true;
                ApplyActorDigImpact();
            }

            // 스윙이 끝나면 곡괭이질을 끝내고, 버튼을 계속 누르고 있으면 바로 다음 스윙을 시작한다.
            if (_actorDigTime >= ACTOR_DIG_SWING_TIME)
            {
                EndActorDig();
                if (_isDigButtonPressed) StartActorDig();
            }
        }

        // ── 비공개 함수 ──────────────────────────────────────────────
        /// <summary>곡괭이질 동작을 시작한다 (모션 지정, 상태 초기화). 캐릭터가 없거나 이미 하는 중이면 무시.</summary>
        private void StartActorDig()
        {
            if (_human == null || _characters?.Player == null || _isActorDigging) return;
            if (_characters.Player.Motion.IsRolling || !_characters.Player.Motion.IsGrounded) return;   // 구르거나 떨어지는 중에는 하지 않는다

            _isActorDigging = true;
            _isDigImpactDone = false;
            _actorDigTime = 0f;

            _characters.Player.IsActionLocked = true;   // 곡괭이질 동안은 이동 속도로 모션을 바꾸지 않는다
            _human.SetMotion(ACTOR_DIG_MOTION);
        }

        /// <summary>곡괭이가 땅에 닿는 순간: 캐릭터 앞 지점을 구해 지형에 브러시를 적용한다 (헛스윙이면 아무 일 없음).</summary>
        private void ApplyActorDigImpact()
        {
            float x, y;
            if (!TryGetActorDigTarget(out x, out y)) return;

            _terrainStreamer.ApplyTerrainBrush(x, y, _digBrush);
        }

        /// <summary>곡괭이질을 끝내고 이동 상태에 맞는 동작(대기/달리기)으로 되돌린다.</summary>
        private void EndActorDig()
        {
            _isActorDigging = false;
            _isDigImpactDone = false;
            _actorDigTime = 0f;

            // 잠금을 풀면 캐릭터가 이동 상태에 맞는 모션(대기/달리기)을 다시 정한다.
            if (_characters?.Player != null) _characters.Player.IsActionLocked = false;
        }

        /// <summary>캐릭터 위치 + 보는 방향 × ACTOR_DIG_REACH 의 월드 XY 를 구한다. 캐릭터가 없으면 false.</summary>
        private bool TryGetActorDigTarget(out float worldX, out float worldY)
        {
            worldX = 0f;
            worldY = 0f;
            Character player = _characters?.Player;
            if (player == null || !_isActorPlaced) return false;

            worldX = player.FootWorld.x + player.Forward.x * ACTOR_DIG_REACH;
            worldY = player.FootWorld.y + player.Forward.y * ACTOR_DIG_REACH;
            return true;
        }
    }
}