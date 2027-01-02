using OpenGL;
using System;
using System.Runtime.CompilerServices;
using ZetaExt;
using static Animate.SwayMath;

namespace Animate
{
    /// <summary>
    /// # 도포 자락의 흔들림
    /// 허리에 늘어뜨린 자락 뼈 60개(둘레 12줄, 줄마다 5마디)를 매 프레임 계산해서 돌린다
    /// > 모션 파일에는 자락 뼈가 없다. 어떤 모션이든 따로 만들 것이 없다
    ///
    /// ## 동작
    /// 1. 골반에서 허리의 열두 점을 잡는다. 이 점들은 골반에 붙어 있다
    /// 2. 아래의 점 60개를 중력, 바람, 몸이 나아가는 빠르기로 움직인다. 그래서 몸보다 늦게 따라온다
    /// 3. 옆과 위아래의 점끼리 모양을 나누어 가진다. 한 곳이 꺾이지 않고 둥글게 휜다
    /// 4. 마디의 길이와 이웃한 줄의 간격을 지킨다
    /// 5. 허벅지와 종아리를 기둥으로 보고, 속에 든 점을 밖으로 민다
    /// 6. 점을 이어 뼈의 방향을 정하고 애니메이터에 덮어쓴다
    ///
    /// ## 바람
    /// - 천은 바람을 **겉면으로** 받는다. 바람을 마주 보는 쪽은 눌리고, 나란한 쪽은 미끄러져 지나간다
    /// - 물결이 바람을 따라 자락을 타고 흘러간다. 허리에서는 작고 밑단으로 갈수록 크다
    ///
    /// ---
    /// ! 애니메이터와 발 배치 IK 가 다리와 골반을 정한 **뒤에** `Update` 를 불러야 한다
    /// > 점은 캐릭터의 자리를 원점으로 하는 좌표(축은 월드)로 둔다. 월드 좌표로 두면 수천 m 밖에서 반올림 때문에 떤다
    /// > 자락 뼈(`hem_줄_마디`)가 없는 모델에서는 `IsAvailable` 이 false 이고 아무것도 하지 않는다
    /// </summary>
    public sealed class HemSway
    {
        private const int COLUMNS = 12;                         // 둘레의 줄 수 (앞에서 왼쪽으로 돈다)
        private const int ROWS = 5;                             // 한 줄의 마디 수
        private const int NODES = ROWS + 1;                     // 한 줄의 점 수. 0번은 골반에 붙은 허리의 점이다
        private const int LEG_PARTS = 4;                        // 다리 기둥의 수 (왼 허벅지, 왼 종아리, 오른 허벅지, 오른 종아리)
        private const string HIP_BONE = "mixamorig_Hips";       // 허리의 점이 붙는 뼈
        private const float STEP_TIME = 1.0f / 90.0f;           // 한 번에 푸는 가장 긴 시간 (초)
        private const int MAX_STEPS = 4;                        // 한 프레임에 나눠 푸는 가장 많은 횟수
        private const float FINE_DISTANCE = 10.0f;              // 카메라에서 이보다 멀면 한 프레임에 한 번만 푼다 (m)
        private const float REST_DISTANCE = 45.0f;              // 이보다 멀면 풀지 않고 본래 모양으로 둔다 (m)
        private const float COARSE_REST_DISTANCE = 25.0f;       // `IsCoarse` 일 때의 `REST_DISTANCE` (m)
        private const float LONG_PAUSE = 0.5f;                  // 이보다 오래 쉬었으면 처음 자리에서 다시 시작한다 (초)
        private const int ITERATIONS = 4;                       // 한 번 풀 때 길이와 충돌을 맞추는 횟수
        private const int COARSE_ITERATIONS = 2;                // `IsCoarse` 일 때의 `ITERATIONS`
        private const float GRAVITY = 9.8f;                     // 중력 (m/s^2)
        private const float AIR_PUSH = 6.0f;                    // 겉면을 마주 미는 공기를 따라가는 정도 (1/초). 클수록 바람에 잘 부푼다
        private const float AIR_SLIDE = 1.3f;                   // 겉면을 스치는 공기를 따라가는 정도 (1/초). 작을수록 오래 흔들린다
        private const float SHAPE_PULL_TOP = 3.0f;              // 허리에서 본래의 모양으로 돌아가려는 정도 (1/초)
        private const float SHAPE_PULL_HEM = 0.6f;              // 밑단에서 본래의 모양으로 돌아가려는 정도 (1/초). 밑단이 더 자유롭다
        private const float BEND_RING = 5.0f;                   // 옆의 줄과 모양을 나누어 가지는 정도 (1/초). 클수록 둘레가 둥글게 휜다
        private const float BEND_DOWN = 4.0f;                   // 위아래의 마디와 모양을 나누어 가지는 정도 (1/초). 클수록 뻣뻣한 천이다
        private const float RIPPLE = 2.2f;                      // 물결의 세기 (바람의 빠르기에 대한 비율)
        private const float RIPPLE_CALM = 0.10f;                // 바람이 없을 때에도 남는 물결 (m/s)
        private const float RIPPLE_RATE = 1.6f;                 // 물결이 흐르는 빠르기 (바람 1 m/s 마다 라디안/초)
        private const float RIPPLE_RATE_CALM = 1.8f;            // 바람이 없을 때 물결이 흐르는 빠르기 (라디안/초)
        private const float RIPPLE_ALONG = 6.0f;                // 바람을 따라 늘어선 물결의 촘촘함 (라디안/m)
        private const float RIPPLE_DOWN = 5.0f;                 // 아래로 늘어선 물결의 촘촘함 (라디안/m)
        private const float LYING_PULL = 40.0f;                 // 눕거나 구를 때 본래의 모양으로 돌아가려는 정도 (1/초)
        private const float LYING_START = 0.30f;                // 골반이 70도 넘게 기울면 누운 것으로 보기 시작한다 (기울기의 코사인)
        private const float LYING_RANGE = 0.35f;                // 다 누운 것으로 볼 때까지의 폭 (코사인)
        private const float MAX_POINT_SPEED = 5.0f;             // 점의 빠르기의 한계 (m/s)
        private const float KICK = 0.4f;                        // 다리에 밀리거나 길이를 맞춘 몫 가운데 빠르기로 남는 비율. 작을수록 덜 튄다
        private const float RING_MIN = 0.55f;                   // 이웃한 줄의 가장 좁은 간격 (본래 간격의 비율)
        private const float RING_MAX = 1.25f;                   // 이웃한 줄의 가장 넓은 간격 (본래 간격의 비율)
        private const float THIGH_TOP_RADIUS = 0.108f;          // 허벅지 위쪽의 반지름 (바지 포함, m)
        private const float KNEE_RADIUS = 0.090f;               // 무릎의 반지름 (바지 포함, m)
        private const float ANKLE_RADIUS = 0.076f;              // 발목의 반지름 (바지 포함, m)
        private const float SAMPLE_REACH = 0.030f;              // 살피는 점 사이로 다리가 빠지지 않게 기둥을 옆으로 넓히는 폭 (m)
        private const float MAX_PUSH = 0.06f;                   // 한 번에 미는 가장 긴 거리 (m)
        private const float PASS_RATIO = 0.5f;                  // 기둥의 반대쪽으로 이만큼 지나온 점은 그쪽으로 내보낸다 (반지름의 비율)
        private const float GROUND_GAP = 0.03f;                 // 땅에서 띄우는 높이 (m)
        private const float GUST_RATE = 1.7f;                   // 바람이 세졌다 약해지는 빠르기 (라디안/초)

