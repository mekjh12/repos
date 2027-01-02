using OpenGL;
using System;
using ZetaExt;

namespace Animate
{
    /// <summary>몸짓의 종류</summary>
    public enum BodyGestureKind
    {
        None,       // 하지 않음
        Bow,        // 두 손을 모으고 허리를 숙여 인사
        Talk,       // 손짓하며 이야기하기
        Listen      // 고개를 끄덕이며 듣기
    }

    /// <summary>
    /// # 몸짓 (BodyGesture)
    /// 모션 파일 없이 허리, 목, 팔의 뼈를 더 돌려 인사와 이야기의 몸짓을 만든다
    /// > 어떤 모션 위에도 얹힌다. 숨 쉬며 선 모션에 얹으면 가장 자연스럽다
    ///
    /// ## 동작
    /// - 애니메이터가 뼈를 위에서부터 계산할 때 `Turn` 을 불러 그 뼈의 방향을 바꾼다. 아래의 뼈는 저절로 따라온다
    /// - 허리와 목은 정한 각도만큼 더 돌리고, 팔은 정한 쪽을 향하게 한다
    /// - 시작하고 그칠 때 서서히 바뀐다
    ///
    /// ---
    /// > 좌표는 캐릭터 공간이다. x = 캐릭터의 왼쪽, y = 위, z = 앞
    /// > 사람마다 하나씩 가지므로 여러 스레드에서 함께 갱신해도 된다
    /// ! 뼈의 로컬 변환에는 적지 않는다. IK 를 쓰는 캐릭터에 얹으면 어긋난다
    /// </summary>
    public sealed class BodyGesture
    {
        private const int MAX_BONES = 160;                  // 뼈 번호의 한도
        private const float BLEND_TIME = 0.35f;             // 몸짓이 서서히 나타나고 사라지는 시간 (초)
        private const float BOW_DOWN = 0.55f;               // 숙이는 시간 (초)
        private const float BOW_HOLD = 0.35f;               // 숙이고 있는 시간 (초)
        private const float BOW_UP = 0.75f;                 // 일어서는 시간 (초)
        private const float BOW_HANDS = 0.30f;              // 숙이기 전에 두 손을 모으는 시간 (초)
        private const float TALK_MIN = 1.2f;                // 손짓 하나의 가장 짧은 시간 (초)
        private const float TALK_MAX = 2.6f;                // 손짓 하나의 가장 긴 시간 (초)
        private const float REST_CHANCE = 0.35f;            // 이야기하면서 손짓을 쉴 가능성
        private const float NOD_TIME = 0.9f;                // 고개를 한 번 끄덕이는 시간 (초)
        private const float NOD_ANGLE = 11.0f;              // 고개를 끄덕이는 각도 (도)
        private const float NOD_WAIT_MIN = 1.5f;            // 다음에 끄덕일 때까지의 가장 짧은 시간 (초)
        private const float NOD_WAIT_MAX = 4.5f;            // 다음에 끄덕일 때까지의 가장 긴 시간 (초)
        private const float ARM_FOLLOW = 0.35f;             // 허리를 숙일 때 팔이 함께 숙는 비율. 작을수록 손이 몸에서 떨어진다
        private const float TINY = 1.0e-5f;                 // 이보다 짧으면 방향이 없다고 본다

        // 몸짓에 쓰는 뼈. 0 은 쓰지 않는 뼈이다
        private enum Part : byte { None, Spine, Spine1, Spine2, Neck, Head, LeftArm, LeftForeArm, RightArm, RightForeArm }

        private static readonly Vertex3f JOINED_ARM = new Vertex3f(0.10f, -0.95f, 0.30f);       // 두 손을 모을 때 왼 위팔의 방향. 오른팔은 x 를 뒤집는다
        private static readonly Vertex3f JOINED_FORE = new Vertex3f(-0.71f, -0.22f, 0.67f);     // 두 손을 모을 때 왼 아래팔의 방향
        private static readonly Vertex3f TALK_ARM = new Vertex3f(0.20f, -0.93f, 0.30f);         // 손짓할 때 왼 위팔의 방향
        private static readonly Vertex3f TALK_FORE = new Vertex3f(0.06f, 0.18f, 0.98f);         // 손짓할 때 왼 아래팔의 방향. 위아래로 흔든다

