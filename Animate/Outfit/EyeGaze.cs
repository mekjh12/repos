using OpenGL;
using System;
using ZetaExt;

namespace Animate
{
    /// <summary>
    /// # 눈동자와 눈 깜빡임
    /// 눈알 뼈 2개와 위 눈꺼풀 뼈 2개를 돌려 눈에 표정을 준다
    ///
    /// ## 동작
    /// - 1 ~ 3 초마다 볼 곳을 새로 정하고 빠르게 옮긴다
    /// - 보는 사람이 눈이 돌아가는 범위 안에 있으면 자주 그쪽을 보고, 눈으로 따라간다
    /// - 2 ~ 6 초마다 깜빡인다
    /// - 아래를 보면 위 눈꺼풀이 함께 내려온다
    /// - 보는 사람이 20 m 밖이면 아무것도 하지 않는다 (눈은 뜬 채 앞을 본다)
    ///
    /// ---
    /// ! 애니메이터와 IK 가 머리 뼈를 정한 **뒤에** `Update` 를 불러야 한다
    /// > 눈 뼈가 없는 모델에서는 `IsAvailable` 이 false 이고 아무것도 하지 않는다
    /// </summary>
    public class EyeGaze
    {
        private const string HEAD_BONE = "mixamorig_Head";      // 눈 뼈의 부모
        private const float ACTIVE_DISTANCE = 20.0f;            // 이보다 가까이에서 볼 때만 움직인다 (m)
        private const float YAW_LIMIT = 28.0f;                  // 눈이 좌우로 돌아가는 한계 (도)
        private const float PITCH_UP_LIMIT = 12.0f;             // 위로 돌아가는 한계 (도)
        private const float PITCH_DOWN_LIMIT = 15.0f;           // 아래로 돌아가는 한계 (도)
        private const float GAZE_SPEED = 400.0f;                // 눈이 움직이는 빠르기 (도/초)
        private const float HOLD_MIN = 1.0f;                    // 한 곳을 보는 가장 짧은 시간 (초)
        private const float HOLD_MAX = 3.0f;                    // 한 곳을 보는 가장 긴 시간 (초)
        private const double VIEWER_CHANCE = 0.6;               // 보는 사람이 범위 안일 때 그쪽을 볼 확률
        private const double REST_CHANCE = 0.4;                 // 그 밖에 정면을 볼 확률
        private const float GLANCE_YAW = 15.0f;                 // 딴 곳을 볼 때 좌우 폭 (도)
        private const float GLANCE_PITCH = 6.0f;                // 딴 곳을 볼 때 상하 폭 (도)
        private const float BLINK_MIN = 2.0f;                   // 깜빡임 사이의 가장 짧은 시간 (초)
        private const float BLINK_MAX = 6.0f;                   // 깜빡임 사이의 가장 긴 시간 (초)
        private const float BLINK_CLOSE_TIME = 0.06f;           // 눈을 감는 시간 (초)
        private const float BLINK_HOLD_TIME = 0.04f;            // 다 감은 채 있는 시간 (초)
        private const float BLINK_OPEN_TIME = 0.1f;             // 눈을 뜨는 시간 (초)
        private const float LID_CLOSED_ANGLE = 38.0f;           // 눈을 다 감는 눈꺼풀 각도 (도)
        private const float LID_CLOSED_SCALE = 1.05f;           // 감을 때 눈알을 덮도록 키우는 비율
        private const float LID_FOLLOW = 0.6f;                  // 아래를 볼 때 눈꺼풀이 따라 내려오는 비율

        private readonly Bone _head;                            // 머리 뼈
        private readonly Bone[] _eyes = new Bone[2];            // 눈알 뼈 (왼쪽, 오른쪽)
        private readonly Bone[] _lids = new Bone[2];            // 위 눈꺼풀 뼈 (왼쪽, 오른쪽)
        private readonly Random _random;                        // 사람마다 다른 박자를 만든다
        private float _yaw;                                     // 지금 좌우 각도 (도, + 는 캐릭터의 왼쪽)
        private float _pitch;                                   // 지금 상하 각도 (도, + 는 위)
        private float _targetYaw;                               // 가려는 좌우 각도 (도)
        private float _targetPitch;                             // 가려는 상하 각도 (도)
        private bool _isWatchingViewer;                         // 보는 사람을 따라 보는 중인가
        private float _holdTime;                                // 볼 곳을 새로 정할 때까지 남은 시간 (초)
        private float _blinkWait;                               // 다음 깜빡임까지 남은 시간 (초)
        private float _blinkTime = -1.0f;                       // 깜빡이기 시작한 뒤 지난 시간 (초, 음수면 안 깜빡인다)

