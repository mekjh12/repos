using Characters;
using Common.Abstractions;
using KoreaVillage;
using OpenGL;
using System;
using System.Collections.Generic;
using ZetaExt;

namespace csgl3d
{
    // 나룻배 타고 몰기의 폼 쪽 연결. 배의 움직임과 충돌은 KoreaVillage/Boat 의 BoatField 가 한다
    // 이물(앞)이 뭍에 닿아 있으면 걸어서 오르고 내린다. 물속이나 뱃전 옆에서는 Enter 로 오른다
    // 배의 뒤쪽 절반에서 Enter (고른 것이 없으면 왼쪽 클릭도) = 노 잡기. 고물까지 저절로 걸어가서 잡는다. 다시 누르면 놓는다
    // 노를 잡은 동안 W A S D = 카메라가 보는 쪽을 기준으로 배를 몬다. 마우스는 그대로 둘러본다
    // 움직이는 바닥: 캐릭터를 갱신하기 전에 배를 먼저 옮기고, 위에 선 캐릭터와 카메라의 피봇을 같은 만큼 옮긴다 (RideBoats)
    //   그래서 가는 배 안에서도 평소처럼 걸어 다닌다
    public partial class FormTerrain2
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const float BOAT_BOARD_REACH = 1.2f;            // 뱃전에서 이 거리 안이면 Enter 로 오를 수 있다 (m)
        private const float BOAT_SEAT_X = -2.80f;               // 사공이 서는 자리. 이물 쪽이 양수 (배의 좌표, m)
        private const float BOAT_SEAT_Y = -0.30f;               // 사공이 서는 자리. 왼쪽이 양수 (m)
        private const float BOAT_SEAT_TURN = 78.0f;             // 사공이 보는 쪽. 이물에서 왼쪽으로 잰 각 (도). 노의 손잡이를 마주 본다
        private const float BOAT_SEAT_SPEED = 2.2f;             // 그 자리까지 걸어가는 빠르기 (m/s)
        private const float BOAT_SEAT_GAP = 0.06f;              // 이만큼 가까우면 다 온 것으로 본다 (m)
        private const float BOAT_SEAT_TIME = 5.0f;              // 이 시간이 지나도 못 가면 바로 세운다 (초)
        private const float BOAT_LEAVE_DISTANCE = 40.0f;        // 카메라의 피봇이 이보다 멀어지면 노를 놓는다 (m). 먼 곳으로 옮겨 갔을 때이다
        private const float BOAT_HAND_BLEND = 0.3f;             // 손을 노에 올리고 내리는 시간 (초)
        private const float BOAT_HAND_RIGHT = 0.97f;            // 오른손이 쥐는 곳 (노가 걸린 자리에서 손잡이 끝까지의 비율)
        private const float BOAT_HAND_LEFT = 0.80f;             // 왼손이 쥐는 곳
        private const float BOAT_ELBOW_OUT = 0.6f;              // 팔꿈치가 옆으로 벌어지는 정도. 아래로 1 에 대한 것
        private const float BOAT_ELBOW_BACK = 0.3f;             // 팔꿈치가 뒤로 빠지는 정도
        private const float BOAT_PALM = 0.07f;                  // 손목에서 손바닥 가운데까지 (m)
        private const float BOAT_HAND_FOLD = 60.0f;             // 손가락을 구부리는 각 (도)
        private const float BOAT_CAMERA_BACK = 5.0f;            // 배를 몰 때 카메라가 더 물러나는 거리 (m)
        private const float BOAT_CAMERA_LIMIT = 10.0f;          // 물러나도 이 거리를 넘지 않는다 (m)
        private const float LEAD_CAMERA_BACK = 2.5f;            // 말을 끌 때 카메라가 더 물러나는 거리 (m)
        private const float LEAD_CAMERA_LIMIT = 7.0f;           // 물러나도 이 거리를 넘지 않는다 (m)
        private const float BOAT_WAKE_FRONT = 3.1f;             // 물살의 앞머리. 배의 가운데에서 물을 가르는 쪽으로 (m)
        private const float BOAT_WAKE_RADIUS = 0.9f;            // 물살의 반지름 (m)
        private const float BOAT_WAKE_DISTANCE = 120.0f;        // 이보다 먼 배의 물살은 그리지 않는다 (m)
        private const float BOAT_DRY_LENGTH = 4.15f;            // 물을 그리지 않는 배의 속: 길이의 절반 (m)
        private const float BOAT_DRY_WIDTH = 1.04f;             // 가운데 너비의 절반 (m)