        private readonly Bone[] _bones = new Bone[COLUMNS * ROWS];          // 자락 뼈 (줄 * ROWS + 마디)
        private readonly Bone _hip;                                         // 골반 뼈
        private readonly Bone[] _legs = new Bone[LEG_PARTS];                // 다리 기둥의 위쪽 뼈
        private readonly Bone[] _legEnds = new Bone[LEG_PARTS];             // 다리 기둥의 아래쪽 뼈
        private readonly Vertex3f[] _bind = new Vertex3f[COLUMNS * NODES];  // 본래 모양의 점 (골반 뼈의 공간)
        private readonly Matrix4x4f[] _toBind = new Matrix4x4f[COLUMNS * ROWS];         // 본래 모양의 마디 틀에서 바인드 뼈로 가는 변환
        private readonly Vertex3f[] _outward = new Vertex3f[COLUMNS * LEG_PARTS];       // 줄마다 바깥쪽 (다리 뼈의 공간)
        private readonly float[] _ringRest = new float[COLUMNS * NODES];    // 다음 줄까지의 본래 간격 (m)
        private readonly Vertex3f[] _points = new Vertex3f[COLUMNS * NODES];    // 지금의 점 (캐릭터 기준, m)
        private readonly Vertex3f[] _before = new Vertex3f[COLUMNS * NODES];    // 이번에 풀기 전의 점
        private readonly Vertex3f[] _free = new Vertex3f[COLUMNS * NODES];      // 길이와 충돌을 맞추기 전의 점
        private readonly Vertex3f[] _offsets = new Vertex3f[COLUMNS * NODES];   // 본래 모양에서 벗어난 만큼 (재사용)
        private readonly Vertex3f[] _targets = new Vertex3f[COLUMNS * NODES];   // 이번에 풀 때의 본래 모양 (재사용)
        private readonly Vertex3f[] _speeds = new Vertex3f[COLUMNS * NODES];    // 점의 빠르기 (m/s)
        private readonly Vertex3f[] _shape = new Vertex3f[COLUMNS * NODES];     // 골반을 따라온 본래 모양 (캐릭터 기준, m)
        private readonly Vertex3f[] _shapeBefore = new Vertex3f[COLUMNS * NODES];   // 지난 프레임의 `_shape`
        private readonly LegPart[] _parts = new LegPart[LEG_PARTS];         // 지금의 다리 기둥
        private readonly LegPart[] _partsBefore = new LegPart[LEG_PARTS];   // 지난 프레임의 다리 기둥
        private readonly Vertex3f[] _sides = new Vertex3f[COLUMNS * LEG_PARTS];         // 줄마다 바깥쪽 (월드의 축)
        private float _segment;                                             // 마디의 길이 (m)
        private readonly BodyDrift _drift = new BodyDrift();                // 몸이 나아가는 빠르기와 가속도
        private float _time;                                                // 바람의 시계 (초)
        private float _ripple;                                              // 물결이 흘러온 만큼 (라디안)
        private bool _hasPoints;                                            // 점이 자리를 잡았는가

