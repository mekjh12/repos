using OpenGL;
using System;
using ZetaExt;
using static Animate.SwayMath;

namespace Animate
{
    /// <summary>
    /// # 소매와 고름의 흔들림
    /// 팔 밑으로 늘어진 소매, 가슴에서 늘어뜨린 옷고름, 허리끈의 술을 매 프레임 계산해서 돌린다
    /// > 모션 파일에는 이 뼈들이 없다. 어떤 모션이든 따로 만들 것이 없다
    ///
    /// ## 뼈
    /// | 이름 | 갈래 x 마디 | 매달린 곳 |
    /// |---|---|---|
    /// | `sleeve_갈래_마디` | 6 x 3 (왼팔 셋, 오른팔 셋) | 팔꿈치에서 손목까지의 밑 |
    /// | `goreum_갈래_마디` | 2 x 4 | 가슴의 매듭 |
    /// | `tassel_갈래_마디` | 1 x 4 | 허리끈의 매듭 |
    ///
    /// ## 동작
    /// 1. 갈래의 맨 위 점은 몸에 붙어 있다. 나머지 점은 중력, 바람, 몸의 움직임으로 늦게 따라온다
    /// 2. 마디의 길이를 지킨다
    /// 3. 소매는 세 갈래가 한 장의 천이다. 갈래끼리 붙거나 벌어지지 않고, 본래의 모양에서 너무 꺾이지 않는다
    /// 4. 소매는 몸통 속으로, 고름과 술은 옷의 겉면 속으로 들어가지 않는다
    ///
    /// ---
    /// ! `HemSway` 가 자락을 움직인 **뒤에** `Update` 를 불러야 한다. 고름과 술의 아래쪽은 자락 위에 얹힌다
    /// > 이 뼈가 없는 모델에서는 `IsAvailable` 이 false 이고 아무것도 하지 않는다
    /// </summary>
    public sealed class TrailSway
    {
        private const int SLEEVE_ROWS = 3;                  // 소매 한 갈래의 마디 수
        private const int SLEEVE_COLUMNS = 3;               // 소매 한 짝의 갈래 수
        private const int SLEEVE_CHAINS = SLEEVE_COLUMNS * 2;   // 두 소매의 갈래 수
        private const int STRAND_ROWS = 4;                  // 고름과 술 한 갈래의 마디 수
        private const int CHAINS = SLEEVE_CHAINS + 3;       // 모든 갈래의 수 (소매 여섯, 고름 둘, 술 하나)
        private const int STRIDE = STRAND_ROWS + 1;         // 점의 배열에서 갈래 하나가 차지하는 수
        private const int SPINE_PARTS = 4;                  // 고름을 받치는 몸통 뼈의 수
        private const int HEM_ROWS = 5;                     // 자락 한 줄의 마디 수 (`HemSway`)
        private const string HEM_LEFT = "hem_0_";           // 앞의 가운데에서 왼쪽의 자락 뼈
        private const string HEM_RIGHT = "hem_11_";         // 앞의 가운데에서 오른쪽의 자락 뼈
        private const float STEP_TIME = 1.0f / 90.0f;       // 한 번에 푸는 가장 긴 시간 (초)
        private const int MAX_STEPS = 4;                    // 한 프레임에 나눠 푸는 가장 많은 횟수
        private const float FINE_DISTANCE = 10.0f;          // 카메라에서 이보다 멀면 한 프레임에 한 번만 푼다 (m)
        private const float REST_DISTANCE = 30.0f;          // 이보다 멀면 풀지 않고 본래 모양으로 둔다 (m)
        private const float COARSE_REST_DISTANCE = 10.0f;   // `IsCoarse` 일 때의 `REST_DISTANCE` (m)
        private const float LONG_PAUSE = 0.5f;              // 이보다 오래 쉬었으면 처음 자리에서 다시 시작한다 (초)
        private const int ITERATIONS = 4;                   // 한 번 풀 때 길이와 겉면을 맞추는 횟수
        private const int COARSE_ITERATIONS = 2;            // `IsCoarse` 일 때의 `ITERATIONS`
        private const float GRAVITY = 9.8f;                 // 중력 (m/s^2)
        private const float SLEEVE_AIR = 3.0f;              // 소매가 공기를 따라가는 정도 (1/초)
        private const float STRAND_AIR = 2.2f;              // 고름과 술이 공기를 따라가는 정도 (1/초)
        private const float SLEEVE_PULL = 1.8f;             // 소매가 본래의 모양으로 돌아가려는 정도 (1/초)
        private const float STRAND_PULL = 0.5f;             // 고름과 술이 본래의 모양으로 돌아가려는 정도 (1/초)
        private const float SLEEVE_BEND = 6.0f;             // 소매의 이웃한 점이 모양을 나누어 가지는 정도 (1/초). 클수록 둥글게 휜다
        private const float STRAND_BEND = 7.0f;             // 고름과 술의 위아래 마디가 모양을 나누어 가지는 정도 (1/초). 클수록 꺾이지 않고 휜다
        private const float STRAND_GAP = 0.004f;            // 마디 하나를 내려갈 때마다 고름을 겉면에서 더 띄우는 거리 (m). 자락의 주름에 묻히지 않게 한다
        private const float UPSIDE_PULL = 30.0f;            // 몸이 거꾸로 설 때 고름이 본래의 모양으로 돌아가려는 정도 (1/초)
        private const float UPSIDE_RANGE = 0.5f;            // 다 거꾸로 선 것으로 볼 때까지의 폭 (코사인)
        private const float SLEEVE_TILT = 0.70f;            // 소매의 마디가 본래의 방향에서 꺾이는 한계 (코사인. 0.70 = 45도)
        private const float SPREAD_MIN = 0.80f;             // 소매의 이웃한 갈래의 가장 좁은 간격 (본래 간격의 비율)
        private const float SPREAD_MAX = 1.12f;             // 소매의 이웃한 갈래의 가장 넓은 간격 (본래 간격의 비율)
        private const float FLUTTER = 0.42f;                // 고름과 술이 바람에 옆으로 나부끼는 정도 (바람의 빠르기에 대한 비율)
        private const float SLEEVE_FLUTTER = 2.6f;          // 소매가 나부끼는 정도. 고름의 몇 배인가. 소매는 넓어서 바람을 더 받는다
        private const float FLUTTER_CALM = 0.10f;           // 바람이 없을 때에도 남는 나부낌 (m/s)
        private const float FLUTTER_RATE = 2.2f;            // 나부낌이 흐르는 빠르기 (바람 1 m/s 마다 라디안/초)
        private const float FLUTTER_RATE_CALM = 1.9f;       // 바람이 없을 때 나부낌이 흐르는 빠르기 (라디안/초)
        private const float FLUTTER_ROW = 1.1f;             // 마디 하나를 내려갈 때마다 늦어지는 나부낌 (라디안)
        private const float GUST_RATE = 1.7f;               // 바람이 세졌다 약해지는 빠르기 (라디안/초)
        private const float MAX_POINT_SPEED = 6.0f;         // 점의 빠르기의 한계 (m/s)
        private const float KICK = 0.4f;                    // 길이와 겉면에 맞춘 몫 가운데 빠르기로 남는 비율. 작을수록 덜 튄다
        private const float TRUNK_SIDE = 0.200f;            // 소매가 들어가지 못하는 몸통의 옆 반지름 (소매의 두께 포함, m)
        private const float TRUNK_FRONT = 0.165f;           // 몸통의 앞뒤 반지름 (m)
        private const float TRUNK_FLARE = 0.20f;            // 허리 밑으로 1 m 내려갈 때 반지름이 커지는 비율
        private const float TRUNK_TOP = 0.30f;              // 골반에서 위로 몸통을 살피는 높이 (m)
        private const float TRUNK_BOTTOM = -0.45f;          // 골반에서 아래로 몸통을 살피는 높이 (m)

