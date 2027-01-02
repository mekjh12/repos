using OpenGL;
using System;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>
    /// # 모든 배 (BoatField)
    /// 물에 띄우기, 놓을 수 있는지 살피기, 겨눈 배 찾기, 노로 몰기, 배 위에 서고 뱃전에 막히기
    ///
    /// ## 놓는 자리
    /// - 배 밑의 여러 곳에서 물의 깊이를 잰다. 이물 끝은 강가에 얹혀도 된다
    /// - 겨눈 자리가 얕으면 배를 뒤로 조금씩 물려 본다. 그래서 강가를 보고 놓으면 이물이 뭍에 닿는다
    ///
    /// ## 몰기 (`Move`)
    /// 1. 배는 물과 함께 흐른다. 노는 물에 대한 빠르기를 만든다. 그래서 센 물은 거슬러 오르지 못한다
    /// 2. 가려는 쪽으로 뱃머리를 돌리며 나아간다. 가려는 쪽이 뒤이면 물러나면서 돈다. 이물이 뭍에 닿아 있어도 빠져나온다
    /// 3. 옮긴 자리에서 배 둘레가 얕거나 막혔으면, 비스듬히 미끄러지거나 돌기만 하거나 멈춘다
    /// 4. 노를 잡지 않은 배는 곧 멈춰 서고 떠내려가지 않는다
    ///
    /// > 막힌 정도를 숫자로 재어 지금보다 나빠지지 않는 쪽으로는 언제나 갈 수 있다. 그래서 끼어서 못 나오는 일이 없다
    ///
    /// ## 배 위의 캐릭터
    /// - `GetSupportHeight` 는 디딜 높이, `ResolveCircle` 은 뱃전이다. 이물 앞이 뭍이거나 얕을 때만 이물로 나갈 수 있다
    /// - 움직이는 바닥은 부르는 쪽이 한다. `Move` 앞뒤로 배의 좌표를 재어 위에 선 것을 함께 옮긴다 (`IsAboard`)
    ///
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class BoatField
    {
        private const float DEPTH_MARGIN = 0.10f;       // 잠기는 깊이보다 이만큼 더 깊어야 한다 (m)
        private const float BOW_BOTTOM = 0.10f;         // 이물 끝의 땅이 수면보다 이만큼 높아도 된다 (m)
        private const float SLIDE_STEP = 0.5f;          // 얕을 때 뒤로 물리는 걸음 (m)
        private const float SLIDE_MAX = 5.0f;           // 뒤로 물리는 거리의 한도 (m)
        private const float BOAT_GAP = 0.4f;            // 배와 배 사이 (m)
        private const float BOB_HEIGHT = 0.012f;        // 일렁임의 높이 (m)
        private const float BOB_RATE = 1.7f;            // 일렁임의 빠르기 (라디안/초)
        private const float ROLL_DEGREE = 0.8f;         // 옆으로 흔들리는 각 (도)
        private const float PITCH_LIMIT = 6.0f;         // 물의 비탈을 따라 기우는 각의 한도 (도)
        private const float STROKE_ROLL = 0.9f;         // 노를 저을 때 옆으로 기우는 각 (도)
        private const int ALONG_COUNT = 13;             // 배 밑을 길이 방향으로 재는 수 (0.7 m 마다. 좁은 기둥과 징검돌이 사이로 빠지지 않게)
        private const int ACROSS_COUNT = 5;             // 너비 방향으로 재는 수
        private const float SIDE_REACH = 0.9f;          // 재는 너비 (배의 너비에 대한 비율)
        private const float BOW_RISE = 2.2f;            // 이물 끝에서 이 길이는 밑판이 들려 있어 얕아도 된다 (m)

        private const float ROW_SPEED = 3.4f;           // 노로 가는 빠르기. 물에 대한 것이다 (m/s)
        private const float BACK_SPEED = 1.4f;          // 뒤로 가는 빠르기 (m/s)
        private const float BACK_ANGLE = 95.0f;         // 가려는 쪽이 이보다 뒤이면 물러나면서 돈다 (도)
        private const float STALL_ANGLE = 20.0f;        // 이보다 비스듬히 가려는데 끼어 있으면 저절로 빠져나온다 (도)
        private const float STALL_SPEED = 0.10f;        // 이보다 느리면 낀 것으로 본다 (m/s, 라디안/초)
        private const float STALL_TIME = 0.5f;          // 이만큼 끼어 있으면 반대쪽으로 빼기 시작한다 (초)
        private const float STALL_BACK = 1.5f;          // 빼는 시간 (초)
        private const float TURN_SPEED = 42.0f;         // 도는 빠르기의 한도 (도/초)
        private const float TURN_GAIN = 1.3f;           // 남은 각에 따라 도는 빠르기 (1/초)
        private const float TURN_TIME = 0.5f;           // 도는 빠르기가 바뀌는 시간 (초)
        private const float ROW_TIME = 0.85f;           // 저을 때 빨라지는 시간 (초)
        private const float GLIDE_TIME = 2.6f;          // 젓지 않을 때 느려지는 시간 (초)
        private const float SIDE_TIME = 0.7f;           // 옆으로 밀리던 것이 멈추는 시간 (초)
        private const float STOP_TIME = 0.5f;           // 노를 놓은 배가 멈추는 시간 (초)
        private const float STOP_SPEED = 0.02f;         // 이보다 느리면 멈춘 것으로 본다 (m/s, 라디안/초)
        private const float PUSH_LIMIT = 1.5f;          // 막힌 곳에서 돌 때 몸을 떼는 빠르기의 한도 (m/s)
        private const float SHOAL_FRICTION = 0.6f;      // 얕은 바닥에 쓸리는 정도
        private const float MAX_STEP = 0.1f;            // 한 번에 옮기는 시간의 한도 (초)
        private const float MOVE_MARGIN = 0.03f;        // 움직일 때 바닥과 땅 사이의 여유 (m)
        private const float TOUCH_MARGIN = 0.12f;       // 이만큼 가까우면 뭍에 닿은 것으로 본다 (m)
        private const float BLOCK_COST = 1.0f;          // 막힌 곳 하나를 얕은 깊이로 셈한 값 (m)
        private const float SAME = 1.0e-4f;             // 이만큼의 차이는 같은 것으로 본다

        private const float STEP_TOLERANCE = 0.25f;     // 바닥보다 이만큼 낮은 발까지 배 안에 선 것으로 본다 (m)
        private const float JUMP_ROOM = 1.5f;           // 배 위로 이 높이까지 배에 탄 것으로 본다 (m). 배 안에서 뛸 때
        private const float LANDING_REACH = 0.5f;       // 이물에서 이만큼 앞의 땅을 보고 내릴 수 있는지 정한다 (m)
        private const float LANDING_DEPTH = 0.5f;       // 그곳의 물이 이보다 얕으면 내릴 수 있다 (m)
        private const float GANGWAY = 0.6f;             // 이물 앞에 나루터가 있으면 이만큼 앞까지 발판이 있는 것으로 본다 (m)
        private const float GANGWAY_SIDE = 0.6f;        // 이물 앞에서 나루터를 찾는 양옆의 너비 (m)
        private const float GANGWAY_RISE = 0.75f;       // 이물 앞의 판이 수면에서 이보다 높으면 건너가지 못한다 (m)
        private const float NUDGE_REACH = 1.6f;         // 모서리에 이만큼까지 걸렸으면 옆으로 비켜 간다 (m)
        private const float NUDGE_TIME = 0.2f;          // 비켜 갈 쪽을 다시 찾는 간격 (초). 둘레를 많이 재므로 매 프레임 하지 않는다
        private const float NUDGE_SPEED = 0.5f;         // 비켜 가는 빠르기 (m/s)
        private const float UPDATE_DISTANCE = 400.0f;   // 이보다 먼 배는 흔들지 않는다 (m)

        private readonly Func<float, float, float?> _level;             // 강의 수면 높이. 강이 아니면 null
        private readonly Func<float, float, float?> _ground;            // 땅의 높이
        private readonly Func<float, float, float, bool> _isBlocked;    // 그 자리의 수면에 다리나 바위가 있는가
        private readonly Func<float, float, Vertex2f> _flow;            // 그 자리의 물의 흐름 (m/s)
        private float _time;                                            // 흐른 시간 (초)
        private float _stallTime;                                       // 끼어 있은 시간 (초). 음수이면 그만큼 더 뺀다
        private float _stallSpeed;                                      // 그때 빼는 빠르기 (m/s). 음수이면 뒤로
        private float _nudge;                                           // 모서리에서 비켜 가는 빠르기 (왼쪽이 양수, m/s)
        private float _nudgeTime;                                       // 비켜 갈 쪽을 다시 찾을 때까지 남은 시간 (초)
        private int _turnSide = 1;                                      // 마지막으로 돈 쪽. 가려는 쪽이 바로 뒤일 때 왔다 갔다 하지 않게 한다

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="store">배의 저장</param>
        /// <param name="level">그 자리의 강의 수면 높이. 강이 아니면 null</param>
        /// <param name="ground">그 자리의 땅 높이</param>
        /// <param name="isBlocked">(x, y, 수면) 에 다리나 바위가 있는가</param>
        /// <param name="flow">그 자리의 물의 흐름 (m/s)</param>
        public BoatField(BoatStore store, Func<float, float, float?> level, Func<float, float, float?> ground, Func<float, float, float, bool> isBlocked,
            Func<float, float, Vertex2f> flow)
        {
            Store = store ?? throw new ArgumentNullException(nameof(store));
            _level = level ?? throw new ArgumentNullException(nameof(level));
            _ground = ground ?? throw new ArgumentNullException(nameof(ground));
            _isBlocked = isBlocked ?? throw new ArgumentNullException(nameof(isBlocked));
            _flow = flow ?? throw new ArgumentNullException(nameof(flow));
        }

        /// <summary>배의 저장</summary>
        public BoatStore Store { get; }

        /// <summary>모든 배</summary>
        public IReadOnlyList<Boat> Boats => Store.Boats;

        /// <summary>(x, y, 가장 높은 높이) 에서 디딜 수 있는 구조물의 높이. 나루터와 이물 사이를 건너게 한다. 없으면 null</summary>
        public Func<float, float, float, float?> Deck { get; set; }

        /// <summary>
        /// 그 자리에 놓을 배를 만든다. 얕으면 뒤로 물려 본다
        /// </summary>
        /// <param name="kind">종류</param>
        /// <param name="x">겨눈 자리 X</param>
        /// <param name="y">겨눈 자리 Y</param>
        /// <param name="yaw">이물이 볼 방향 (라디안)</param>
        /// <param name="problem">놓을 수 없는 까닭. 놓을 수 있으면 null</param>
        /// <returns>놓을 배. 놓을 수 없으면 겨눈 자리에 그대로 둔 것</returns>
        public Boat Plan(BoatKind kind, double x, double y, float yaw, out string problem)
        {
            float level = _level((float)x, (float)y) ?? 0.0f;
            Boat aimed = new Boat(kind, x, y, level, yaw);
            problem = GetProblem(aimed, false, out bool isAground);
            if (!isAground) return aimed;       // 놓을 수 있거나, 물려도 풀리지 않는 까닭이다

            for (float back = SLIDE_STEP; back <= SLIDE_MAX; back += SLIDE_STEP)
            {
                Boat moved = new Boat(kind, x - Math.Cos(yaw) * back, y - Math.Sin(yaw) * back, level, yaw);
                if (GetProblem(moved, false, out _) != null) continue;
                problem = null;
                return moved;
            }
            return aimed;
        }

        /// <summary>그 자리에서 밀거나 물리지 않고 배를 댈 수 있는가. 다른 배는 보지 않는다 (놓을 때 따로 본다)</summary>
        public bool IsDockable(Boat boat) => GetProblem(boat, true, out _) == null;

        /// <summary>그 자리에서 margin 안에 배가 있는가</summary>
        public bool IsCovered(double x, double y, float margin)
        {
            for (int i = 0; i < Store.Boats.Count; i++)
                if (Store.Boats[i].Covers(x, y, margin)) return true;
            return false;
        }

        /// <summary>모든 배를 수면에 띄우고 흔든다. 매 프레임 부른다</summary>
        /// <param name="duration">지난 시간 (초)</param>
        /// <param name="center">보는 자리 (월드). 먼 배는 건너뛴다. 없으면 모두 한다</param>
        public void Update(float duration, Vertex3f? center = null)
        {
            _time += duration;
            for (int i = 0; i < Store.Boats.Count; i++)
            {
                Boat boat = Store.Boats[i];
                if (center.HasValue && Math.Abs(boat.X - center.Value.x) + Math.Abs(boat.Y - center.Value.y) > UPDATE_DISTANCE) continue;
                float phase = boat.GetHashCode() % 628 * 0.01f;       // 배마다 다르게 흔들린다
                boat.Bob = BOB_HEIGHT * (float)Math.Sin(_time * BOB_RATE + phase);
                boat.Roll = ROLL_DEGREE * (float)Math.Sin(_time * BOB_RATE * 0.73f + phase * 2.0f) - STROKE_ROLL * boat.Oar.Sway;
                Settle(boat);

                Vertex2f flow = _flow((float)boat.X, (float)boat.Y);
                float waterX = boat.VelocityX - flow.x, waterY = boat.VelocityY - flow.y;
                boat.WaterVelocity = new Vertex2f(waterX, waterY);
                boat.Travel += (float)Math.Sqrt(waterX * waterX + waterY * waterY) * duration;
            }
        }

        /// <summary>배를 한 프레임 옮긴다. 노를 잡은 배와 아직 멈추지 않은 배에 부른다</summary>
        /// <param name="boat">배</param>
        /// <param name="duration">지난 시간 (초)</param>
        /// <param name="isRowed">사공이 노를 잡고 있는가. 아니면 멈춰 선다</param>
        /// <param name="wantX">가려는 쪽 X (월드, 길이 1). 젓지 않으면 0</param>
        /// <param name="wantY">가려는 쪽 Y</param>
        public void Move(Boat boat, float duration, bool isRowed, float wantX, float wantY)
        {
            duration = Math.Min(duration, MAX_STEP);
            if (duration <= 0.0f) return;

            bool isWanted = isRowed && wantX * wantX + wantY * wantY > 0.25f;
            boat.Oar.Update(duration, isWanted ? 1.0f : 0.0f);
            Vertex2f flow = _flow((float)boat.X, (float)boat.Y);
            bool isHeld = !isRowed || (!isWanted && GetObstruction(boat, boat.X, boat.Y, boat.Yaw, TOUCH_MARGIN) > SAME);      // 뭍에 닿은 배는 젓지 않으면 떠내려가지 않는다
            if (isHeld) Brake(boat, duration);
            else Row(boat, duration, flow, isWanted, wantX, wantY);

            if (boat.IsMoving) Advance(boat, duration);
            Settle(boat);
        }

        /// <summary>그 자리에서 디딜 수 있는 배의 높이. 바닥이거나 뱃전이다. 없거나 maxTopZ 보다 높으면 null</summary>
        public float? GetSupportHeight(float x, float y, float maxTopZ)
        {
            for (int i = 0; i < Store.Boats.Count; i++)
            {
                Boat boat = Store.Boats[i];
                if (!boat.Covers(x, y, 0.0f))
                {
                    // 이물 앞의 발판. 나루터의 판과 뱃머리 사이의 틈으로 빠지지 않는다
                    if (!boat.Covers(x, y, GANGWAY)) continue;
                    boat.GetLocal(x, y, out float ahead, out float aside);
                    float edge = boat.Z + BoatHull.GetTop(BoatHull.END);
                    if (ahead > BoatHull.END && ahead <= BoatHull.END + GANGWAY && Math.Abs(aside) <= BoatHull.GetInnerHalf(BoatHull.END, BoatHull.GetTop(BoatHull.END))
                        && edge <= maxTopZ && IsDeckAhead(boat)) return edge;
                    continue;
                }

                boat.GetLocal(x, y, out float forward, out float left);
                float side = Math.Abs(left);
                if (side > BoatHull.GetOuterHalf(forward, 1.0f)) continue;

                float floor = BoatHull.GetFloor(forward);
                bool isRim = Math.Abs(forward) > BoatHull.END - BoatHull.THICK || side > BoatHull.GetInnerHalf(forward, floor);
                float top = boat.Z + (isRim ? BoatHull.GetTop(forward) : floor);
                return top <= maxTopZ ? top : (float?)null;
            }
            return null;
        }

        /// <summary>배 안에 있으면 뱃전 안쪽으로, 밖에 있으면 배 밖으로 민다. 부딪히지 않았으면 false</summary>
        /// <param name="footZ">발 높이</param>
        /// <param name="height">키 (m)</param>
        /// <param name="radius">반지름 (m)</param>
        /// <param name="stepHeight">올라설 수 있는 턱 (m)</param>
        public bool ResolveCircle(float x, float y, float footZ, float height, float radius, float stepHeight, out float resolvedX, out float resolvedY)
        {
            resolvedX = x;
            resolvedY = y;
            for (int i = 0; i < Store.Boats.Count; i++)
            {
                Boat boat = Store.Boats[i];
                if (footZ + height < boat.Z - boat.Kind.Draft || !boat.Covers(x, y, radius)) continue;

                boat.GetLocal(x, y, out float forward, out float left);
                float oldForward = forward, oldLeft = left;
                if (IsInside(boat, forward, left, footZ)) KeepInside(boat, footZ, radius, ref forward, ref left);
                else KeepOutside(boat, footZ + stepHeight, radius, ref forward, ref left);
                if (forward == oldForward && left == oldLeft) continue;

                boat.GetPlace(forward, left, out double placeX, out double placeY);
                resolvedX = (float)placeX;
                resolvedY = (float)placeY;
                return true;
            }
            return false;
        }

        /// <summary>그 발이 배 안에 있는가. 배 안에서 뛰어오른 동안도 센다</summary>
        public static bool IsAboard(Boat boat, Vertex3f foot)
        {
            boat.GetLocal(foot.x, foot.y, out float forward, out float left);
            return Math.Abs(forward) <= BoatHull.END && Math.Abs(left) <= BoatHull.GetOuterHalf(forward, 1.0f)
                && foot.z > boat.Z + BoatHull.GetFloor(forward) - STEP_TOLERANCE && foot.z < boat.Z + JUMP_ROOM;
        }

        /// <summary>그 발이 안에 있는 배. 없으면 null</summary>
        public Boat FindAboard(Vertex3f foot)
        {
            for (int i = 0; i < Store.Boats.Count; i++)
                if (IsAboard(Store.Boats[i], foot)) return Store.Boats[i];
            return null;
        }

        /// <summary>뱃전에서 reach 안에 있는 가장 가까운 배. 없으면 null</summary>
        /// <param name="boarding">올라설 자리 (월드, 배 안의 바닥)</param>
        public Boat FindNear(Vertex3f foot, float reach, float radius, out Vertex3f boarding)
        {
            const float RISE = 2.5f;        // 발과 배의 높이가 이보다 다르면 오르지 못한다 (m)
            Boat nearest = null;
            boarding = foot;
            for (int i = 0; i < Store.Boats.Count; i++)
            {
                Boat boat = Store.Boats[i];
                if (Math.Abs(boat.Z - foot.z) > RISE || !boat.Covers(foot.x, foot.y, reach)) continue;

                boat.GetLocal(foot.x, foot.y, out float forward, out float left);
                float end = BoatHull.END - BoatHull.THICK - radius;
                float inForward = Math.Max(-end, Math.Min(end, forward));
                float half = BoatHull.GetInnerHalf(inForward, BoatHull.GetFloor(inForward)) - radius;
                float inLeft = Math.Max(-half, Math.Min(half, left));
                float gapX = Math.Max(0.0f, Math.Abs(forward) - BoatHull.END), gapY = Math.Max(0.0f, Math.Abs(left) - BoatHull.GetOuterHalf(forward, 1.0f));
                float gap = (float)Math.Sqrt(gapX * gapX + gapY * gapY);
                if (gap > reach) continue;

                reach = gap;
                nearest = boat;
                boat.GetPlace(inForward, inLeft, out double x, out double y);
                boarding = new Vertex3f((float)x, (float)y, boat.Z + BoatHull.GetFloor(inForward));
            }
            return nearest;
        }

        /// <summary>시선이 처음 닿는 배. 없으면 null</summary>
        /// <param name="from">시선의 시작</param>
        /// <param name="forward">시선의 방향 (길이 1)</param>
        /// <param name="reach">닿는 거리 (m)</param>
        public Boat Pick(Vertex3f from, Vertex3f forward, float reach)
        {
            const float STEP = 0.25f;       // 시선을 따라 살피는 간격 (m)
            const float TOP = 0.9f;         // 뱃전 위로 이만큼까지 배로 본다 (m)
            for (float t = STEP; t < reach; t += STEP)
            {
                float x = from.x + forward.x * t, y = from.y + forward.y * t, z = from.z + forward.z * t;
                for (int i = 0; i < Store.Boats.Count; i++)
                {
                    Boat boat = Store.Boats[i];
                    if (z >= boat.Z - boat.Kind.Draft && z <= boat.Z + TOP && boat.Covers(x, y, 0.0f)) return boat;
                }
            }
            return null;
        }

        /// <summary>그 배를 놓을 수 없는 까닭. 놓을 수 있으면 null</summary>
        /// <param name="isAground">뭍에 가깝거나 얕아서인가. 그러면 뒤로 물려 볼 수 있다</param>
        private string GetProblem(Boat boat, bool isAlone, out bool isAground)
        {
            isAground = false;
            string shallow = null;
            for (int i = 0; i < ALONG_COUNT; i++)
            {
                for (int k = 0; k < ACROSS_COUNT; k++)
                {
                    float forward = (i / (float)(ALONG_COUNT - 1) - 0.5f) * boat.Kind.Length;
                    float left = (k / (float)(ACROSS_COUNT - 1) - 0.5f) * boat.Kind.Width * SIDE_REACH;
                    boat.GetPlace(forward, left, out double x, out double y);
                    float? level = _level((float)x, (float)y);
                    float? ground = _ground((float)x, (float)y);
                    if (!ground.HasValue) return "지형 높이가 없음";
                    if (_isBlocked((float)x, (float)y, level ?? boat.Z)) return "다리나 바위가 있음";
                    for (int other = 0; !isAlone && other < Store.Boats.Count; other++)
                        if (Store.Boats[other].Covers(x, y, BOAT_GAP)) return "다른 배가 있음";

                    // 들린 이물 밑은 앞으로 갈수록 얕아도 되고, 맨 끝은 뭍에 얹힌다
                    float rise = (forward - (boat.Kind.Length * 0.5f - BOW_RISE)) / BOW_RISE;
                    if (rise > 0.0f)
                    {
                        float deep = boat.Kind.Draft + DEPTH_MARGIN;
                        if (ground.Value > (level ?? boat.Z) - deep + (deep + BOW_BOTTOM) * rise) shallow = "이물이 뭍에 걸림";
                    }
                    else if (!level.HasValue) shallow = "강이 아님";
                    else if (level.Value - ground.Value < boat.Kind.Draft + DEPTH_MARGIN) shallow = "물이 얕음";
                }
            }
            isAground = shallow != null;
            return shallow;
        }

        /// <summary>노로 만드는 빠르기. 물에 대한 빠르기를 이물 쪽과 옆으로 나누어 다룬다</summary>
        private void Row(Boat boat, float duration, Vertex2f flow, bool isWanted, float wantX, float wantY)
        {
            float cos = (float)Math.Cos(boat.Yaw), sin = (float)Math.Sin(boat.Yaw);
            float waterX = boat.VelocityX - flow.x, waterY = boat.VelocityY - flow.y;
            float ahead = waterX * cos + waterY * sin, side = waterY * cos - waterX * sin;

            float speed = 0.0f, spin = 0.0f, angle = 0.0f;
            if (isWanted)
            {
                angle = (float)(Math.Atan2(wantY * cos - wantX * sin, wantX * cos + wantY * sin) * 180.0 / Math.PI);
                if (Math.Abs(angle) > 165.0f) angle = Math.Abs(angle) * _turnSide;       // 바로 뒤에서는 돌던 쪽으로 마저 돈다
                else if (Math.Abs(angle) > 5.0f) _turnSide = Math.Sign(angle);
                spin = Math.Max(-TURN_SPEED, Math.Min(TURN_SPEED, angle * TURN_GAIN)) * (float)(Math.PI / 180.0);
                speed = Math.Abs(angle) > BACK_ANGLE ? -BACK_SPEED : ROW_SPEED * Math.Max(0.15f, (float)Math.Cos(angle * Math.PI / 180.0));
            }

            // 기둥이나 뭍에 모서리가 걸려 돌지도 가지도 못하면 가려던 것의 반대쪽으로 잠깐 뺀다
            bool isStalled = Math.Abs(angle) > STALL_ANGLE && boat.VelocityX * boat.VelocityX + boat.VelocityY * boat.VelocityY < STALL_SPEED * STALL_SPEED && Math.Abs(boat.Spin) < STALL_SPEED;
            if (_stallTime < 0.0f || isStalled) _stallTime += duration;
            else _stallTime = 0.0f;
            if (_stallTime > STALL_TIME)
            {
                _stallTime = -STALL_BACK;
                _stallSpeed = speed < 0.0f ? ROW_SPEED * 0.6f : -BACK_SPEED;
            }
            if (_stallTime < 0.0f && isWanted) speed = _stallSpeed;

            ahead += (speed - ahead) * Follow(duration, isWanted ? ROW_TIME : GLIDE_TIME);
            _nudgeTime -= duration;
            if (!isWanted || speed <= 0.0f) _nudge = 0.0f;
            else if (_nudgeTime <= 0.0f)
            {
                _nudge = GetNudge(boat);
                _nudgeTime = NUDGE_TIME;
            }
            side -= side * Follow(duration, SIDE_TIME);
            if (_nudge != 0.0f)
            {
                // 걸린 채로 밀면 모서리를 벗어나지 못한다. 조금 물러나며 옆으로 간다
                ahead = -NUDGE_SPEED * 0.5f;
                side = _nudge;
            }
            boat.Spin += (spin - boat.Spin) * Follow(duration, TURN_TIME);
            boat.VelocityX = flow.x + ahead * cos - side * sin;
            boat.VelocityY = flow.y + ahead * sin + side * cos;
        }

        /// <summary>
        /// 곧장 나아가려는데 말뚝이나 바위의 모서리에 조금 걸렸을 때, 비켜 가는 빠르기 (왼쪽이 양수, m/s). 삿대로 미는 셈이다
        /// - 뭍이나 나루터에 바로 대었으면 0 이다
        /// </summary>
        private float GetNudge(Boat boat)
        {
            const float STEP = 0.2f;        // 옆으로 살피는 간격 (m)
            const float FORWARD = 0.15f;    // 비킨 뒤 이만큼 나아갈 수 있어야 한다 (m)
            float cos = (float)Math.Cos(boat.Yaw), sin = (float)Math.Sin(boat.Yaw);
            if (boat.VelocityX * boat.VelocityX + boat.VelocityY * boat.VelocityY > NUDGE_SPEED * NUDGE_SPEED * 1.5f || IsLandingAhead(boat)) return 0.0f;

            if (GetObstruction(boat, boat.X + cos * FORWARD, boat.Y + sin * FORWARD, boat.Yaw, MOVE_MARGIN) <= SAME) return 0.0f;     // 걸리지 않았다
            for (float side = STEP; side <= NUDGE_REACH; side += STEP)
                for (int sign = -1; sign <= 1; sign += 2)
                    if (GetObstruction(boat, boat.X + cos * FORWARD - sin * side * sign, boat.Y + sin * FORWARD + cos * side * sign, boat.Yaw, MOVE_MARGIN) <= SAME) return NUDGE_SPEED * sign;
            return 0.0f;
        }

        /// <summary>서서히 멈춘다</summary>
        private static void Brake(Boat boat, float duration)
        {
            float keep = 1.0f - Follow(duration, STOP_TIME);
            boat.VelocityX *= keep;
            boat.VelocityY *= keep;
            boat.Spin *= keep;
            if (Math.Abs(boat.Spin) > STOP_SPEED || boat.VelocityX * boat.VelocityX + boat.VelocityY * boat.VelocityY > STOP_SPEED * STOP_SPEED) return;

            boat.VelocityX = boat.VelocityY = boat.Spin = 0.0f;
        }

        /// <summary>빠르기만큼 옮긴다. 막히면 비스듬히 미끄러지거나, 돌기만 하거나, 멈춘다</summary>
        private void Advance(Boat boat, float duration)
        {
            float moveX = boat.VelocityX * duration, moveY = boat.VelocityY * duration, turn = boat.Spin * duration;
            float limit = GetObstruction(boat, boat.X, boat.Y, boat.Yaw, MOVE_MARGIN) + SAME;
            if (TryPlace(boat, moveX, moveY, turn, limit)) return;

            float usedTurn = turn;
            bool isPlaced = TryPlace(boat, moveX, moveY, 0.0f, limit);
            bool isShoal = TryGetSlope(boat, moveX, moveY, turn, out float outX, out float outY);
            if (isPlaced) usedTurn = 0.0f;
            else if (isShoal || TryGetWall(boat, moveX, moveY, turn, out outX, out outY))
            {
                // 얕아지는 쪽이나 기둥 쪽으로 가려던 만큼만 뺀다. 그래서 뭍에 머리를 대고 저으면 가만히 있고, 비스듬하면 물가를 따라간다
                float into = Math.Min(0.0f, moveX * outX + moveY * outY);
                moveX -= outX * into;
                moveY -= outY * into;
                if (isShoal)
                {
                    // 바닥이 쓸리는 만큼 느려진다. 뭍에 거의 바로 대고 저으면 멈춰 있다
                    float slide = (float)Math.Sqrt(moveX * moveX + moveY * moveY);
                    float keep = slide > 0.0f ? Math.Max(0.0f, 1.0f + into * SHOAL_FRICTION / slide) : 0.0f;
                    moveX *= keep;
                    moveY *= keep;
                }
                isPlaced = TryPlace(boat, moveX, moveY, turn, limit);
                if (!isPlaced)
                {
                    // 돌면서 모서리가 나아간 만큼 몸을 뗀다 (삿대로 밀어내는 셈). 그래야 다리나 뭍에 붙은 채로도 돌 수 있다
                    float push = Math.Min(PUSH_LIMIT * duration, Math.Abs(turn) * boat.Kind.Length * 0.5f);
                    isPlaced = push > 0.0f && TryPlace(boat, moveX + outX * push, moveY + outY * push, turn, limit);
                }
                if (!isPlaced)
                {
                    usedTurn = 0.0f;
                    isPlaced = TryPlace(boat, moveX, moveY, 0.0f, limit);
                }
            }
            if (!isPlaced && boat.VelocityX * boat.VelocityX + boat.VelocityY * boat.VelocityY > 0.0f)
            {
                // 모서리에 걸렸다. 30, 55, 80도 비껴 본다. 돌던 쪽을 먼저 본다
                for (int i = 0; i < 6 && !isPlaced; i++)
                {
                    double angle = (30.0 + i / 2 * 25.0) * (i % 2 == 0 ? _turnSide : -_turnSide) * Math.PI / 180.0;
                    float cos = (float)Math.Cos(angle), sin = (float)Math.Sin(angle);
                    float slideX = (moveX * cos - moveY * sin) * cos, slideY = (moveX * sin + moveY * cos) * cos;
                    for (int withTurn = 1; withTurn >= 0 && !isPlaced; withTurn--)
                    {
                        usedTurn = turn * withTurn;
                        isPlaced = TryPlace(boat, slideX, slideY, usedTurn, limit);
                    }
                    if (!isPlaced) continue;
                    moveX = slideX;
                    moveY = slideY;
                }
            }
            if (!isPlaced)
            {
                moveX = moveY = 0.0f;
                usedTurn = TryPlace(boat, 0.0f, 0.0f, turn, limit) ? turn : 0.0f;
            }
            boat.VelocityX = moveX / duration;
            boat.VelocityY = moveY / duration;
            boat.Spin = usedTurn / duration;
        }

        /// <summary>옮긴 자리가 지금보다 더 막히지 않으면 옮기고 true</summary>
        private bool TryPlace(Boat boat, float moveX, float moveY, float turn, float limit)
        {
            if (GetObstruction(boat, boat.X + moveX, boat.Y + moveY, boat.Yaw + turn, MOVE_MARGIN) > limit) return false;

            boat.X += moveX;
            boat.Y += moveY;
            boat.Yaw = (float)Math.IEEERemainder(boat.Yaw + turn, 2.0 * Math.PI);
            return true;
        }

        /// <summary>옮기려던 자리에서 물이 깊어지는 쪽 (길이 1). 얕아서 막힌 것이 아니면 false</summary>
        private bool TryGetSlope(Boat boat, float moveX, float moveY, float turn, out float outX, out float outY)
        {
            const float REACH = 0.05f;      // 둘레를 재는 거리 (m)
            const float FLAT = 1.0e-3f;     // 이보다 차이가 작으면 방향을 알 수 없다 (m)
            double x = boat.X + moveX, y = boat.Y + moveY;
            float yaw = boat.Yaw + turn;
            outX = GetObstruction(boat, x - REACH, y, yaw, MOVE_MARGIN) - GetObstruction(boat, x + REACH, y, yaw, MOVE_MARGIN);
            outY = GetObstruction(boat, x, y - REACH, yaw, MOVE_MARGIN) - GetObstruction(boat, x, y + REACH, yaw, MOVE_MARGIN);
            float length = (float)Math.Sqrt(outX * outX + outY * outY);
            if (length < FLAT || length >= BLOCK_COST) return false;      // 막힌 곳의 수가 바뀌면 바위의 모서리이다

            outX /= length;
            outY /= length;
            return true;
        }

        /// <summary>옮기려던 자리에서 배 둘레에 닿는 기둥이나 바위의 바깥쪽 (길이 1). 닿는 것이 없으면 false</summary>
        private bool TryGetWall(Boat boat, float moveX, float moveY, float turn, out float outX, out float outY)
        {
            const float REACH = 0.4f;       // 닿은 곳의 둘레를 살피는 거리 (m)
            const int AROUND = 8;           // 둘레를 살피는 수
            outX = outY = 0.0f;
            Boat moved = new Boat(boat.Kind, boat.X + moveX, boat.Y + moveY, boat.Z, boat.Yaw + turn);
            for (int i = 0; i < ALONG_COUNT; i++)
            {
                float forward = (i / (float)(ALONG_COUNT - 1) - 0.5f) * boat.Kind.Length;
                for (int side = -1; side <= 1; side++)
                {
                    moved.GetPlace(forward, side * BoatHull.GetOuterHalf(forward, 1.0f), out double x, out double y);
                    if (!IsWall(boat, (float)x, (float)y)) continue;

                    for (int k = 0; k < AROUND; k++)
                    {
                        double angle = k * 2.0 * Math.PI / AROUND;
                        float dx = (float)Math.Cos(angle), dy = (float)Math.Sin(angle);
                        if (IsWall(boat, (float)x + dx * REACH, (float)y + dy * REACH)) continue;
                        outX += dx;
                        outY += dy;
                    }
                }
            }
            float length = (float)Math.Sqrt(outX * outX + outY * outY);
            if (length < 0.5f) return false;

            outX /= length;
            outY /= length;
            return true;
        }

        private bool IsWall(Boat boat, float x, float y) => _isBlocked(x, y, _level(x, y) ?? boat.Z) || IsInOther(boat, x, y);

        /// <summary>그 자리에 있을 때 배 둘레가 막힌 정도. 얕은 깊이의 합(m)이고, 막히지 않으면 0 이다</summary>
        private float GetObstruction(Boat boat, double x, double y, float yaw, float margin)
        {
            double cos = Math.Cos(yaw), sin = Math.Sin(yaw);
            float total = 0.0f, length = boat.Kind.Length, deep = boat.Kind.Draft + margin;
            for (int i = 0; i < ALONG_COUNT; i++)
            {
                float forward = (i / (float)(ALONG_COUNT - 1) - 0.5f) * length;
                float half = BoatHull.GetOuterHalf(forward, 1.0f);
                bool isEnd = i == 0 || i == ALONG_COUNT - 1;
                for (int k = 0; k < 3; k++)
                {
                    if (k == 1 && !isEnd) continue;      // 속은 둘레가 막아 준다
                    float left = (k - 1) * half;
                    float px = (float)(x + forward * cos - left * sin), py = (float)(y + forward * sin + left * cos);
                    float? ground = _ground(px, py);
                    float? level = _level(px, py);
                    float water = level ?? boat.Z;
                    if (!ground.HasValue || _isBlocked(px, py, water) || IsInOther(boat, px, py))
                    {
                        total += BLOCK_COST;
                        continue;
                    }
                    float rise = Math.Max(0.0f, (forward - (length * 0.5f - BOW_RISE)) / BOW_RISE);
                    float highest = water - deep + (deep + BOW_BOTTOM - margin) * rise;
                    total += Math.Max(0.0f, ground.Value - highest);
                }
            }
            return total;
        }

        private bool IsInOther(Boat boat, float x, float y)
        {
            for (int i = 0; i < Store.Boats.Count; i++)
                if (Store.Boats[i] != boat && Store.Boats[i].Covers(x, y, 0.05f)) return true;
            return false;
        }

        /// <summary>배를 그 자리의 수면에 맞춘다. 수면을 모르는 먼 곳에서는 그대로 둔다</summary>
        private void Settle(Boat boat)
        {
            float? here = _level((float)boat.X, (float)boat.Y);
            if (!here.HasValue) return;

            boat.Z = here.Value;
            float half = boat.Kind.Length * 0.35f;
            boat.GetPlace(half, 0.0f, out double x, out double y);
            float front = _level((float)x, (float)y) ?? here.Value;
            boat.GetPlace(-half, 0.0f, out x, out y);
            float rear = _level((float)x, (float)y) ?? here.Value;
            float pitch = (float)(Math.Atan2(front - rear, half * 2.0f) * 180.0 / Math.PI);
            boat.Pitch = Math.Max(-PITCH_LIMIT, Math.Min(PITCH_LIMIT, pitch));
        }

        private static bool IsInside(Boat boat, float forward, float left, float footZ)
        {
            float floor = BoatHull.GetFloor(forward);
            return Math.Abs(forward) <= BoatHull.END && Math.Abs(left) <= BoatHull.GetInnerHalf(forward, floor) && footZ > boat.Z + floor - STEP_TOLERANCE;
        }

        private void KeepInside(Boat boat, float footZ, float radius, ref float forward, ref float left)
        {
            if (footZ >= boat.Z + BoatHull.GetTop(forward) - 0.02f && footZ > boat.Z + BoatHull.GetTop(0.0f) - 0.02f) return;      // 뱃전 위로 뛰어올랐다

            float end = BoatHull.END - BoatHull.THICK - radius;
            forward = Math.Max(-end, forward);
            if (forward > end && !IsLandingAhead(boat)) forward = end;
            float half = BoatHull.GetInnerHalf(forward, BoatHull.GetFloor(forward)) - radius;
            left = Math.Max(-half, Math.Min(half, left));
        }

        /// <summary>이물 앞이 뭍이거나 걸어서 내릴 만큼 얕은가</summary>
        public bool IsLandingAhead(Boat boat)
        {
            if (IsDeckAhead(boat)) return true;
            boat.GetPlace(BoatHull.END + LANDING_REACH, 0.0f, out double x, out double y);
            float? ground = _ground((float)x, (float)y);
            return ground.HasValue && ground.Value > boat.Z - LANDING_DEPTH;
        }

        /// <summary>아직 있는 배인가. 지웠으면 false</summary>
        public bool Contains(Boat boat)
        {
            for (int i = 0; i < Store.Boats.Count; i++)
                if (Store.Boats[i] == boat) return true;
            return false;
        }

        /// <summary>배 밖의 한 자리에서 디딜 높이. 땅과 나루터의 판 가운데 높은 쪽이다. 지형이 없으면 null</summary>
        /// <param name="forward">이물 쪽 자리 (배의 좌표, m)</param>
        /// <param name="left">왼쪽 자리 (m)</param>
        public float? GetShoreHeight(Boat boat, float forward, float left)
        {
            boat.GetPlace(forward, left, out double x, out double y);
            float? ground = _ground((float)x, (float)y);
            float? deck = Deck?.Invoke((float)x, (float)y, boat.Z + GANGWAY_RISE);
            return ground.HasValue && deck.HasValue ? Math.Max(ground.Value, deck.Value) : ground;
        }

        /// <summary>이물 바로 앞에 건너갈 수 있는 판(나루터, 다리)이 있는가</summary>
        private bool IsDeckAhead(Boat boat)
        {
            if (Deck == null) return false;
            // 이물은 너비가 있으므로 가운데가 조금 비껴 대어도 건너갈 수 있게 양옆도 본다
            for (float reach = 0.25f; reach <= GANGWAY + 0.01f; reach += 0.35f)
            {
                for (int side = -1; side <= 1; side++)
                {
                    boat.GetPlace(BoatHull.END + reach, side * GANGWAY_SIDE, out double x, out double y);
                    float? top = Deck((float)x, (float)y, boat.Z + GANGWAY_RISE);
                    if (top.HasValue && top.Value > boat.Z) return true;
                }
            }
            return false;
        }

        private static void KeepOutside(Boat boat, float reachZ, float radius, ref float forward, ref float left)
        {
            float at = Math.Max(-BoatHull.END, Math.Min(BoatHull.END, forward));
            if (boat.Z + BoatHull.GetTop(at) <= reachZ) return;      // 넘어설 수 있는 높이이다

            float overEnd = BoatHull.END + radius - Math.Abs(forward), overSide = BoatHull.GetOuterHalf(at, 1.0f) + radius - Math.Abs(left);
            if (overEnd <= 0.0f || overSide <= 0.0f) return;
            if (overSide <= overEnd) left += left < 0.0f ? -overSide : overSide;
            else forward += forward < 0.0f ? -overEnd : overEnd;
        }

        private static float Follow(float duration, float time) => 1.0f - (float)Math.Exp(-duration / time);
    }
}