        /// <summary>
        /// 눈 뼈 4개와 머리 뼈가 모두 있는가
        /// </summary>
        public bool IsAvailable { get; }

        /// <summary>
        /// 보는 사람을 따라 보는 중인가
        /// </summary>
        public bool IsWatchingViewer => _isWatchingViewer;

        /// <summary>
        /// 뼈대에서 눈 뼈를 찾는다
        /// </summary>
        /// <param name="armature">뼈대</param>
        /// <param name="seed">난수 씨앗. 사람마다 다르게 준다</param>
        public EyeGaze(Armature armature, int seed)
        {
            _head = armature[HEAD_BONE];
            _eyes[0] = armature["mixamorig_LeftEye"];
            _eyes[1] = armature["mixamorig_RightEye"];
            _lids[0] = armature["mixamorig_LeftEyelid"];
            _lids[1] = armature["mixamorig_RightEyelid"];
            IsAvailable = _head != null && _eyes[0] != null && _eyes[1] != null && _lids[0] != null && _lids[1] != null;

            _random = new Random(seed);
            _blinkWait = NextRange(BLINK_MIN, BLINK_MAX);
        }

        /// <summary>
        /// 눈의 각도와 깜빡임을 갱신하고 눈 뼈의 변환을 덮어쓴다
        /// </summary>
        /// <param name="duration">지난 시간 (초)</param>
        /// <param name="model">캐릭터의 모델 행렬</param>
        /// <param name="animator">이번 프레임의 포즈를 만든 애니메이터</param>
        /// <param name="viewer">보는 사람의 월드 위치 (null = 없음)</param>
        public void Update(float duration, Matrix4x4f model, Animator animator, Vertex3f? viewer)
        {
            if (!IsAvailable || animator.CurrentMotion == null || viewer == null) return;

            Matrix4x4f headWorld = model * animator.RootTransforms[_head.Index];
            Matrix4x4f left = headWorld * _eyes[0].BoneMatrixSet.LocalBindTransform;
            Matrix4x4f right = headWorld * _eyes[1].BoneMatrixSet.LocalBindTransform;
            Vertex3f toViewer = viewer.Value - (left.Position + right.Position) * 0.5f;
            if (toViewer.Length() > ACTIVE_DISTANCE) return;

            // 눈 뼈의 축: x = 캐릭터의 왼쪽, y = 위, z = 앞
            float x = toViewer.Dot(GetAxis(left, 0));
            float y = toViewer.Dot(GetAxis(left, 1));
            float z = toViewer.Dot(GetAxis(left, 2));
            float viewerYaw = ToDegree(Math.Atan2(x, z));
            float viewerPitch = ToDegree(Math.Atan2(y, Math.Sqrt(x * x + z * z)));
            bool canSee = Math.Abs(viewerYaw) <= YAW_LIMIT && viewerPitch <= PITCH_UP_LIMIT && viewerPitch >= -PITCH_DOWN_LIMIT;

            UpdateGaze(duration, canSee, viewerYaw, viewerPitch);
            float closed = UpdateBlink(duration);
            Apply(animator, closed);
        }

        /// <summary>
        /// 볼 곳을 정하고 그쪽으로 눈을 옮긴다
        /// </summary>
        private void UpdateGaze(float duration, bool canSee, float viewerYaw, float viewerPitch)
        {
            _holdTime -= duration;
            if (_holdTime <= 0.0f || (_isWatchingViewer && !canSee))
            {
                _holdTime = NextRange(HOLD_MIN, HOLD_MAX);
                _isWatchingViewer = canSee && _random.NextDouble() < VIEWER_CHANCE;

                bool isRest = _random.NextDouble() < REST_CHANCE;
                _targetYaw = isRest ? 0.0f : NextRange(-GLANCE_YAW, GLANCE_YAW);
                _targetPitch = isRest ? 0.0f : NextRange(-GLANCE_PITCH, GLANCE_PITCH);
            }

            if (_isWatchingViewer)
            {
                _targetYaw = viewerYaw;
                _targetPitch = viewerPitch;
            }

            float step = GAZE_SPEED * duration;
            _yaw = MoveToward(_yaw, _targetYaw, step);
            _pitch = MoveToward(_pitch, _targetPitch, step);
        }