        private readonly Bone[] _bones = new Bone[CHAINS * STRIDE];             // 마디의 뼈 (갈래의 끝 점 자리는 비어 있다)
        private readonly Bone _hip;                                             // 골반 뼈
        private readonly Holder[] _holders = new Holder[CHAINS * STRIDE];       // 점을 받치는 몸의 뼈
        private readonly Holder[] _hemHolders = new Holder[CHAINS * STRIDE];    // 자락이 있을 때 점을 받치는 뼈
        private readonly Matrix4x4f[] _toBind = new Matrix4x4f[CHAINS * STRIDE];    // 본래 모양의 마디 틀에서 바인드 뼈로 가는 변환
        private readonly Vertex3f[] _rest = new Vertex3f[CHAINS * STRIDE];      // 몸을 따라온 본래 모양 (캐릭터 기준, m)
        private readonly Vertex3f[] _restBefore = new Vertex3f[CHAINS * STRIDE];    // 지난 프레임의 `_rest`
        private readonly Vertex3f[] _targets = new Vertex3f[CHAINS * STRIDE];   // 이번에 풀 때의 본래 모양 (재사용)
        private readonly Vertex3f[] _outward = new Vertex3f[CHAINS * STRIDE];   // 옷의 겉면이 보는 쪽 (캐릭터 기준)
        private readonly Vertex3f[] _points = new Vertex3f[CHAINS * STRIDE];    // 지금의 점 (캐릭터 기준, m)
        private readonly Vertex3f[] _before = new Vertex3f[CHAINS * STRIDE];    // 이번에 풀기 전의 점
        private readonly Vertex3f[] _free = new Vertex3f[CHAINS * STRIDE];      // 길이와 겉면을 맞추기 전의 점
        private readonly Vertex3f[] _offsets = new Vertex3f[CHAINS * STRIDE];   // 본래 모양에서 벗어난 만큼 (재사용)
        private readonly Vertex3f[] _speeds = new Vertex3f[CHAINS * STRIDE];    // 점의 빠르기 (m/s)
        private readonly float[] _lengths = new float[CHAINS];                  // 갈래마다 마디의 길이 (m)
        private readonly BodyDrift _drift = new BodyDrift();                    // 몸이 나아가는 빠르기와 가속도
        private Matrix4x4f _trunk;                                              // 이번 프레임의 골반 (캐릭터 기준)
        private Matrix4x4f _toTrunk;                                            // 캐릭터 기준에서 골반으로 가는 변환
        private float _time;                                                    // 바람의 시계 (초)
        private float _flutter;                                                 // 나부낌이 흘러온 만큼 (라디안)
        private bool _hasPoints;                                                // 점이 자리를 잡았는가