        private readonly Part[] _parts = new Part[MAX_BONES];       // 뼈 번호마다의 쓰임
        private readonly Vertex3f _leftElbow;       // 왼 위팔 뼈의 공간에서 본 팔꿈치
        private readonly Vertex3f _leftWrist;       // 왼 아래팔 뼈의 공간에서 본 손목
        private readonly Vertex3f _rightElbow;      // 오른 팔꿈치
        private readonly Vertex3f _rightWrist;      // 오른 손목
        private readonly Random _random;            // 난수
        private BodyGestureKind _kind;              // 지금의 몸짓
        private float _depth;                       // 숙이는 각도 (도)
        private float _time;                        // 몸짓을 시작한 뒤 지난 시간 (초)
        private float _beatTime;                    // 손짓이나 끄덕임 하나의 지난 시간 (초)
        private float _beatLength;                  // 그 길이 (초)
        private int _beatHand;                      // 손짓하는 손 (0 = 쉼, 1 = 왼손, 2 = 오른손, 3 = 두 손)
        private float _bend;                        // 허리를 숙인 각도 (도)
        private float _nod;                         // 고개를 숙인 각도 (도)
        private float _tilt;                        // 고개를 옆으로 돌린 각도 (도)
        private float _joined;                      // 두 손을 모은 정도 (0 ~ 1)
        private float _leftHand;                    // 왼손으로 손짓하는 정도 (0 ~ 1)
        private float _rightHand;                   // 오른손으로 손짓하는 정도 (0 ~ 1)
        private float _lift;                        // 손짓하는 아래팔을 더 올리는 정도

        /// <summary>몸짓에 쓰는 뼈가 모두 있는가</summary>
        public bool IsAvailable { get; }

        /// <summary>지금의 몸짓. 인사는 다 하면 저절로 `None` 이 된다</summary>
        public BodyGestureKind Kind => _kind;

        /// <summary>움직임이 남아 있는가. 없으면 `Turn` 을 부르지 않아도 된다</summary>
        public bool IsActive { get; private set; }

        /// <summary>뼈대에서 쓸 뼈를 찾는다</summary>
        /// <param name="armature">뼈대</param>
        /// <param name="seed">난수의 씨. 사람마다 다르게 준다</param>
        public BodyGesture(Armature armature, int seed)
        {
            _random = new Random(seed);
            IsAvailable = Assign(armature, "Spine", Part.Spine) & Assign(armature, "Spine1", Part.Spine1) & Assign(armature, "Spine2", Part.Spine2)
                & Assign(armature, "Neck", Part.Neck) & Assign(armature, "Head", Part.Head)
                & Assign(armature, "LeftArm", Part.LeftArm) & Assign(armature, "LeftForeArm", Part.LeftForeArm)
                & Assign(armature, "RightArm", Part.RightArm) & Assign(armature, "RightForeArm", Part.RightForeArm)
                & armature["mixamorig_LeftHand"] != null & armature["mixamorig_RightHand"] != null;
            if (!IsAvailable) return;

            _leftElbow = armature["mixamorig_LeftForeArm"].BoneMatrixSet.LocalBindPosition;
            _leftWrist = armature["mixamorig_LeftHand"].BoneMatrixSet.LocalBindPosition;
            _rightElbow = armature["mixamorig_RightForeArm"].BoneMatrixSet.LocalBindPosition;
            _rightWrist = armature["mixamorig_RightHand"].BoneMatrixSet.LocalBindPosition;
        }

        /// <summary>몸짓을 시작한다.</summary>
        /// <param name="kind">종류. `None` 이면 하던 몸짓을 그친다</param>
        /// <param name="depth">인사할 때 숙이는 각도 (도)</param>
        public void Start(BodyGestureKind kind, float depth = 25.0f)
        {
            if (!IsAvailable) return;
            _kind = kind;
            _depth = depth;
            _time = 0.0f;
            _beatTime = 0.0f;
            _beatLength = 0.0f;
            _beatHand = 0;
            IsActive = true;
        }