        // ── 구조체 ───────────────────────────────────────────────────

        /// <summary>움직이는 배 위에 선 캐릭터와 배에서의 자리</summary>
        private struct BoatRider
        {
            public Character Character;     // 캐릭터
            public float Forward;           // 이물 쪽 자리 (m)
            public float Left;              // 왼쪽 자리 (m)
        }

        // ── 멤버변수 ─────────────────────────────────────────────────
        private Boat _rowedBoat;                // 노를 잡은 배 (null = 없음)
        private Boat _aboardBoat;               // 플레이어가 안에 선 배 (null = 없음)
        private Boat _nearBoat;                 // Enter 로 오를 수 있는 배 (null = 없음)
        private Vertex3f _boardingPlace;        // 그때 올라설 자리 (월드)
        private bool _isAtOar;                  // 고물에 다 와서 노를 잡았는가
        private float _oarWalkTime;             // 고물까지 걷기 시작한 뒤 지난 시간 (초)
        private float _oarHandWeight;           // 손을 노에 올린 정도 (0 = 모션 그대로, 1 = 잡았다)
        private Boat _oarHandBoat;              // 손이 닿아 있는 노의 배. 놓은 뒤 손을 내리는 동안에도 남는다
        private bool _isOarHandFolded;          // 손가락을 감싸쥐었는가
        private bool _isOarBodyLeaned;          // 몸을 기울여 두었는가
        private bool _isArmRollBeforeOar;       // 노를 잡기 전의 팔 비틀기 설정
        private readonly List<BoatRider> _boatRiders = new List<BoatRider>();       // 움직이는 배 위의 캐릭터 (재사용)

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>
        /// 배를 옮기고 위에 선 캐릭터를 함께 옮긴다. 피봇의 자리를 읽은 뒤, 캐릭터를 갱신하기 전에 매 프레임 부른다
        /// </summary>
        /// <param name="duration">이번 프레임 시간 (초)</param>
        /// <param name="player">플레이어</param>
        /// <param name="pivot">카메라의 피봇. 발에서 벗어난 만큼이 키로 움직이려는 것이다</param>
        /// <returns>배를 따라 옮긴 피봇</returns>
        private Vertex3f RideBoats(float duration, Character player, Vertex3f pivot)
        {
            if (_boats == null || duration <= 0.0f) return pivot;

            Vertex3f foot = player.FootWorld;
            float inputX = pivot.x - foot.x, inputY = pivot.y - foot.y, input = (float)Math.Sqrt(inputX * inputX + inputY * inputY);
            if (_rowedBoat != null && (input > BOAT_LEAVE_DISTANCE || _boats.FindAboard(foot) != _rowedBoat)) ReleaseOar();

            bool isRowing = _rowedBoat != null && _isAtOar && input > 1.0e-4f;
            for (int i = 0; i < _boats.Boats.Count; i++)
            {
                Boat boat = _boats.Boats[i];
                if (boat != _rowedBoat && !boat.IsMoving && boat.Oar.Effort <= 0.0f) continue;

                CollectBoatRiders(boat);
                float yaw = boat.Yaw;
                bool isRowed = boat == _rowedBoat;
                _boats.Move(boat, duration, isRowed, isRowed && isRowing ? inputX / input : 0.0f, isRowed && isRowing ? inputY / input : 0.0f);
                CarryBoatRiders(boat, boat.Yaw - yaw);
            }

            foot = player.FootWorld;
            if (_rowedBoat == null) return new Vertex3f(foot.x + inputX, foot.y + inputY, pivot.z);

            StandAtOar(duration, player, out float stepX, out float stepY);
            foot = player.FootWorld;
            return new Vertex3f(foot.x + stepX, foot.y + stepY, pivot.z);
        }