        /// <summary>
        /// 점 하나를 받치는 두 뼈. 점의 본래 자리는 두 뼈를 따라간 자리의 사이이다
        /// </summary>
        private struct Holder
        {
            public int First;               // 첫째 뼈의 번호
            public int Second;              // 둘째 뼈의 번호
            public float Weight;            // 둘째 뼈의 몫 (0 ~ 1)
            public Vertex3f FirstPoint;     // 첫째 뼈의 공간에서 본 점
            public Vertex3f SecondPoint;    // 둘째 뼈의 공간에서 본 점
            public Vertex3f Outward;        // 첫째 뼈의 공간에서 본 겉면의 방향
        }

        /// <summary>
        /// 소매, 고름, 술의 뼈가 모두 있는가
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
        /// 뼈대에서 소매, 고름, 술의 뼈를 찾고 본래 모양을 적어 둔다
        /// </summary>
        /// <param name="armature">뼈대</param>
        public TrailSway(Armature armature)
        {
            bool isFound = true;
            for (int chain = 0; chain < CHAINS; chain++)
            {
                string name = chain < SLEEVE_CHAINS ? $"sleeve_{chain}_" : chain < CHAINS - 1 ? $"goreum_{chain - SLEEVE_CHAINS}_" : "tassel_0_";
                for (int row = 0; row < GetRows(chain); row++)
                {
                    Bone bone = armature[name + row];
                    _bones[chain * STRIDE + row] = bone;
                    isFound &= bone != null;
                }
            }

            _hip = armature["mixamorig_Hips"];
            string[] names = { "LeftForeArm", "LeftArm", "RightForeArm", "RightArm", "Hips", "Spine", "Spine1", "Spine2" };
            Bone[] body = Array.ConvertAll(names, name => armature["mixamorig_" + name]);
            IsAvailable = isFound && Array.TrueForAll(body, bone => bone != null);
            if (IsAvailable) ReadBindShape(armature, body);
        }

