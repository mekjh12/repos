using OpenGL;
using System;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>
    /// # 모든 배 (BoatField)
    /// 물에 띄우기, 놓을 수 있는지 살피기, 겨눈 배 찾기
    ///
    /// ## 놓는 자리
    /// - 배 밑의 여러 곳에서 물의 깊이를 잰다. 이물 끝은 강가에 얹혀도 된다
    /// - 겨눈 자리가 얕으면 배를 뒤로 조금씩 물려 본다. 그래서 강가를 보고 놓으면 이물이 뭍에 닿는다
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
        private const float PITCH_LIMIT = 1.5f;         // 물의 비탈을 따라 기우는 각의 한도 (도)
        private const int ALONG_COUNT = 13;             // 배 밑을 길이 방향으로 재는 수 (0.7 m 마다. 좁은 기둥과 징검돌이 사이로 빠지지 않게)
        private const int ACROSS_COUNT = 5;             // 너비 방향으로 재는 수
        private const float SIDE_REACH = 0.9f;          // 재는 너비 (배의 너비에 대한 비율)
        private const float BOW_RISE = 2.2f;            // 이물 끝에서 이 길이는 밑판이 들려 있어 얕아도 된다 (m)


        private readonly Func<float, float, float?> _level;             // 강의 수면 높이. 강이 아니면 null
        private readonly Func<float, float, float?> _ground;            // 땅의 높이
        private readonly Func<float, float, float, bool> _isBlocked;    // 그 자리의 수면에 다리나 바위가 있는가
        private float _time;                                            // 흐른 시간 (초)

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="store">배의 저장</param>
        /// <param name="level">그 자리의 강의 수면 높이. 강이 아니면 null</param>
        /// <param name="ground">그 자리의 땅 높이</param>
        /// <param name="isBlocked">(x, y, 수면) 에 다리나 바위가 있는가</param>
        public BoatField(BoatStore store, Func<float, float, float?> level, Func<float, float, float?> ground, Func<float, float, float, bool> isBlocked)
        {
            Store = store ?? throw new ArgumentNullException(nameof(store));
            _level = level ?? throw new ArgumentNullException(nameof(level));
            _ground = ground ?? throw new ArgumentNullException(nameof(ground));
            _isBlocked = isBlocked ?? throw new ArgumentNullException(nameof(isBlocked));
        }

        /// <summary>배의 저장</summary>
        public BoatStore Store { get; }

        /// <summary>모든 배</summary>
        public IReadOnlyList<Boat> Boats => Store.Boats;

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
            problem = GetProblem(aimed, out bool isAground);
            if (!isAground) return aimed;       // 놓을 수 있거나, 물려도 풀리지 않는 까닭이다

            for (float back = SLIDE_STEP; back <= SLIDE_MAX; back += SLIDE_STEP)
            {
                Boat moved = new Boat(kind, x - Math.Cos(yaw) * back, y - Math.Sin(yaw) * back, level, yaw);
                if (GetProblem(moved, out _) != null) continue;
                problem = null;
                return moved;
            }
            return aimed;
        }

        /// <summary>모든 배를 수면에 띄우고 흔든다. 매 프레임 부른다</summary>
        /// <param name="duration">지난 시간 (초)</param>
        public void Update(float duration)
        {
            _time += duration;
            for (int i = 0; i < Store.Boats.Count; i++)
            {
                Boat boat = Store.Boats[i];
                float phase = (float)(boat.X * 0.37 + boat.Y * 0.61);       // 배마다 다르게 흔들린다
                boat.Bob = BOB_HEIGHT * (float)Math.Sin(_time * BOB_RATE + phase);
                boat.Roll = ROLL_DEGREE * (float)Math.Sin(_time * BOB_RATE * 0.73f + phase * 2.0f);

                float half = boat.Kind.Length * 0.35f;
                boat.GetPlace(0.0f, 0.0f, out double x, out double y);
                float? here = _level((float)x, (float)y);
                if (!here.HasValue) continue;       // 먼 곳은 마지막 값 그대로

                boat.Z = here.Value;
                boat.GetPlace(half, 0.0f, out x, out y);
                float front = _level((float)x, (float)y) ?? here.Value;
                boat.GetPlace(-half, 0.0f, out x, out y);
                float rear = _level((float)x, (float)y) ?? here.Value;
                float pitch = (float)(Math.Atan2(front - rear, half * 2.0f) * 180.0 / Math.PI);
                boat.Pitch = Math.Max(-PITCH_LIMIT, Math.Min(PITCH_LIMIT, pitch));
            }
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
        private string GetProblem(Boat boat, out bool isAground)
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
                    for (int other = 0; other < Store.Boats.Count; other++)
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
    }
}