        /// <summary>고물까지 걸어가고, 다 왔으면 손잡이를 마주 보고 선다.</summary>
        /// <param name="stepX">이번 프레임에 걸을 거리 X (월드, m)</param>
        /// <param name="stepY">이번 프레임에 걸을 거리 Y</param>
        private void StandAtOar(float duration, Character player, out float stepX, out float stepY)
        {
            stepX = stepY = 0.0f;
            Vertex3f foot = player.FootWorld;
            _rowedBoat.GetPlace(BOAT_SEAT_X, BOAT_SEAT_Y, out double seatX, out double seatY);
            float gapX = (float)(seatX - foot.x), gapY = (float)(seatY - foot.y), gap = (float)Math.Sqrt(gapX * gapX + gapY * gapY);
            if (!_isAtOar)
            {
                _oarWalkTime += duration;
                if (gap > BOAT_SEAT_GAP && _oarWalkTime < BOAT_SEAT_TIME)
                {
                    float step = Math.Min(1.0f, BOAT_SEAT_SPEED * duration / gap);
                    stepX = gapX * step;
                    stepY = gapY * step;
                    return;
                }
                _isAtOar = true;
                _hudGroup.SetText("culled", $"노를 잡음 (W A S D = 보는 쪽으로 몰기, {INTERACT_KEY_NAME} = 놓기)");
            }

            player.Motion.Carry(new Vertex3f((float)seatX, (float)seatY, foot.z), 0.0f);
            double facing = _rowedBoat.Yaw + BOAT_SEAT_TURN * Math.PI / 180.0;
            float turn = 1.0f - (float)Math.Exp(-duration / 0.1f);       // 돌아서는 빠르기
            Vertex3f forward = player.Forward;
            float turnX = forward.x + ((float)Math.Cos(facing) - forward.x) * turn, turnY = forward.y + ((float)Math.Sin(facing) - forward.y) * turn;
            player.SetForward(new Vertex3f(turnX, turnY, 0.0f));
        }

        /// <summary>그 배 안에 선 캐릭터와 배에서의 자리를 모은다.</summary>
        private void CollectBoatRiders(Boat boat)
        {
            _boatRiders.Clear();
            for (int slot = 0; slot < CharacterManager.CAPACITY; slot++)
            {
                Character character = _characters.GetAt(slot);
                if (character == null || !BoatField.IsAboard(boat, character.FootWorld)) continue;

                boat.GetLocal(character.FootWorld.x, character.FootWorld.y, out float forward, out float left);
                _boatRiders.Add(new BoatRider { Character = character, Forward = forward, Left = left });
            }
        }

        /// <summary>모아 둔 캐릭터를 옮겨진 배의 같은 자리로 옮긴다.</summary>
        private void CarryBoatRiders(Boat boat, float turn)
        {
            turn = (float)Math.IEEERemainder(turn, 2.0 * Math.PI);
            for (int i = 0; i < _boatRiders.Count; i++)
            {
                BoatRider rider = _boatRiders[i];
                boat.GetPlace(rider.Forward, rider.Left, out double x, out double y);
                rider.Character.Motion.Carry(new Vertex3f((float)x, (float)y, rider.Character.FootWorld.z), turn);
            }
        }

        /// <summary>플레이어가 선 배와 오를 수 있는 배를 찾는다. UpdateInteract 가 부른다.</summary>
        private void FindNearBoat(Vertex3f foot)
        {
            _aboardBoat = _boats?.FindAboard(foot);
            _nearBoat = _boats != null && _aboardBoat == null ? _boats.FindNear(foot, BOAT_BOARD_REACH, ACTOR_COLLISION_RADIUS, out _boardingPlace) : null;
        }

        /// <summary>왼쪽 클릭이나 Enter 로 배에 할 일이 있는가</summary>
        private bool CanUseBoat()
        {
            return _rowedBoat != null || _nearBoat != null || IsAtStern();
        }

        /// <summary>배의 뒤쪽 절반에 서 있는가</summary>
        private bool IsAtStern()
        {
            if (_aboardBoat == null || _characters?.Player == null) return false;

            Vertex3f foot = _characters.Player.FootWorld;
            _aboardBoat.GetLocal(foot.x, foot.y, out float forward, out _);
            return forward < 0.0f;
        }

        /// <summary>노를 놓거나 잡거나, 배에 오른다. 할 것이 없으면 false.</summary>
        private bool UseBoat(Camera camera)
        {
            Character player = _characters?.Player;
            if (_boats == null || player == null || _isActorDigging) return false;
            if (_rowedBoat != null)
            {
                ReleaseOar();
                return true;
            }
            if (IsAtStern())
            {
                if (_animals?.FindAboard(_aboardBoat)?.State == AnimalState.Board)
                {
                    _hudGroup.SetText("culled", "말이 다 오르내린 뒤에 노를 잡을 수 있음");
                    return true;
                }
                if (_ledAnimal != null) ReleaseHalter("고삐를 놓음");
                _rowedBoat = _aboardBoat;
                _isAtOar = false;
                _oarWalkTime = 0.0f;
                return true;
            }
            if (_nearBoat == null) return false;

            player.Motion.Teleport(_boardingPlace);
            camera.PivotPosition = new Vertex3f(_boardingPlace.x, _boardingPlace.y, _boardingPlace.z + ACTOR_CAMERA_HEIGHT);
            _hudGroup.SetText("culled", $"나룻배에 오름 (뒤쪽에서 {INTERACT_KEY_NAME} = 노 잡기)");
            return true;
        }