        /// <summary>
        /// 본래 모양에서 다시 시작하게 한다
        /// </summary>
        public void Reset()
        {
            _hasPoints = false;
        }

        /// <summary>
        /// 소매, 고름, 술을 움직이고 뼈의 변환을 덮어쓴다
        /// </summary>
        /// <param name="duration">지난 시간 (초)</param>
        /// <param name="model">캐릭터의 모델 행렬</param>
        /// <param name="animator">이번 프레임의 포즈를 만든 애니메이터</param>
        /// <param name="hasHem">흔들리는 자락이 있는가. 있으면 고름과 술의 아래쪽이 자락 위에 얹힌다</param>
        /// <param name="viewer">카메라의 자리 (월드). 멀면 덜 계산한다. null 이면 가까운 것으로 본다</param>
        public void Update(float duration, Matrix4x4f model, Animator animator, bool hasHem, Vertex3f? viewer = null)
        {
            if (!IsAvailable || animator.CurrentMotion == null) return;

            // 캐릭터의 자리를 원점으로 옮긴 모델 행렬
            Vertex3f place = model.Position;
            Matrix4x4f turn = model;
            turn[3, 0] = 0.0f;
            turn[3, 1] = 0.0f;
            turn[3, 2] = 0.0f;

            ReadBody(turn, animator, hasHem);
            float distance = viewer.HasValue ? (viewer.Value - place).Length() : 0.0f;
            if (distance > (IsCoarse ? COARSE_REST_DISTANCE : REST_DISTANCE))
            {
                Array.Copy(_rest, _points, _points.Length);
                Apply(turn, animator);
                _hasPoints = false;       // 다시 가까워지면 본래 모양에서 시작한다
                return;
            }

            if (!_hasPoints || duration > LONG_PAUSE) Settle(place);
            if (duration > 0.0f)
            {
                _drift.Update(duration, place);
                float time = Math.Min(duration, STEP_TIME * MAX_STEPS);
                int steps = IsCoarse || distance > FINE_DISTANCE ? 1 : Math.Max(1, (int)Math.Ceiling(time / STEP_TIME - 0.01f));
                for (int i = 1; i <= steps; i++) Solve(time / steps, (float)i / steps);
            }

            Array.Copy(_rest, _restBefore, _rest.Length);
            Apply(turn, animator);
        }

        /// <summary>
        /// 바인드 자세에서 본래 모양과, 점마다 받치는 뼈를 적어 둔다
        /// </summary>
        /// <param name="armature">뼈대</param>
        /// <param name="body">왼 아래팔과 위팔, 오른 아래팔과 위팔, 골반부터 가슴까지의 몸통 넷</param>
        private void ReadBindShape(Armature armature, Bone[] body)
        {
            Vertex3f[] nodes = new Vertex3f[CHAINS * STRIDE];
            for (int chain = 0; chain < CHAINS; chain++)
            {
                int first = chain * STRIDE;
                int rows = GetRows(chain);
                for (int row = 0; row < rows; row++) nodes[first + row] = GetBind(_bones[first + row]).Position;
                nodes[first + rows] = nodes[first + rows - 1] * 2.0f - nodes[first + rows - 2];     // 끝 점은 뼈가 없다. 마지막 마디를 그대로 늘인다
            }

            // 겉면이 보는 쪽: 몸의 앞. 발끝이 아니라 골반의 앞을 쓴다
            Vertex3f left = Unit(GetBind(body[1]).Position - GetBind(body[3]).Position);
            Vertex3f up = Unit(GetBind(body[body.Length - 1]).Position - GetBind(_hip).Position);
            Vertex3f forward = Unit(left.Cross(up));
            if (forward.Dot(nodes[(CHAINS - 1) * STRIDE] - GetBind(_hip).Position) < 0.0f) forward = forward * -1.0f;       // 술은 몸의 앞에 있다

            for (int chain = 0; chain < CHAINS; chain++)
                for (int row = 0; row <= GetRows(chain); row++)
                {
                    int i = chain * STRIDE + row;
                    if (chain < SLEEVE_CHAINS)
                    {
                        // 팔꿈치의 갈래는 위팔과 아래팔을 반씩 따른다
                        int side = chain / SLEEVE_COLUMNS * 2;
                        _holders[i] = _hemHolders[i] = CreateHolder(body[side], body[side + 1], chain % SLEEVE_COLUMNS == 0 ? 0.4f : 0.0f, nodes[i], forward);
                        continue;
                    }

                    // 몸통: 그 높이의 위아래 두 뼈
                    Vertex3f origin = GetBind(_hip).Position;
                    float height = (nodes[i] - origin).Dot(up);
                    int part = body.Length - SPINE_PARTS;
                    while (part < body.Length - 2 && height > (GetBind(body[part + 1]).Position - origin).Dot(up)) part++;
                    float low = (GetBind(body[part]).Position - origin).Dot(up);
                    float high = (GetBind(body[part + 1]).Position - origin).Dot(up);
                    _holders[i] = CreateHolder(body[part], body[part + 1], Math.Max(0.0f, Math.Min(1.0f, (height - low) / (high - low))), nodes[i], forward);
                    _hemHolders[i] = CreateHemHolder(armature, _holders[i], nodes[i], forward, up, left);
                }

            for (int chain = 0; chain < CHAINS; chain++)
                for (int row = 0; row < GetRows(chain); row++)
                {
                    int i = chain * STRIDE + row;
                    _toBind[i] = GetFrame(nodes, forward, chain, row).Inversed() * GetBind(_bones[i]);
                }
        }