        /// <summary>
        /// 깜빡임을 갱신한다
        /// </summary>
        /// <returns>눈을 감은 정도 (0 = 뜸, 1 = 감음)</returns>
        private float UpdateBlink(float duration)
        {
            if (_blinkTime < 0.0f)
            {
                _blinkWait -= duration;
                if (_blinkWait > 0.0f) return 0.0f;

                _blinkTime = 0.0f;
                _blinkWait = NextRange(BLINK_MIN, BLINK_MAX);
                return 0.0f;
            }

            _blinkTime += duration;
            if (_blinkTime < BLINK_CLOSE_TIME) return _blinkTime / BLINK_CLOSE_TIME;

            float opened = (_blinkTime - BLINK_CLOSE_TIME - BLINK_HOLD_TIME) / BLINK_OPEN_TIME;
            if (opened < 1.0f) return Math.Min(1.0f, 1.0f - opened);

            _blinkTime = -1.0f;
            return 0.0f;
        }

        /// <summary>
        /// 눈알과 눈꺼풀 뼈의 변환을 덮어쓴다
        /// </summary>
        /// <param name="animator">애니메이터</param>
        /// <param name="closed">눈을 감은 정도 (0 ~ 1)</param>
        private void Apply(Animator animator, float closed)
        {
            Matrix4x4f eyeRotation = Matrix4x4f.RotatedY(_yaw) * Matrix4x4f.RotatedX(-_pitch);

            // 아래를 보는 만큼 눈꺼풀을 내려 두고, 남은 만큼을 깜빡임이 닫는다
            float lowered = Math.Max(0.0f, -_pitch) * LID_FOLLOW;
            float lidAngle = lowered + (LID_CLOSED_ANGLE - lowered) * closed;
            float lidScale = 1.0f + (LID_CLOSED_SCALE - 1.0f) * closed;
            Matrix4x4f lidRotation = Matrix4x4f.RotatedX(lidAngle) * Matrix4x4f.Scaled(lidScale, lidScale, lidScale);

            for (int i = 0; i < 2; i++)
            {
                SetLocal(animator, _eyes[i], eyeRotation);
                SetLocal(animator, _lids[i], lidRotation);
            }
        }

        /// <summary>
        /// 머리에 붙은 뼈 하나를 바인드 자세에서 `change` 만큼 바꾼다
        /// </summary>
        private void SetLocal(Animator animator, Bone bone, Matrix4x4f change)
        {
            BoneMatrixSet set = bone.BoneMatrixSet;
            Matrix4x4f local = set.LocalBindTransform * change;
            if (animator.WritesBones) set.LocalTransform = local;

            Matrix4x4f root = animator.RootTransforms[_head.Index] * local;
            animator.SetRootTransform(bone.Index, root);
            animator.SetAnimatedTransform(bone.Index, root * set.InverseBindPoseTransform);
        }

        /// <summary>
        /// 두 값 사이의 난수
        /// </summary>
        private float NextRange(float min, float max)
        {
            return min + (max - min) * (float)_random.NextDouble();
        }

        /// <summary>
        /// 변환의 축 하나를 단위 길이로 읽는다
        /// </summary>
        private static Vertex3f GetAxis(Matrix4x4f transform, uint column)
        {
            return new Vertex3f(transform[column, 0], transform[column, 1], transform[column, 2]).Normalized;
        }

        /// <summary>
        /// `value` 를 `target` 쪽으로 `step` 만큼만 옮긴다
        /// </summary>
        private static float MoveToward(float value, float target, float step)
        {
            if (Math.Abs(target - value) <= step) return target;
            return value + Math.Sign(target - value) * step;
        }

        /// <summary>
        /// 라디안을 도로 바꾼다
        /// </summary>
        private static float ToDegree(double radian)
        {
            return (float)(radian * 180.0 / Math.PI);
        }
    }
}