        /// <summary>
        /// 다리 기둥 하나
        /// </summary>
        private struct LegPart
        {
            public Vertex3f Top;        // 위 끝 (캐릭터 기준, m)
            public Vertex3f Bottom;     // 아래 끝 (캐릭터 기준, m)
        }

        /// <summary>
        /// 자락 뼈 60개와 다리 뼈가 모두 있는가
        /// </summary>
        public bool IsAvailable { get; }

        /// <summary>
        /// 바람의 빠르기 (월드, m/s). 세졌다 약해지는 것은 여기서 더한다
        /// </summary>
        public Vertex3f Wind { get; set; }

        /// <summary>
        /// 거칠게 푸는가. 한 번에 한 차례만, 적게 맞추고, 더 가까이에서 쉰다. 여럿이 모이는 마을 사람에게 쓴다
        /// </summary>
        public bool IsCoarse { get; set; }

        /// <summary>
        /// 뼈대에서 자락 뼈를 찾고 본래 모양을 적어 둔다
        /// </summary>
        /// <param name="armature">뼈대</param>
        public HemSway(Armature armature)
        {
            _hip = armature[HIP_BONE];
            bool isFound = _hip != null;
            for (int i = 0; i < _bones.Length; i++)
            {
                _bones[i] = armature[$"hem_{i / ROWS}_{i % ROWS}"];
                isFound &= _bones[i] != null;
            }

            string[] names = { "LeftUpLeg", "LeftLeg", "LeftFoot", "RightUpLeg", "RightLeg", "RightFoot" };
            for (int i = 0; i < LEG_PARTS; i++)
            {
                int first = i / 2 * 3 + i % 2;
                _legs[i] = armature["mixamorig_" + names[first]];
                _legEnds[i] = armature["mixamorig_" + names[first + 1]];
                isFound &= _legs[i] != null && _legEnds[i] != null;
            }

            IsAvailable = isFound;
            if (isFound) ReadBindShape();
        }

        /// <summary>
        /// 자락을 본래 모양에서 다시 시작하게 한다. 도포를 입을 때 부른다
        /// </summary>
        public void Reset()
        {
            _hasPoints = false;
        }