        /// <summary>
        /// 이번 프레임의 몸에서 본래 모양과 겉면의 방향을 읽는다
        /// </summary>
        private void ReadBody(Matrix4x4f turn, Animator animator, bool hasHem)
        {
            Holder[] holders = hasHem ? _hemHolders : _holders;
            for (int chain = 0; chain < CHAINS; chain++)
                for (int row = 0; row <= GetRows(chain); row++)
                {
                    int i = chain * STRIDE + row;
                    Holder holder = holders[i];
                    Matrix4x4f first = animator.RootTransforms[holder.First];
                    Vertex3f point = Transform(first, holder.FirstPoint);
                    if (holder.Weight > 0.0f) point = Mix(point, Transform(animator.RootTransforms[holder.Second], holder.SecondPoint), holder.Weight);
                    _rest[i] = Transform(turn, point);
                    _outward[i] = Unit(Rotate(turn, Rotate(first, holder.Outward)));
                }

            _trunk = turn * animator.RootTransforms[_hip.Index];
            _toTrunk = _trunk.Inversed();
        }

        /// <summary>
        /// 점을 본래 모양에 놓고 멈춘다
        /// </summary>
        private void Settle(Vertex3f place)
        {
            Array.Copy(_rest, _points, _points.Length);
            Array.Copy(_rest, _restBefore, _rest.Length);
            Array.Clear(_speeds, 0, _speeds.Length);
            for (int chain = 0; chain < CHAINS; chain++)        // 모델 행렬의 크기가 들어간 길이
                _lengths[chain] = (_rest[chain * STRIDE + 1] - _rest[chain * STRIDE]).Length();
            _drift.Reset(place);
            _hasPoints = true;
        }