        /// <summary>시간을 흘려 이번 자세의 각도를 정한다. 애니메이터를 갱신하기 전에 부른다.</summary>
        /// <param name="duration">지난 시간 (초)</param>
        public void Advance(float duration)
        {
            if (!IsActive) return;

            _time += duration;
            float bend = 0.0f, nod = 0.0f, tilt = 0.0f, joined = 0.0f, left = 0.0f, right = 0.0f, lift = 0.0f;
            switch (_kind)
            {
                case BodyGestureKind.Bow:
                    float time = _time - BOW_HANDS;
                    float down = Ease(time / BOW_DOWN) * (1.0f - Ease((time - BOW_DOWN - BOW_HOLD) / BOW_UP));
                    bend = _depth * down;
                    nod = 12.0f * down;
                    joined = 1.0f;
                    if (time > BOW_DOWN + BOW_HOLD + BOW_UP) _kind = BodyGestureKind.None;
                    break;

                case BodyGestureKind.Talk:
                    NextBeat(duration, TALK_MIN, TALK_MAX, true);
                    float wave = (float)Math.Sin(Math.PI * _beatTime / _beatLength);        // 들었다가 내린다
                    if ((_beatHand & 1) != 0) left = wave;
                    if ((_beatHand & 2) != 0) right = wave;
                    lift = 0.35f * (float)Math.Sin(_time * 5.1f);
                    nod = 3.5f * (float)Math.Sin(_time * 2.3f);
                    tilt = 7.0f * (float)Math.Sin(_time * 0.9f);
                    bend = 2.5f + 1.5f * (float)Math.Sin(_time * 1.3f);
                    break;

                case BodyGestureKind.Listen:
                    NextBeat(duration, NOD_WAIT_MIN, NOD_WAIT_MAX, false);
                    if (_beatTime < NOD_TIME) nod = NOD_ANGLE * (float)Math.Sin(Math.PI * _beatTime / NOD_TIME);
                    tilt = 4.0f * (float)Math.Sin(_time * 0.6f);
                    joined = 0.85f;
                    break;
            }

            // 숙이는 각도는 스스로 부드럽다. 나머지는 서서히 따라간다
            float share = 1.0f - (float)Math.Exp(-duration * 3.0f / BLEND_TIME);
            _bend += (bend - _bend) * (_kind == BodyGestureKind.Bow ? Math.Min(1.0f, share * 2.0f) : share);
            _nod += (nod - _nod) * share;
            _tilt += (tilt - _tilt) * share;
            _joined += (joined - _joined) * share;
            _leftHand += (left - _leftHand) * share;
            _rightHand += (right - _rightHand) * share;
            _lift += (lift - _lift) * share;
            if (_kind == BodyGestureKind.None && Math.Abs(_bend) + Math.Abs(_nod) + Math.Abs(_tilt) + _joined + _leftHand + _rightHand < 0.01f) IsActive = false;
        }

        /// <summary>뼈의 캐릭터 공간 변환을 몸짓만큼 돌린다. 애니메이터가 위의 뼈부터 차례로 부른다.</summary>
        /// <param name="boneIndex">뼈 번호</param>
        /// <param name="root">그 뼈의 캐릭터 공간 변환. 위의 뼈에서 돌린 것이 이미 들어 있다</param>
        public void Turn(int boneIndex, ref Matrix4x4f root)
        {
            Part part = boneIndex < MAX_BONES ? _parts[boneIndex] : Part.None;
            switch (part)
            {
                case Part.None: return;
                case Part.Spine: Rotate(ref root, _bend * 0.40f, 0.0f); return;
                case Part.Spine1: Rotate(ref root, _bend * 0.35f, 0.0f); return;
                case Part.Spine2: Rotate(ref root, _bend * 0.25f, 0.0f); return;
                case Part.Neck: Rotate(ref root, _nod * 0.4f, _tilt * 0.4f); return;
                case Part.Head: Rotate(ref root, _nod * 0.6f, _tilt * 0.6f); return;
                case Part.LeftArm: Aim(ref root, _leftElbow, JOINED_ARM, TALK_ARM, 1.0f, _leftHand, 0.0f); return;
                case Part.LeftForeArm: Aim(ref root, _leftWrist, JOINED_FORE, TALK_FORE, 1.0f, _leftHand, _lift); return;
                case Part.RightArm: Aim(ref root, _rightElbow, JOINED_ARM, TALK_ARM, -1.0f, _rightHand, 0.0f); return;
                case Part.RightForeArm: Aim(ref root, _rightWrist, JOINED_FORE, TALK_FORE, -1.0f, _rightHand, _lift); return;
            }
        }