        /// <summary>
        /// 자락을 움직이고 자락 뼈의 변환을 덮어쓴다
        /// </summary>
        /// <param name="duration">지난 시간 (초)</param>
        /// <param name="model">캐릭터의 모델 행렬</param>
        /// <param name="animator">이번 프레임의 포즈를 만든 애니메이터</param>
        /// <param name="viewer">카메라의 자리 (월드). 멀면 덜 계산한다. null 이면 가까운 것으로 본다</param>
        public void Update(float duration, Matrix4x4f model, Animator animator, Vertex3f? viewer = null)
        {
            if (!IsAvailable || animator.CurrentMotion == null) return;

            // 캐릭터의 자리를 원점으로 옮긴 모델 행렬
            Vertex3f place = model.Position;
            Matrix4x4f turn = model;
            turn[3, 0] = 0.0f;
            turn[3, 1] = 0.0f;
            turn[3, 2] = 0.0f;

            float distance = viewer.HasValue ? (viewer.Value - place).Length() : 0.0f;
            if (distance > (IsCoarse ? COARSE_REST_DISTANCE : REST_DISTANCE))
            {
                ReadBody(turn, animator, false);
                Array.Copy(_shape, _points, _points.Length);
                Apply(turn, animator);
                _hasPoints = false;       // 다시 가까워지면 본래 모양에서 시작한다
                return;
            }

            bool isFresh = !_hasPoints || duration > LONG_PAUSE;
            ReadBody(turn, animator, isFresh);
            if (isFresh) Settle(place);

            if (duration > 0.0f)
            {
                _drift.Update(duration, place);
                float time = Math.Min(duration, STEP_TIME * MAX_STEPS);
                int steps = IsCoarse || distance > FINE_DISTANCE ? 1 : Math.Max(1, (int)Math.Ceiling(time / STEP_TIME - 0.01f));
                for (int i = 1; i <= steps; i++) Solve(time / steps, (float)i / steps, _drift.Inertia);
            }

            Array.Copy(_shape, _shapeBefore, _shape.Length);
            Array.Copy(_parts, _partsBefore, _parts.Length);
            Apply(turn, animator);
        }

        /// <summary>
        /// 바인드 자세에서 본래 모양, 마디의 길이, 줄의 간격, 바깥쪽을 적어 둔다
        /// </summary>
        private void ReadBindShape()
        {
            Matrix4x4f[] bindPoses = new Matrix4x4f[_bones.Length];
            Vertex3f[] nodes = new Vertex3f[COLUMNS * NODES];
            for (int i = 0; i < _bones.Length; i++)
            {
                bindPoses[i] = _bones[i].BoneMatrixSet.InverseBindPoseTransform.Inversed();
                nodes[i / ROWS * NODES + i % ROWS] = bindPoses[i].Position;
            }
            for (int c = 0; c < COLUMNS; c++)   // 밑단의 점은 뼈가 없다. 마지막 마디를 그대로 늘인다
                nodes[c * NODES + ROWS] = nodes[c * NODES + ROWS - 1] * 2.0f - nodes[c * NODES + ROWS - 2];

            for (int i = 0; i < _bones.Length; i++)
                _toBind[i] = GetFrame(nodes, i / ROWS, i % ROWS).Inversed() * bindPoses[i];

            Matrix4x4f toHip = _hip.BoneMatrixSet.InverseBindPoseTransform;
            for (int i = 0; i < nodes.Length; i++) _bind[i] = Transform(toHip, nodes[i]);

            // 줄마다 바깥쪽: 자락의 겉면에서 밖을 보는 쪽
            for (int c = 0; c < COLUMNS; c++)
            {
                Vertex3f along = nodes[Next(c) * NODES] - nodes[Previous(c) * NODES];
                Vertex3f outward = along.Cross(nodes[c * NODES + 1] - nodes[c * NODES]);
                Vertex3f fromCenter = nodes[c * NODES] - nodes[(c + COLUMNS / 2) % COLUMNS * NODES];
                if (outward.Dot(fromCenter) < 0.0f) outward = outward * -1.0f;
                for (int i = 0; i < LEG_PARTS; i++)
                    _outward[c * LEG_PARTS + i] = Unit(Rotate(_legs[i].BoneMatrixSet.InverseBindPoseTransform, outward));
            }
        }

