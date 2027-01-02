using OpenGL;
using System;

namespace KoreaVillage
{
    /// <summary>
    /// # 동물이 배에 오르내리는 길 (BoatPassage)
    /// 배 하나에 동물 한 마리. 이물로 걸어 올라가 가운데에서 이물을 보고 돌아서고, 내릴 때는 그대로 앞으로 걸어 내린다
    ///
    /// ```
    ///   뭍 ->  ( 이물 앞 )  ->  [ 배 가운데에서 돌아선다 ]      오르기
    ///   뭍 <-  ( 이물 앞 )  <-  [ 이물을 보고 서 있다 ]         내리기
    /// ```
    ///
    /// - 몸이 길어 뱃전과 배 밑의 물에 걸리므로, 바닥과 장애물 대신 여기서 정한 높이로 걷는다 (`CharacterMotion.GuideHeight`)
    /// - 머리는 뱃전보다 높아서 배 안에서 돌 수 있다
    /// - 배가 움직이는 동안 함께 옮기는 것은 부르는 쪽이 한다. 사람과 같다
    /// </summary>
    internal sealed class BoatPassage
    {
        private const float REST_X = 0.3f;              // 배에 서는 자리. 이물 쪽 (배의 좌표, m)
        private const float REST_Y = -0.15f;            // 배에 서는 자리. 왼쪽이 양수 (m). 사람이 왼쪽으로 지나다닌다
        private const float FRONT = 1.5f;               // 이물에서 이만큼 앞의 자리를 지나 오르내린다 (m)
        private const float FRONT_REACH = 0.35f;        // 그 자리에 이만큼 가까우면 다 온 것으로 본다 (m)
        private const float START_REACH = 3.2f;         // 이물에서 이 거리 안에 와야 오르기 시작한다 (m)
        private const float START_SIDE = 2.5f;          // 그때 이물의 가운데에서 옆으로 벗어나도 되는 거리 (m)
        private const float LEFT_BEHIND = 1.2f;         // 이물에서 이만큼 나오면 다 내린 것이다 (m)
        private const float ROOM_X = -1.7f;             // 사람이 이보다 뒤에 있어야 오른다. 돌아설 때 머리가 닿지 않는다 (배의 좌표, m)
        private const float LOWEST = -0.7f;             // 이물 앞의 땅이 수면에서 이보다 낮으면 오르내리지 못한다 (m)
        private const float HIGHEST = 0.9f;             // 이보다 높아도 오르내리지 못한다 (m)
        private const float RAMP_OUT = 1.0f;            // 이물에서 이만큼 앞부터 (m)
        private const float RAMP_IN = 0.9f;             // 이만큼 안까지 높이를 이어 준다 (m)
        private const float AHEAD = 1.2f;               // 걸을 때 바라보는 거리 (m)
        private const float SPEED = 1.1f;               // 걷는 빠르기 (m/s)
        private const float TURNING = 0.02f;            // 제자리에서 돌 때의 빠르기 (m/s). 0 이면 돌지 않는다
        private const float FACING = 0.998f;            // 이만큼 마주 보면 다 돈 것이다 (각의 코사인)

        /// <summary>오르내리는 차례</summary>
        private enum Step
        {
            Approach,   // 이물 앞으로 간다
            Enter,      // 가운데로 걸어 들어간다
            Turn,       // 이물 쪽으로 돌아선다
            Rest,       // 배에 서 있다
            Leave,      // 앞으로 걸어 내린다
            Done        // 다 내렸다
        }

        private readonly BoatField _field;      // 모든 배
        private Step _step;                     // 지금의 차례

        /// <summary>
        /// 생성자. 오르기 시작한다
        /// </summary>
        public BoatPassage(BoatField field, Boat boat)
        {
            _field = field ?? throw new ArgumentNullException(nameof(field));
            Boat = boat ?? throw new ArgumentNullException(nameof(boat));
        }

        /// <summary>타는 배</summary>
        public Boat Boat { get; }

        /// <summary>배가 아직 있는가</summary>
        public bool IsValid => _field.Contains(Boat);

        /// <summary>배에 다 올라 서 있는가</summary>
        public bool IsResting => _step == Step.Rest;

        /// <summary>다 내렸는가</summary>
        public bool IsDone => _step == Step.Done;