        /// <summary>노를 놓는다. 배는 곧 멈춰 서고, 그 자리를 저장한다</summary>
        private void ReleaseOar()
        {
            _rowedBoat = null;
            _isAtOar = false;
            string failure = _boats.Store.Save();
            _hudGroup.SetText("culled", failure == null ? "노를 놓음. 배는 멈춰 선다 (이물로 걸어서 내리기)" : $"노를 놓음. 저장하지 못함: {failure}");
        }

        /// <summary>배에서 할 수 있는 일의 안내. 없으면 빈칸.</summary>
        private string GetBoatHint()
        {
            string use = GetLeftClickAction() == LeftClickAction.Boat ? "왼쪽 클릭" : INTERACT_KEY_NAME;
            if (_rowedBoat != null) return !_isAtOar ? " " : _boats.IsLandingAhead(_rowedBoat) ? $"뭍에 닿음. {use} : 노 놓기" : $"{use} : 노 놓기";
            if (IsAtStern()) return _ledAnimal != null && _ledAnimal.State == AnimalState.Board ? "말이 배에 오르내리는 중" : $"{use} : 노 잡기";
            return _nearBoat != null ? $"{use} : 배에 오르기" : " ";
        }

        /// <summary>배를 모는 동안 카메라를 물린다. 카메라를 갱신하기 전에 부른다.</summary>
        private void UpdateBoatCamera()
        {
            bool isRowing = _rowedBoat != null;
            _cameraFollow.IsLeading = isRowing || _ledAnimal != null;
            if (!_cameraFollow.IsLeading) return;       // 돌아오는 동안에는 물러났던 값 그대로 둔다

            _cameraFollow.LeadBack = isRowing ? BOAT_CAMERA_BACK : LEAD_CAMERA_BACK;
            _cameraFollow.LeadLimit = isRowing ? BOAT_CAMERA_LIMIT : LEAD_CAMERA_LIMIT;
        }

        /// <summary>노를 젓는 동안 몸을 앞뒤로 기울인다. 캐릭터 관리자가 모델에 자리와 방향을 옮긴 뒤에 부른다.</summary>
        private void LeanAtOar(Character player)
        {
            bool isLeaning = _isAtOar && _rowedBoat != null;
            if (!isLeaning && !_isOarBodyLeaned) return;

            Vertex3f forward = player.Forward;
            float slope = isLeaning ? (float)Math.Tan(_rowedBoat.Oar.Lean * Math.PI / 180.0) : 0.0f;
            _human.Transform.SetForward(new Vertex3f(forward.x, forward.y, -slope), new Vertex3f(forward.x * slope, forward.y * slope, 1.0f));
            _isOarBodyLeaned = isLeaning;
        }