        /// <summary>
        /// 이번 프레임의 골반과 다리를 캐릭터 기준 좌표로 읽는다
        /// </summary>
        private void ReadBody(Matrix4x4f turn, Animator animator, bool isFresh)
        {
            Matrix4x4f hip = turn * animator.RootTransforms[_hip.Index];
            for (int i = 0; i < _shape.Length; i++) _shape[i] = Transform(hip, _bind[i]);

            for (int i = 0; i < LEG_PARTS; i++)
            {
                Matrix4x4f leg = turn * animator.RootTransforms[_legs[i].Index];
                _parts[i].Top = leg.Position;
                _parts[i].Bottom = (turn * animator.RootTransforms[_legEnds[i].Index]).Position;

                // 바깥쪽은 다리를 따라 돈다. 허벅지를 앞으로 들면 앞줄의 바깥쪽은 위가 된다
                Vertex3f axis = Unit(_parts[i].Bottom - _parts[i].Top);
                for (int c = 0; c < COLUMNS; c++)
                {
                    Vertex3f side = Rotate(leg, _outward[c * LEG_PARTS + i]);
                    _sides[c * LEG_PARTS + i] = Unit(side - axis * side.Dot(axis));
                }
            }

            if (isFresh)
            {
                Array.Copy(_shape, _shapeBefore, _shape.Length);
                Array.Copy(_parts, _partsBefore, _parts.Length);

                // 모델 행렬의 크기가 들어간 길이 (m)
                _segment = (_shape[1] - _shape[0]).Length();
                for (int c = 0; c < COLUMNS; c++)
                    for (int r = 0; r < NODES; r++)
                        _ringRest[c * NODES + r] = (_shape[Next(c) * NODES + r] - _shape[c * NODES + r]).Length();
            }
        }

        /// <summary>
        /// 점을 본래 모양에 놓고 멈춘다
        /// </summary>
        private void Settle(Vertex3f place)
        {
            Array.Copy(_shape, _points, _points.Length);
            Array.Clear(_speeds, 0, _speeds.Length);
            _drift.Reset(place);
            _hasPoints = true;
        }

        /// <summary>
        /// 점을 `time` 만큼 움직이고 길이, 간격, 다리, 땅에 맞춘다
        /// </summary>
        /// <param name="time">푸는 시간 (초)</param>
        /// <param name="progress">지난 프레임에서 이번 프레임의 몸까지 온 비율 (0 ~ 1)</param>
        /// <param name="inertia">관성 (m/s^2)</param>
        private void Solve(float time, float progress, Vertex3f inertia)
        {
            _time += time;
            float gust = 0.6f + 0.25f * (float)Math.Sin(_time * GUST_RATE) + 0.15f * (float)Math.Sin(_time * GUST_RATE * 2.7f);
            Vertex3f air = Limit(Wind * gust - _drift.Speed, BodyDrift.MAX_AIR_SPEED);
            Vertex3f force = inertia - new Vertex3f(0.0f, 0.0f, GRAVITY);
            float push = Decay(AIR_PUSH, time);
            float slide = Decay(AIR_SLIDE, time);

            // 물결은 바람이 셀수록 크고 빠르게 흐른다
            float airSpeed = air.Length();
            Vertex3f airway = airSpeed > TINY ? air * (1.0f / airSpeed) : Vertex3f.Zero;
            _ripple += (RIPPLE_RATE_CALM + RIPPLE_RATE * airSpeed) * time;

            // 골반이 누울수록 본래 모양을 지킨다. 구르는 동안 자락이 몸에 말리지 않는다
            Vertex3f down = Unit(_shape[ROWS] + _shape[COLUMNS / 2 * NODES + ROWS] - _shape[0] - _shape[COLUMNS / 2 * NODES]);
            float lying = Math.Min(1.0f, Math.Max(0.0f, (LYING_START + down.z) / LYING_RANGE));
            float ripple = (RIPPLE_CALM + RIPPLE * airSpeed) * (1.0f - lying);

            Array.Copy(_points, _before, _points.Length);
            for (int i = 0; i < _points.Length; i++) _targets[i] = Mix(_shapeBefore[i], _shape[i], progress);
            for (int r = 1; r < NODES; r++)
            {
                float low = (float)r / ROWS;
                float shapePull = SHAPE_PULL_TOP + (SHAPE_PULL_HEM - SHAPE_PULL_TOP) * low;
                float pull = Decay(shapePull + (LYING_PULL - shapePull) * lying, time);
                for (int c = 0; c < COLUMNS; c++)
                {
                    int i = c * NODES + r;
                    Vertex3f point = _before[i];
                    Vertex3f around = _before[Next(c) * NODES + r] - _before[Previous(c) * NODES + r];
                    Vertex3f normal = Unit(around.Cross(_before[Math.Min(i + 1, c * NODES + ROWS)] - _before[i - 1]));

                    // 두 물결을 겹쳐 되풀이되는 것이 눈에 띄지 않게 한다
                    float phase = point.Dot(airway) * RIPPLE_ALONG + (_points[c * NODES].z - point.z) * RIPPLE_DOWN;
                    float wave = 0.65f * (float)Math.Sin(_ripple - phase) + 0.35f * (float)Math.Sin(_ripple * 1.63f - phase * 0.57f + c * (float)Math.PI / 3.0f);

                    Vertex3f speed = _speeds[i] + force * time;
                    Vertex3f flow = air + normal * (ripple * low * wave) - speed;
                    Vertex3f facing = normal * flow.Dot(normal);
                    speed += facing * push + (flow - facing) * slide;
                    _points[i] = point + Limit(speed, MAX_POINT_SPEED) * time;
                    _points[i] += (_targets[i] - _points[i]) * pull;
                }
            }
            for (int c = 0; c < COLUMNS; c++) _points[c * NODES] = _targets[c * NODES];
            ShareShape(time);
            Array.Copy(_points, _free, _points.Length);

            int iterations = IsCoarse ? COARSE_ITERATIONS : ITERATIONS;
            for (int i = 0; i < iterations; i++)
            {
                KeepRings();
                KeepLengths(i == iterations - 1);
                if (i % 2 != 0) PushOutOfLegs(progress);      // 가장 오래 걸리므로 한 번 걸러 한다. 마지막에는 꼭 한다
                KeepAboveGround();
            }

            for (int i = 0; i < _points.Length; i++)
                if (i % NODES != 0) _speeds[i] = Limit((Mix(_free[i], _points[i], KICK) - _before[i]) * (1.0f / time), MAX_POINT_SPEED);
        }