        /// <summary>
        /// 점을 `time` 만큼 움직이고 길이, 간격, 겉면에 맞춘다
        /// </summary>
        /// <param name="time">푸는 시간 (초)</param>
        /// <param name="progress">지난 프레임에서 이번 프레임의 몸까지 온 비율 (0 ~ 1)</param>
        private void Solve(float time, float progress)
        {
            _time += time;
            float gust = 0.6f + 0.25f * (float)Math.Sin(_time * GUST_RATE) + 0.15f * (float)Math.Sin(_time * GUST_RATE * 2.7f);
            Vertex3f air = Limit(Wind * gust - _drift.Speed, BodyDrift.MAX_AIR_SPEED);
            Vertex3f force = _drift.Inertia - new Vertex3f(0.0f, 0.0f, GRAVITY);

            // 바람의 옆쪽으로 나부낀다. 바람이 셀수록 크고 빠르다
            float airSpeed = air.Length();
            Vertex3f across = airSpeed > TINY ? Unit(new Vertex3f(-air.y, air.x, 0.0f)) : new Vertex3f(1.0f, 0.0f, 0.0f);
            _flutter += (FLUTTER_RATE_CALM + FLUTTER_RATE * airSpeed) * time;
            float flutter = FLUTTER_CALM + FLUTTER * airSpeed;

            Array.Copy(_points, _before, _points.Length);
            for (int i = 0; i < _points.Length; i++) _targets[i] = Mix(_restBefore[i], _rest[i], progress);

            for (int chain = 0; chain < CHAINS; chain++)
            {
                int first = chain * STRIDE;
                int rows = GetRows(chain);
                bool isSleeve = chain < SLEEVE_CHAINS;
                float pull = isSleeve ? SLEEVE_PULL : STRAND_PULL;
                if (!isSleeve)
                {
                    // 몸이 거꾸로 서면 고름이 얼굴로 쏟아지지 않게 본래의 모양을 지킨다
                    float upside = Math.Min(1.0f, Math.Max(0.0f, Unit(_targets[first + rows] - _targets[first]).z / UPSIDE_RANGE));
                    pull += (UPSIDE_PULL - pull) * upside;
                }
                float drag = Decay(isSleeve ? SLEEVE_AIR : STRAND_AIR, time);
                pull = Decay(pull, time);

                _points[first] = _targets[first];
                for (int row = 1; row <= rows; row++)
                {
                    int i = first + row;
                    float phase = _flutter - row * FLUTTER_ROW + chain * 0.9f;
                    float wave = 0.65f * (float)Math.Sin(phase) + 0.35f * (float)Math.Sin(phase * 1.63f + chain);
                    Vertex3f speed = _speeds[i] + force * time;
                    speed += (air + across * (flutter * wave * (isSleeve ? SLEEVE_FLUTTER : 1.0f)) - speed) * drag;
                    _points[i] = _before[i] + Limit(speed, MAX_POINT_SPEED) * time;
                    _points[i] += (_targets[i] - _points[i]) * pull;
                }
            }
            ShareShape(time);
            Array.Copy(_points, _free, _points.Length);

            int iterations = IsCoarse ? COARSE_ITERATIONS : ITERATIONS;
            for (int i = 0; i < iterations; i++)
            {
                KeepSleeves();
                KeepOutside();
                KeepLengths();
            }

            for (int i = 0; i < _points.Length; i++)
                _speeds[i] = i % STRIDE == 0 ? Vertex3f.Zero : Limit((Mix(_free[i], _points[i], KICK) - _before[i]) * (1.0f / time), MAX_POINT_SPEED);
        }

        /// <summary>
        /// 본래 모양에서 벗어난 만큼을 위아래 마디와 나누어 가진다. 소매는 옆 갈래와도 나눈다
        /// </summary>
        private void ShareShape(float time)
        {
            float sleeveShare = Decay(SLEEVE_BEND, time) * 0.5f;
            float strandShare = Decay(STRAND_BEND, time) * 0.5f;
            for (int i = 0; i < _points.Length; i++) _offsets[i] = _points[i] - _targets[i];
            for (int chain = 0; chain < CHAINS; chain++)
            {
                bool isSleeve = chain < SLEEVE_CHAINS;
                int rows = GetRows(chain);
                int column = chain % SLEEVE_COLUMNS;
                for (int row = 1; row <= rows; row++)
                {
                    int i = chain * STRIDE + row;
                    Vertex3f own = _offsets[i];
                    Vertex3f move = Vertex3f.Zero;
                    if (isSleeve && column > 0) move += _offsets[i - STRIDE] - own;
                    if (isSleeve && column < SLEEVE_COLUMNS - 1) move += _offsets[i + STRIDE] - own;

                    // 끝 점은 위의 두 점을 곧게 이은 자리를 따른다
                    if (row < rows) move += _offsets[i - 1] + _offsets[i + 1] - own * 2.0f;
                    else if (!isSleeve) move += _offsets[i - 1] * 2.0f - _offsets[i - 2] - own;
                    _points[i] += move * (isSleeve ? sleeveShare : strandShare);
                }
            }
        }