        /// <summary>두 손을 노의 손잡이에 올린다. 모델이 자세를 정한 뒤에 부른다.</summary>
        private void UpdateOarHands(float duration)
        {
            if (_human == null || _isIkTestOn) return;      // 팔 IK 시험 중에는 시험이 팔을 쓴다

            bool isHolding = _isAtOar && _rowedBoat != null;
            if (isHolding) _oarHandBoat = _rowedBoat;
            if (isHolding != _isOarHandFolded)
            {
                _isOarHandFolded = isHolding;
                for (int hand = 0; hand < 2; hand++)
                {
                    if (isHolding) _human.FoldHand(hand == 0, BOAT_HAND_FOLD);
                    else _human.UnfoldHand(hand == 0);
                }
            }

            float step = duration / BOAT_HAND_BLEND;
            bool wasHolding = _oarHandWeight > 0.0f;
            _oarHandWeight = Math.Max(0.0f, Math.Min(1.0f, _oarHandWeight + (isHolding ? step : -step)));
            if (_oarHandWeight <= 0.0f)
            {
                _oarHandBoat = null;
                if (!wasHolding) return;
                _human.ClearArmTarget(true);
                _human.ClearArmTarget(false);
                _human.SetArmPole(true, null);
                _human.SetArmPole(false, null);
                _human.IsArmRollEnabled = _isArmRollBeforeOar;
                return;
            }
            if (!wasHolding)
            {
                // 팔 비틀기는 손을 골반 쪽으로 돌린다. 막대를 위에서 쥘 때에는 손목이 꼬이므로 끈다
                _isArmRollBeforeOar = _human.IsArmRollEnabled;
                _human.IsArmRollEnabled = false;
            }

            float weight = _oarHandWeight * _oarHandWeight * (3.0f - 2.0f * _oarHandWeight);
            Matrix4x4f model = _oarHandBoat.GetModel(Vertex3f.Zero);
            double facing = _oarHandBoat.Yaw + BOAT_SEAT_TURN * Math.PI / 180.0;
            Vertex3f ahead = new Vertex3f((float)Math.Cos(facing), (float)Math.Sin(facing), 0.0f), right = new Vertex3f(ahead.y, -ahead.x, 0.0f);
            for (int hand = 0; hand < 2; hand++)
            {
                bool isLeft = hand == 0;
                Vertex3f handle = _oarHandBoat.Oar.GetHandle(isLeft ? BOAT_HAND_LEFT : BOAT_HAND_RIGHT);
                Vertex4f grip = model * new Vertex4f(handle.x, handle.y, handle.z, 1.0f);
                Vertex3f shoulder = _human.GetArmRootPosition(isLeft), goal = new Vertex3f(grip.x, grip.y, grip.z);
                goal = goal + (shoulder - goal).Normalized * BOAT_PALM;       // 손목은 손바닥보다 몸 쪽에 있다
                Vertex3f from = isLeft ? _human.GetLeftHandPosition() : _human.GetRightHandPosition();
                Vertex3f target = from + (goal - from) * weight;
                // 팔꿈치는 아래, 바깥, 조금 뒤를 향한다
                Vertex3f elbow = right * (isLeft ? -BOAT_ELBOW_OUT : BOAT_ELBOW_OUT) - ahead * BOAT_ELBOW_BACK - Vertex3f.UnitZ;
                _human.SetArmPole(isLeft, elbow);
                _human.SetArmWorldTarget(isLeft, target, target);
            }
            _human.ApplyArmIK();
        }

        /// <summary>가까운 배가 물을 가르는 물살을 넣는다. 강을 그리기 전에 부른다.</summary>
        private void TouchBoatWater(Vertex3f eye)
        {
            if (_boats == null || _river == null) return;
            // 가릴 수 있는 배의 수에 한도가 있으므로, 타고 있는 배를 먼저 넣는다
            Boat first = _rowedBoat ?? _aboardBoat;
            if (first != null) _river.Hulls.Add(new Vertex3f((float)first.X, (float)first.Y, first.Z + first.Bob), first.Yaw, first.Pitch, BOAT_DRY_LENGTH, BOAT_DRY_WIDTH);
            for (int i = 0; i < _boats.Boats.Count; i++)
            {
                Boat boat = _boats.Boats[i];
                double dx = boat.X - eye.x, dy = boat.Y - eye.y;
                if (boat != first && dx * dx + dy * dy <= BOAT_WAKE_DISTANCE * BOAT_WAKE_DISTANCE)       // 배 안에는 물을 그리지 않는다
                    _river.Hulls.Add(new Vertex3f((float)boat.X, (float)boat.Y, boat.Z + boat.Bob), boat.Yaw, boat.Pitch, BOAT_DRY_LENGTH, BOAT_DRY_WIDTH);
                Vertex2f velocity = boat.WaterVelocity;
                float speed = (float)Math.Sqrt(velocity.x * velocity.x + velocity.y * velocity.y);
                if (speed < 0.05f || dx * dx + dy * dy > BOAT_WAKE_DISTANCE * BOAT_WAKE_DISTANCE) continue;

                // 앞으로 갈 때는 이물, 옆에서 흐를 때는 배의 옆에서 물이 갈라진다
                Vertex3f bow = boat.Forward;
                float ahead = (velocity.x * bow.x + velocity.y * bow.y) / speed, side = (velocity.y * bow.x - velocity.x * bow.y) / speed;
                boat.GetPlace(ahead * BOAT_WAKE_FRONT, side * 0.3f, out double x, out double y);
                _river.TouchHull((float)x, (float)y, BOAT_WAKE_RADIUS, new Vertex2f(-velocity.x, -velocity.y), boat.Travel);
            }
        }
    }
}