        private bool Assign(Armature armature, string name, Part part)
        {
            Bone bone = armature["mixamorig_" + name];
            if (bone == null || bone.Index < 0 || bone.Index >= MAX_BONES) return false;
            _parts[bone.Index] = part;
            return true;
        }

        // 손짓이나 끄덕임 하나가 끝나면 다음 것을 고른다.
        private void NextBeat(float duration, float min, float max, bool isHand)
        {
            _beatTime += duration;
            if (_beatTime < _beatLength) return;

            _beatTime = 0.0f;
            _beatLength = min + (max - min) * (float)_random.NextDouble();
            if (isHand) _beatHand = _random.NextDouble() < REST_CHANCE ? 0 : _random.Next(1, 4);
        }

        // 팔을 두 손 모은 쪽과 손짓하는 쪽으로 돌린다. 허리를 숙이면 조금만 함께 숙어 손이 앞으로 늘어진다.
        private void Aim(ref Matrix4x4f root, Vertex3f child, Vertex3f joined, Vertex3f talk, float side, float hand, float lift)
        {
            float weight = Math.Max(_joined, hand);
            if (weight < 0.001f) return;

            float share = hand / (hand + _joined);      // 손짓의 몫
            Vertex3f aim = joined + (talk + new Vertex3f(0.0f, lift, 0.0f) - joined) * share;
            aim = Unit(TurnPoint(new Vertex3f(aim.x * side, aim.y, aim.z), _bend * ARM_FOLLOW, 0.0f));
            Vertex3f now = Unit(SwayMath.Rotate(root, child));

            // 지금 방향에서 그 방향으로 가장 짧게 돈다
            Vertex3f axis = now.Cross(aim);
            float sin = axis.Length();
            if (sin < TINY) return;
            float angle = (float)Math.Atan2(sin, now.Dot(aim)) * weight;
            RotateAxis(ref root, axis * (1.0f / sin), (float)Math.Cos(angle), (float)Math.Sin(angle));
        }

        // 앞으로 pitch, 왼쪽으로 yaw 만큼 (도) 제자리에서 돌린다.
        private static void Rotate(ref Matrix4x4f root, float pitch, float yaw)
        {
            for (uint column = 0; column < 3; column++)
            {
                Vertex3f axis = TurnPoint(new Vertex3f(root[column, 0], root[column, 1], root[column, 2]), pitch, yaw);
                root[column, 0] = axis.x;
                root[column, 1] = axis.y;
                root[column, 2] = axis.z;
            }
        }

        private static void RotateAxis(ref Matrix4x4f root, Vertex3f axis, float cos, float sin)
        {
            for (uint column = 0; column < 3; column++)
            {
                Vertex3f v = new Vertex3f(root[column, 0], root[column, 1], root[column, 2]);
                v = v * cos + axis.Cross(v) * sin + axis * (axis.Dot(v) * (1.0f - cos));
                root[column, 0] = v.x;
                root[column, 1] = v.y;
                root[column, 2] = v.z;
            }
        }

        private static Vertex3f TurnPoint(Vertex3f v, float pitch, float yaw)
        {
            const float TO_RADIAN = (float)Math.PI / 180.0f;
            float cos = (float)Math.Cos(pitch * TO_RADIAN), sin = (float)Math.Sin(pitch * TO_RADIAN);
            v = new Vertex3f(v.x, v.y * cos - v.z * sin, v.y * sin + v.z * cos);
            if (yaw == 0.0f) return v;

            cos = (float)Math.Cos(yaw * TO_RADIAN);
            sin = (float)Math.Sin(yaw * TO_RADIAN);
            return new Vertex3f(v.x * cos + v.z * sin, v.y, v.z * cos - v.x * sin);
        }

        private static Vertex3f Unit(Vertex3f v)
        {
            float length = v.Length();
            return length > TINY ? v * (1.0f / length) : v;
        }

        // 0 에서 1 까지 처음과 끝이 부드럽게 늘어난다.
        private static float Ease(float t)
        {
            t = Math.Max(0.0f, Math.Min(1.0f, t));
            return t * t * (3.0f - 2.0f * t);
        }
    }
}