        /// <summary>내리기 시작한다</summary>
        public void Leave()
        {
            _step = Step.Leave;
        }

        /// <summary>이번 프레임에 걸을 속도와 발 높이를 정한다</summary>
        /// <param name="foot">동물의 자리 (월드)</param>
        /// <param name="facing">동물이 보는 쪽</param>
        /// <param name="height">발 높이 (월드)</param>
        /// <returns>원하는 속도 (월드, m/s)</returns>
        public Vertex3f Update(Vertex3f foot, Vertex3f facing, out float height)
        {
            Boat.GetLocal(foot.x, foot.y, out float forward, out float left);
            Vertex3f bow = Boat.Forward;
            switch (_step)
            {
                case Step.Approach:
                    if (Math.Abs(left) < FRONT_REACH && forward < BoatHull.END + FRONT + FRONT_REACH) _step = Step.Enter;
                    break;
                case Step.Enter:
                    if (forward < REST_X + 0.1f) _step = Step.Turn;
                    break;
                case Step.Turn:
                    if (facing.x * bow.x + facing.y * bow.y > FACING) _step = Step.Rest;
                    break;
                case Step.Leave:
                    if (forward > BoatHull.END + LEFT_BEHIND) _step = Step.Done;
                    break;
            }

            height = GetHeight(forward, left);
            switch (_step)
            {
                case Step.Approach: return GetVelocity(foot, BoatHull.END + FRONT, 0.0f);
                case Step.Enter: return GetVelocity(foot, Math.Max(REST_X - AHEAD, forward - AHEAD), forward < BoatHull.END ? REST_Y : 0.0f);
                case Step.Turn: return bow * TURNING;
                case Step.Leave: return GetVelocity(foot, forward + AHEAD, 0.0f);
                default: return Vertex3f.Zero;
            }
        }

        /// <summary>그 배의 이물로 동물이 오르내릴 수 있는가. 배가 멈춰 있고 이물 앞이 뭍이나 나루터여야 한다</summary>
        public static bool IsOpen(BoatField field, Boat boat)
        {
            if (boat.IsMoving) return false;

            float? shore = field.GetShoreHeight(boat, BoatHull.END + RAMP_OUT, 0.0f);
            return shore.HasValue && shore.Value > boat.Z + LOWEST && shore.Value < boat.Z + HIGHEST;
        }

        /// <summary>이물 앞에서 오르기 시작할 수 있는 자리인가</summary>
        public static bool IsAtBow(Boat boat, Vertex3f foot)
        {
            boat.GetLocal(foot.x, foot.y, out float forward, out float left);
            return forward > BoatHull.END - 0.5f && forward < BoatHull.END + START_REACH && Math.Abs(left) < START_SIDE;
        }

        /// <summary>배 위의 사람이 오를 자리를 비켜 주었는가</summary>
        public static bool HasRoom(Boat boat, Vertex3f person)
        {
            boat.GetLocal(person.x, person.y, out float forward, out _);
            return forward < ROOM_X;
        }

        /// <summary>그 자리에서의 발 높이. 이물 앞뒤에서 뭍의 높이와 배 바닥의 높이를 잇는다</summary>
        private float GetHeight(float forward, float left)
        {
            float floor = Boat.Z + BoatHull.GetFloor(Math.Min(forward, REST_X));
            float inside = (BoatHull.END + RAMP_OUT - forward) / (RAMP_OUT + RAMP_IN);
            if (inside >= 1.0f) return floor;

            float shore = _field.GetShoreHeight(Boat, Math.Max(forward, BoatHull.END + 0.6f), left) ?? floor;
            return inside <= 0.0f ? shore : shore + (floor - shore) * inside;
        }

        /// <summary>배의 좌표의 한 점으로 걷는 속도</summary>
        private Vertex3f GetVelocity(Vertex3f foot, float forward, float left)
        {
            Boat.GetPlace(forward, left, out double x, out double y);
            float dx = (float)(x - foot.x), dy = (float)(y - foot.y), length = (float)Math.Sqrt(dx * dx + dy * dy);
            return length > 0.01f ? new Vertex3f(dx / length * SPEED, dy / length * SPEED, 0.0f) : Vertex3f.Zero;
        }
    }
}