        /// <summary>
        /// 소매의 갈래가 너무 붙거나 벌어지지 않고, 본래의 방향에서 너무 꺾이지 않고, 몸통 속으로 들어가지 않게 한다
        /// </summary>
        private void KeepSleeves()
        {
            for (int chain = 0; chain < SLEEVE_CHAINS; chain++)
            {
                int first = chain * STRIDE;
                for (int row = 1; row <= SLEEVE_ROWS; row++)
                {
                    int i = first + row;
                    PushOutOfTrunk(ref _points[i]);

                    if (chain % SLEEVE_COLUMNS < SLEEVE_COLUMNS - 1)
                    {
                        int other = i + STRIDE;
                        float rest = (_targets[other] - _targets[i]).Length();
                        Vertex3f gap = _points[other] - _points[i];
                        float length = gap.Length();
                        if (length > TINY)
                        {
                            float target = Math.Min(Math.Max(length, rest * SPREAD_MIN), rest * SPREAD_MAX);
                            Vertex3f move = gap * (0.5f * (length - target) / length);
                            _points[i] += move;
                            _points[other] -= move;
                        }
                    }

                    Vertex3f straight = Unit(_targets[i] - _targets[i - 1]);
                    Vertex3f along = _points[i] - _points[i - 1];
                    float reach = along.Length();
                    float cosine = reach > TINY ? along.Dot(straight) / reach : 1.0f;
                    if (cosine >= SLEEVE_TILT) continue;

                    Vertex3f aside = Unit(along - straight * along.Dot(straight));
                    _points[i] = _points[i - 1] + (straight * SLEEVE_TILT + aside * (float)Math.Sqrt(1.0f - SLEEVE_TILT * SLEEVE_TILT)) * reach;
                }
            }
        }

        /// <summary>
        /// 몸통 속에 든 점을 옆으로 내보낸다. 몸통은 골반을 따라가는, 아래로 퍼지는 타원 기둥이다
        /// </summary>
        private void PushOutOfTrunk(ref Vertex3f point)
        {
            Vertex3f local = Transform(_toTrunk, point);
            Vertex3f scale = new Vertex3f(_trunk[0, 0], _trunk[0, 1], _trunk[0, 2]);
            float size = scale.Length();        // 골반 뼈의 공간에서 잰 길이를 m 로 바꾼다
            float height = local.y * size;
            if (height > TRUNK_TOP || height < TRUNK_BOTTOM) return;

            float flare = 1.0f + Math.Max(0.0f, -height) * TRUNK_FLARE / TRUNK_SIDE;
            float x = local.x * size / (TRUNK_SIDE * flare);
            float z = local.z * size / (TRUNK_FRONT * flare);
            float radius = (float)Math.Sqrt(x * x + z * z);
            if (radius >= 1.0f || radius < 0.2f) return;

            local.x /= radius;
            local.z /= radius;
            point = Mix(point, Transform(_trunk, local), 0.5f);     // 반씩 밀어 떨리지 않게 한다
        }

        /// <summary>
        /// 고름과 술을 옷의 겉면 밖에 둔다
        /// </summary>
        private void KeepOutside()
        {
            for (int chain = SLEEVE_CHAINS; chain < CHAINS; chain++)
                for (int row = 1; row <= STRAND_ROWS; row++)
                {
                    int i = chain * STRIDE + row;
                    float depth = (_points[i] - _targets[i]).Dot(_outward[i]) - row * STRAND_GAP;
                    if (depth < 0.0f) _points[i] -= _outward[i] * depth;
                }
        }

        /// <summary>
        /// 마디의 길이를 지킨다. 위에서부터 아래의 점을 옮겨 꼭 맞춘다
        /// </summary>
        private void KeepLengths()
        {
            for (int chain = 0; chain < CHAINS; chain++)
                for (int row = 1; row <= GetRows(chain); row++)
                {
                    int i = chain * STRIDE + row;
                    Vertex3f gap = _points[i] - _points[i - 1];
                    float length = gap.Length();
                    if (length > TINY) _points[i] = _points[i - 1] + gap * (_lengths[chain] / length);
                }
        }