        /// <summary>
        /// 본래 모양에서 벗어난 만큼을 옆 줄, 위아래 마디와 나누어 가진다. 천이 한 곳에서 꺾이지 않고 이어져 휜다
        /// </summary>
        private void ShareShape(float time)
        {
            float ring = Decay(BEND_RING, time) * 0.5f;
            float column = Decay(BEND_DOWN, time) * 0.5f;
            for (int i = 0; i < _points.Length; i++) _offsets[i] = _points[i] - _targets[i];
            for (int c = 0; c < COLUMNS; c++)
                for (int r = 1; r < NODES; r++)
                {
                    int i = c * NODES + r;
                    Vertex3f own = _offsets[i];
                    Vertex3f move = (_offsets[Next(c) * NODES + r] + _offsets[Previous(c) * NODES + r] - own * 2.0f) * ring;

                    // 밑단은 위의 두 점을 곧게 이은 자리를 따른다
                    if (r < ROWS) move += (_offsets[i - 1] + _offsets[i + 1] - own * 2.0f) * column;
                    else move += (_offsets[i - 1] * 2.0f - _offsets[i - 2] - own) * column;
                    _points[i] += move;
                }
        }

        /// <summary>
        /// 마디의 길이를 지킨다
        /// </summary>
        /// <param name="isLast">마지막 차례인가. 그때는 위의 점을 두고 아래의 점만 옮겨 꼭 맞춘다. 그 전에는 둘을 반씩 옮긴다</param>
        private void KeepLengths(bool isLast)
        {
            for (int c = 0; c < COLUMNS; c++)
                for (int r = 1; r < NODES; r++)
                {
                    ref Vertex3f point = ref _points[c * NODES + r];
                    ref Vertex3f above = ref _points[c * NODES + r - 1];
                    float x = point.x - above.x, y = point.y - above.y, z = point.z - above.z;
                    float length = (float)Math.Sqrt(x * x + y * y + z * z);
                    if (length < TINY) continue;

                    bool isFixed = isLast || r == 1;       // 허리의 점은 움직이지 않는다
                    float share = (_segment - length) / length * (isFixed ? 1.0f : 0.5f);
                    x *= share;
                    y *= share;
                    z *= share;
                    point.x += x;
                    point.y += y;
                    point.z += z;
                    if (isFixed) continue;

                    above.x -= x;
                    above.y -= y;
                    above.z -= z;
                }
        }

        /// <summary>
        /// 이웃한 줄이 너무 붙거나 벌어지지 않게 한다
        /// </summary>
        private void KeepRings()
        {
            for (int c = 0; c < COLUMNS; c++)
                for (int r = 1; r < NODES; r++)
                {
                    int i = c * NODES + r;
                    ref Vertex3f point = ref _points[i];
                    ref Vertex3f other = ref _points[Next(c) * NODES + r];
                    float x = other.x - point.x, y = other.y - point.y, z = other.z - point.z;
                    float length = (float)Math.Sqrt(x * x + y * y + z * z);
                    if (length < TINY) continue;

                    float least = _ringRest[i] * RING_MIN, most = _ringRest[i] * RING_MAX;
                    if (length >= least && length <= most) continue;

                    float share = 0.5f * (length - (length < least ? least : most)) / length;
                    x *= share;
                    y *= share;
                    z *= share;
                    point.x += x;
                    point.y += y;
                    point.z += z;
                    other.x -= x;
                    other.y -= y;
                    other.z -= z;
                }
        }

        /// <summary>
        /// 다리 기둥 속에 든 점을 밖으로 민다. 점뿐 아니라 마디의 가운데와 이웃한 줄의 사이도 본다
        /// </summary>
        private void PushOutOfLegs(float progress)
        {
            for (int part = 0; part < LEG_PARTS; part++)
            {
                Vertex3f top = Mix(_partsBefore[part].Top, _parts[part].Top, progress);
                Vertex3f axis = Mix(_partsBefore[part].Bottom, _parts[part].Bottom, progress) - top;
                float length = axis.Length();
                if (length < TINY) continue;
                axis = axis * (1.0f / length);

                float topRadius = part % 2 == 0 ? THIGH_TOP_RADIUS : KNEE_RADIUS;
                float bottomRadius = part % 2 == 0 ? KNEE_RADIUS : ANKLE_RADIUS;
                for (int c = 0; c < COLUMNS; c++)
                {
                    Vertex3f side = _sides[c * LEG_PARTS + part];
                    Vertex3f across = axis.Cross(side);
                    Vertex3f middleSide = Unit(side + _sides[Next(c) * LEG_PARTS + part]);
                    Vertex3f middleAcross = axis.Cross(middleSide);
                    float sideTop = side.x * top.x + side.y * top.y + side.z * top.z;
                    float middleTop = middleSide.x * top.x + middleSide.y * top.y + middleSide.z * top.z;
                    for (int r = 1; r < NODES; r++)
                    {
                        int i = c * NODES + r;
                        int next = Next(c) * NODES + r;
                        if (IsNear(_points[i], side, sideTop, topRadius))
                        {
                            float push = GetPush(_points[i], top, axis, side, across, length, topRadius, bottomRadius);
                            if (push != 0.0f) _points[i] += side * push;
                        }

                        // 허리의 점은 움직이지 않으므로 첫 마디는 아래의 점을 두 배로 민다
                        Vertex3f middle = Halfway(_points[i], _points[i - 1]);
                        if (IsNear(middle, side, sideTop, topRadius))
                        {
                            float push = GetPush(middle, top, axis, side, across, length, topRadius, bottomRadius);
                            if (push != 0.0f)
                            {
                                _points[i] += side * (r == 1 ? push * 2.0f : push);
                                if (r > 1) _points[i - 1] += side * push;
                            }
                        }

                        middle = Halfway(_points[i], _points[next]);
                        if (IsNear(middle, middleSide, middleTop, topRadius))
                        {
                            float push = GetPush(middle, top, axis, middleSide, middleAcross, length, topRadius, bottomRadius);
                            if (push != 0.0f)
                            {
                                _points[i] += middleSide * push;
                                _points[next] += middleSide * push;
                            }
                        }
                    }
                }
            }
        }

        /// <summary>
        /// 점을 땅(캐릭터의 발 높이) 위에 둔다
        /// </summary>
        private void KeepAboveGround()
        {
            for (int i = 0; i < _points.Length; i++)
                if (_points[i].z < GROUND_GAP) _points[i].z = GROUND_GAP;
        }