        /// <summary>
        /// 점을 이어 뼈의 변환을 만들고 애니메이터에 덮어쓴다
        /// </summary>
        private void Apply(Matrix4x4f turn, Animator animator)
        {
            Matrix4x4f toRoot = turn.Inversed();
            for (int i = 0; i < _points.Length; i++) _before[i] = Transform(toRoot, _points[i]);

            for (int chain = 0; chain < CHAINS; chain++)
                for (int row = 0; row < GetRows(chain); row++)
                {
                    int i = chain * STRIDE + row;
                    Matrix4x4f root = GetFrame(_before, Rotate(toRoot, _outward[i]), chain, row) * _toBind[i];
                    animator.SetRootTransform(_bones[i].Index, root);
                    animator.SetAnimatedTransform(_bones[i].Index, root * _bones[i].BoneMatrixSet.InverseBindPoseTransform);
                }
        }

        /// <summary>
        /// 자락의 앞 두 줄이 받치는 점. 허리보다 높으면 몸통이 받친다
        /// </summary>
        private static Holder CreateHemHolder(Armature armature, Holder trunk, Vertex3f node, Vertex3f forward, Vertex3f up, Vertex3f left)
        {
            Bone[] leftBones = new Bone[HEM_ROWS];
            Bone[] rightBones = new Bone[HEM_ROWS];
            for (int row = 0; row < HEM_ROWS; row++)
            {
                leftBones[row] = armature[HEM_LEFT + row];
                rightBones[row] = armature[HEM_RIGHT + row];
                if (leftBones[row] == null || rightBones[row] == null) return trunk;
            }

            Vertex3f leftTop = GetBind(leftBones[0]).Position;
            Vertex3f rightTop = GetBind(rightBones[0]).Position;
            float drop = (leftTop - node).Dot(up);
            if (drop <= 0.0f) return trunk;

            float segment = (leftTop - GetBind(leftBones[1]).Position).Dot(up);
            int nearest = Math.Min(HEM_ROWS - 1, (int)(drop / segment));
            float weight = (leftTop - node).Dot(left) / (leftTop - rightTop).Dot(left);
            return CreateHolder(leftBones[nearest], rightBones[nearest], Math.Max(0.0f, Math.Min(1.0f, weight)), node, forward);
        }

        private static Holder CreateHolder(Bone first, Bone second, float weight, Vertex3f node, Vertex3f forward)
        {
            return new Holder
            {
                First = first.Index,
                Second = second.Index,
                Weight = weight,
                FirstPoint = Transform(first.BoneMatrixSet.InverseBindPoseTransform, node),
                SecondPoint = Transform(second.BoneMatrixSet.InverseBindPoseTransform, node),
                Outward = Rotate(first.BoneMatrixSet.InverseBindPoseTransform, forward)
            };
        }

        /// <summary>
        /// 마디의 틀. y = 마디를 따라 아래로, 자리 = 위의 점. 소매는 이웃한 갈래 쪽, 고름과 술은 겉면의 옆쪽이 x 이다
        /// </summary>
        private static Matrix4x4f GetFrame(Vertex3f[] nodes, Vertex3f outward, int chain, int row)
        {
            int i = chain * STRIDE + row;
            Vertex3f y = Unit(nodes[i + 1] - nodes[i]);
            Vertex3f x;
            if (chain < SLEEVE_CHAINS)
            {
                int column = chain % SLEEVE_COLUMNS;
                int next = column < SLEEVE_COLUMNS - 1 ? i + STRIDE : i;
                int previous = column > 0 ? i - STRIDE : i;
                x = nodes[next] + nodes[next + 1] - nodes[previous] - nodes[previous + 1];
            }
            else x = y.Cross(Unit(outward));
            x = Unit(x - y * x.Dot(y));
            Vertex3f z = x.Cross(y);
            Vertex3f p = nodes[i];
            return new Matrix4x4f(x.x, x.y, x.z, 0.0f, y.x, y.y, y.z, 0.0f, z.x, z.y, z.z, 0.0f, p.x, p.y, p.z, 1.0f);
        }

        /// <summary>갈래의 마디 수</summary>
        private static int GetRows(int chain) => chain < SLEEVE_CHAINS ? SLEEVE_ROWS : STRAND_ROWS;

        private static Matrix4x4f GetBind(Bone bone) => bone.BoneMatrixSet.InverseBindPoseTransform.Inversed();
    }
}