        /// <summary>
        /// 점을 이어 뼈의 변환을 만들고 애니메이터에 덮어쓴다
        /// </summary>
        private void Apply(Matrix4x4f turn, Animator animator)
        {
            Matrix4x4f toRoot = turn.Inversed();
            for (int i = 0; i < _points.Length; i++) _before[i] = Transform(toRoot, _points[i]);

            for (int i = 0; i < _bones.Length; i++)
            {
                Matrix4x4f root = GetFrame(_before, i / ROWS, i % ROWS) * _toBind[i];
                animator.SetRootTransform(_bones[i].Index, root);
                animator.SetAnimatedTransform(_bones[i].Index, root * _bones[i].BoneMatrixSet.InverseBindPoseTransform);
            }
        }

        /// <summary>
        /// 점이 `side` 쪽으로 기둥의 반지름 안에 있는가. 거의 모든 점이 여기에서 걸러진다
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool IsNear(in Vertex3f point, in Vertex3f side, float sideTop, float radius)
        {
            float height = point.x * side.x + point.y * side.y + point.z * side.z - sideTop;
            return height < radius && height > -radius;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vertex3f Halfway(in Vertex3f a, in Vertex3f b)
        {
            return new Vertex3f((a.x + b.x) * 0.5f, (a.y + b.y) * 0.5f, (a.z + b.z) * 0.5f);
        }

        /// <summary>
        /// 기둥 속에 든 점을 `side` 쪽의 겉까지 옮기는 거리 (m). 속이 아니면 0, 반대쪽으로 내보내면 음수이다
        /// > 가까운 겉이 아니라 정해진 쪽으로 민다. 빠르게 지나간 다리의 반대쪽에 자락이 걸리지 않는다
        /// </summary>
        private static float GetPush(in Vertex3f point, in Vertex3f top, in Vertex3f axis, in Vertex3f side, in Vertex3f across, float length, float topRadius, float bottomRadius)
        {
            float x = point.x - top.x;
            float y = point.y - top.y;
            float z = point.z - top.z;
            float height = x * side.x + y * side.y + z * side.z;
            if (height >= topRadius || height <= -topRadius) return 0.0f;

            float off = Math.Max(0.0f, Math.Abs(x * across.x + y * across.y + z * across.z) - SAMPLE_REACH);
            if (off >= topRadius) return 0.0f;

            float along = x * axis.x + y * axis.y + z * axis.z;
            float inside = along < 0.0f ? 0.0f : along > length ? length : along;
            float radius = topRadius + (bottomRadius - topRadius) * inside / length;
            float room = radius * radius - off * off - (along - inside) * (along - inside);
            if (room <= 0.0f) return 0.0f;

            // 기둥을 거의 지나온 점은 되돌려 보낸다. 접은 종아리 위에 얹힌 앞자락을 종아리 밑으로 끌어내리지 않는다
            float edge = (float)Math.Sqrt(room);
            if (height >= edge || height <= -edge) return 0.0f;
            return height > -PASS_RATIO * edge ? Math.Min(edge - height, MAX_PUSH) : Math.Max(-edge - height, -MAX_PUSH);
        }

        /// <summary>
        /// 마디의 틀. y = 마디를 따라 아래로, z = 바깥쪽, 자리 = 위의 점
        /// </summary>
        private static Matrix4x4f GetFrame(Vertex3f[] nodes, int column, int row)
        {
            int i = column * NODES + row;
            int next = Next(column) * NODES + row;
            int previous = Previous(column) * NODES + row;
            Vertex3f y = Unit(nodes[i + 1] - nodes[i]);
            Vertex3f x = nodes[next] + nodes[next + 1] - nodes[previous] - nodes[previous + 1];
            x = Unit(x - y * x.Dot(y));
            Vertex3f z = x.Cross(y);
            Vertex3f p = nodes[i];
            return new Matrix4x4f(x.x, x.y, x.z, 0.0f, y.x, y.y, y.z, 0.0f, z.x, z.y, z.z, 0.0f, p.x, p.y, p.z, 1.0f);
        }

        private static int Next(int column) => column + 1 < COLUMNS ? column + 1 : 0;

        private static int Previous(int column) => column > 0 ? column - 1 : COLUMNS - 1;
    }
}
