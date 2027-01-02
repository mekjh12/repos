using Animates;
using AutoGenEnums;
using Common;
using Common.Abstractions;
using OpenGL;
using System;
using System.Collections.Generic;
using ZetaExt;

namespace Animate
{
    public class Human : Primate<HUMAN_ACTION>
    {
        FootPlacementIK _footIK;            // 발 배치 IK (경사, 턱에 두 발을 붙인다)

        ArmTwoBoneIK _leftArmTwoBoneIK;
        ArmTwoBoneIK _rightArmTwoBoneIK;

        ThreeBoneRoll _leftArmRollIK;
        ThreeBoneRoll _rightArmRollIK;

        ThreeBoneLookAtIK _threeBoneLookAtIK;

        EyeGaze _eyeGaze;                   // 눈동자와 눈 깜빡임
        HemSway _hemSway;                   // 도포 자락의 흔들림
        TrailSway _trailSway;               // 소매와 고름의 흔들림

        Vertex3f _testPoint;


        Bone _hip;

        Bone _head;
        Bone _neck;
        Bone _spine2;

        Bone _leftLeg;
        Bone _leftFoot;
        Bone _leftFootToe;
        Bone _rightLeg;
        Bone _rightFoot;
        Bone _rightFootToe;

        Bone _leftArm;
        Bone _leftForeArm;
        Bone _leftHand;
        Bone _rightArm;
        Bone _rightForeArm;
        Bone _rightHand;

        bool _isCrowd;                      // 여럿이 모이는 사람인가
        bool _isFootIKEnabled = false;      // 발 배치 IK 를 쓰는가 (지면 조회 함수도 있어야 동작한다)

        // 팔 IK 정보 추가
        bool _isWorldTarget = true;
        ArmTargetInfo _leftArmWorldTargetInfo;
        ArmTargetInfo _rightArmWorldTargetInfo;
        ArmTargetInfo _leftArmCharacterTargetInfo;
        ArmTargetInfo _rightArmCharacterTargetInfo;

        bool _isArmIKEnabled;
        bool _isArmRollEnabled = true;  // 팔 IK 뒤에 ThreeBoneRoll 을 적용하는가 (테스트에서 끌 수 있다)

        // 계산용 임시 변수
        Vertex3f _leftFootToeWorldPosition;
        Vertex3f _leftFootWorldPosition;
        Vertex3f _leftKneeWorldPosition;
        Vertex3f _rightFootToeWorldPosition;
        Vertex3f _rightFootWorldPosition;
        Vertex3f _rightKneeWorldPosition;

        Vertex3f _leftHandWorldPosition;
        Vertex3f _rightHandWorldPosition;

        Vertex3f _hipWorldPosition;
        Vertex3f _headWorldPosition;

        // 디버깅용
        Vertex3f[] _vertices;
        ColorShader _colorShader;

        public Vertex3f HipWorldPosition { get => _hipWorldPosition; }
        public Vertex3f LeftFootToeWorldPosition { get => _leftFootToeWorldPosition; }
        public Vertex3f RightFootToeWorldPosition { get => _rightFootToeWorldPosition; }
        public Vertex3f TestPoint { get => _testPoint; }
        public Bone RightFootToe { get => _rightFootToe; set => _rightFootToe = value; }
        public Bone LeftFootToe { get => _leftFootToe; set => _leftFootToe = value; }

        /// <summary>
        /// 왼팔 TwoBoneIK (디버그 표시와 측정용)
        /// </summary>
        public TwoBoneIK LeftArmIK => _leftArmTwoBoneIK;

        /// <summary>
        /// 오른팔 TwoBoneIK (디버그 표시와 측정용)
        /// </summary>
        public TwoBoneIK RightArmIK => _rightArmTwoBoneIK;

        /// <summary>
        /// 팔 IK 뒤에 롤(비틀림 분배)을 적용할지 여부
        /// </summary>
        public bool IsArmRollEnabled { get => _isArmRollEnabled; set => _isArmRollEnabled = value; }

        /// <summary>
        /// 발 배치 IK (디버그 표시와 측정용)
        /// </summary>
        public FootPlacementIK FootIK => _footIK;

        /// <summary>
        /// 발 배치 IK 를 쓰는가
        /// - `GroundHeightQuery` 가 있어야 동작한다
        /// > 포즈를 만든 직후, 팔 IK 보다 먼저 적용된다
        /// </summary>
        public bool IsFootIKEnabled
        {
            get => _isFootIKEnabled;
            set
            {
                if (value && !_isFootIKEnabled) _footIK.Reset();   // 켤 때 접지 기준을 새로 잡는다
                _isFootIKEnabled = value;
            }
        }

        /// <summary>
        /// 월드 x, y 의 지면 높이를 주는 함수 (발 배치 IK 용)
        /// - null 을 돌려주면 그 발은 보정하지 않는다
        /// </summary>
        public Func<float, float, float?> GroundHeightQuery
        {
            get => _footIK.GroundHeightQuery;
            set => _footIK.GroundHeightQuery = value;
        }

        /// <summary>
        /// 눈동자와 눈 깜빡임
        /// </summary>
        public EyeGaze Eyes => _eyeGaze;

        /// <summary>
        /// 이 사람을 보는 눈(카메라)의 월드 위치
        /// - 가까우면 눈을 움직이고, 앞에 있으면 쳐다본다
        /// - null 이면 눈을 움직이지 않는다
        /// </summary>
        public Vertex3f? ViewerPosition { get; set; }

        /// <summary>
        /// 이 사람에게 부는 바람 (월드, m/s). 도포 자락이 날린다
        /// </summary>
        public Vertex3f Wind
        {
            get => _hemSway.Wind;
            set
            {
                _hemSway.Wind = value;
                _trailSway.Wind = value;
            }
        }

        /// <summary>
        /// 여럿이 모이는 사람(마을 사람)인가
        /// - IK 를 쓰지 않으면 여러 스레드에서 함께 갱신한다
        /// - 자락과 소매를 한 프레임에 한 번만 푼다
        /// </summary>
        public bool IsCrowd
        {
            get => _isCrowd;
            set
            {
                _isCrowd = value;
                _hemSway.IsCoarse = value;
                _trailSway.IsCoarse = value;
            }
        }

        /// <summary>몸짓을 시작한다. 모션 위에 얹으므로 따로 모션을 바꾸지 않아도 된다.</summary>
        /// <param name="kind">종류. `None` 이면 그친다</param>
        /// <param name="depth">인사할 때 숙이는 각도 (도)</param>
        public void StartGesture(BodyGestureKind kind, float depth = 25.0f)
        {
            if (_animator.Gesture == null)
            {
                if (kind == BodyGestureKind.None) return;
                _animator.Gesture = new BodyGesture(_aniRig.Armature, _name.GetHashCode());
            }
            _animator.Gesture.Start(kind, depth);
        }

        /// <summary>
        /// 그림자를 가벼운 모양으로 그리는가. 옷차림이 있을 때만 쓴다
        /// </summary>
        public bool IsShadowFar { get; set; }

        /// <summary>
        /// 여러 스레드에서 함께 갱신해도 되는가. 발 IK 와 콜백(손 쥐기 등)은 함께 쓰는 뼈대를 고치므로 안 된다
        /// </summary>
        public override bool CanUpdateInParallel => _isCrowd && !_isFootIKEnabled
            && _updateBefore == null && _updateAfter == null && _animator.CanUpdateInParallel;

        public Human(string name, AnimRig aniRig) : base(name, aniRig, HUMAN_ACTION.A_T_POSE)
        {
            _colorShader = ShaderManager.Instance.GetShader<ColorShader>();

            SetupFootIK();
            SetupArmIK();
            SetupHeadIK();
            _eyeGaze = new EyeGaze(_aniRig.Armature, name.GetHashCode());
            _hemSway = new HemSway(_aniRig.Armature);
            _trailSway = new TrailSway(_aniRig.Armature);

            _hip = _aniRig.Armature[MIxAMORIG_BONENAME.mixamorig_Hips];
            _neck = _aniRig.Armature[MIxAMORIG_BONENAME.mixamorig_Neck];
            _spine2 = _aniRig.Armature[MIxAMORIG_BONENAME.mixamorig_Spine2];
        }

        private void SetupHeadIK()
        {
            _head = _aniRig.Armature[MIxAMORIG_BONENAME.mixamorig_Head];
            _neck = _aniRig.Armature[MIxAMORIG_BONENAME.mixamorig_Neck];
            _spine2 = _aniRig.Armature[MIxAMORIG_BONENAME.mixamorig_Spine2];

            _threeBoneLookAtIK = new ThreeBoneLookAtIK(_head, _neck, _spine2);
            _threeBoneLookAtIK.FirstLookAt.SetAngleLimits(90, 60);
            _threeBoneLookAtIK.SecondLookAt.SetAngleLimits(90, 60);
            _threeBoneLookAtIK.ThirdLookAt.SetAngleLimits(90, 60);
        }

        public void LookAt(Vertex3f targetPosition)
        {
            _threeBoneLookAtIK.LookAt(targetPosition, ModelMatrix, _animator);
        }

        private void SetupArmIK()
        {
            // 본 설정
            _leftArm = _aniRig.Armature[MIxAMORIG_BONENAME.mixamorig_LeftArm];
            _leftForeArm = _aniRig.Armature[MIxAMORIG_BONENAME.mixamorig_LeftForeArm];
            _leftHand = _aniRig.Armature[MIxAMORIG_BONENAME.mixamorig_LeftHand];

            _rightArm = _aniRig.Armature[MIxAMORIG_BONENAME.mixamorig_RightArm];
            _rightForeArm = _aniRig.Armature[MIxAMORIG_BONENAME.mixamorig_RightForeArm];
            _rightHand = _aniRig.Armature[MIxAMORIG_BONENAME.mixamorig_RightHand];

            // TwoBoneIK 생성
            _leftArmTwoBoneIK = new ArmTwoBoneIK(_leftArm, _leftForeArm, _leftHand, true);
            _rightArmTwoBoneIK = new ArmTwoBoneIK(_rightArm, _rightForeArm, _rightHand, false);

            _leftArmRollIK = new ThreeBoneRoll(_leftArm, _leftForeArm, _leftHand, LocalSpaceAxis.Y);
            _rightArmRollIK = new ThreeBoneRoll(_rightArm, _rightForeArm, _rightHand, LocalSpaceAxis.Y);

            // 관절 제약조건 설정
            //AddSwingTwistConstraint(MIxAMORIG_BONENAME.mixamorig_LeftArm, 110, 30, LocalSpaceAxis.Y);
            //AddSwingTwistConstraint(MIxAMORIG_BONENAME.mixamorig_LeftForeArm, 110, 30, LocalSpaceAxis.Y);
            //AddSwingTwistConstraint(MIxAMORIG_BONENAME.mixamorig_RightArm, 110, 30, LocalSpaceAxis.Y);
            //AddSwingTwistConstraint(MIxAMORIG_BONENAME.mixamorig_RightForeArm, 110, 30, LocalSpaceAxis.Y);
        }

        private void SetupFootIK()
        {
            _leftFootToe = _aniRig.Armature[MIxAMORIG_BONENAME.mixamorig_LeftToeBase];
            _rightFootToe = _aniRig.Armature[MIxAMORIG_BONENAME.mixamorig_RightToeBase];
            _leftFoot = _aniRig.Armature[MIxAMORIG_BONENAME.mixamorig_LeftFoot];
            _rightFoot = _aniRig.Armature[MIxAMORIG_BONENAME.mixamorig_RightFoot];
            _leftLeg = _aniRig.Armature[MIxAMORIG_BONENAME.mixamorig_LeftLeg];
            _rightLeg = _aniRig.Armature[MIxAMORIG_BONENAME.mixamorig_RightLeg];

            // 생성자에서 `_hip` 보다 먼저 불리므로 엉덩이 본은 여기서 직접 찾는다
            _footIK = new FootPlacementIK(
                _aniRig.Armature[MIxAMORIG_BONENAME.mixamorig_Hips],
                _aniRig.Armature[MIxAMORIG_BONENAME.mixamorig_LeftUpLeg],
                _leftLeg,
                _leftFoot,
                _leftFootToe,
                _aniRig.Armature[MIxAMORIG_BONENAME.mixamorig_RightUpLeg],
                _rightLeg,
                _rightFoot,
                _rightFootToe);

        }
        // ====== 팔 IK 메서드 (신규) ======

        /// <summary>
        /// 팔꿈치가 향할 방향을 정한다. null 이면 IK 가 목표의 자리에서 구한다
        /// </summary>
        /// <param name="isLeft">true면 왼팔</param>
        /// <param name="pole">월드 방향</param>
        public void SetArmPole(bool isLeft, Vertex3f? pole)
        {
            if ((isLeft ? _leftArmTwoBoneIK : _rightArmTwoBoneIK) is ArmTwoBoneIK arm) arm.Pole = pole;
        }

        /// <summary>
        /// 팔 타겟 위치 설정
        /// </summary>
        public void SetArmWorldTarget(bool isLeft, Vertex3f targetPosition, Vertex3f lookat)
        {
            _isWorldTarget = true;

            if (isLeft)
                _leftArmWorldTargetInfo = new ArmTargetInfo
                {
                    HasTarget = true,
                    TargetPosition = targetPosition,
                    LookAt = lookat
                };
            else
                _rightArmWorldTargetInfo = new ArmTargetInfo
                {
                    HasTarget = true,
                    TargetPosition = targetPosition,
                    LookAt = lookat
                };
        }

        public void SetArmCharaterSpaceTarget(bool isLeft, Vertex3f targetPosition, Vertex3f lookat)
        {
            _isWorldTarget = false;

            if (isLeft)
                _leftArmCharacterTargetInfo = new ArmTargetInfo
                {
                    HasTarget = true,
                    TargetPosition = targetPosition,
                    LookAt = lookat
                };
            else
                _rightArmCharacterTargetInfo = new ArmTargetInfo
                {
                    HasTarget = true,
                    TargetPosition = targetPosition,
                    LookAt = lookat
                };
        }

        /// <summary>
        /// 팔 타겟 해제
        /// </summary>
        public void ClearArmTarget(bool isLeft)
        {
            if (isLeft)
                _leftArmWorldTargetInfo.HasTarget = false;
            else
                _rightArmWorldTargetInfo.HasTarget = false;
        }

        /// <summary>
        /// 팔 IK 적용
        /// </summary>
        public Vertex3f ApplyArmIK()
        {
            if (_isWorldTarget)
            {
                // 월드 좌표 타겟 IK 적용
                if (_leftArmWorldTargetInfo.HasTarget)
                {
                    _leftArmTwoBoneIK.Solve(
                        _leftArmWorldTargetInfo.TargetPosition,
                        _transform.Forward,
                        ModelMatrix,
                        _animator);

                    if (_isArmRollEnabled) _leftArmRollIK.Solve(_hipWorldPosition, ModelMatrix, _animator);
                }

                if (_rightArmWorldTargetInfo.HasTarget)
                {
                    _rightArmTwoBoneIK.Solve(
                        _rightArmWorldTargetInfo.TargetPosition,
                        _transform.Forward,
                        ModelMatrix,
                        _animator);

                    if (_isArmRollEnabled) _rightArmRollIK.Solve(_hipWorldPosition, ModelMatrix, _animator);
                }

                return Vertex3f.Zero;
            }
            else
            {
                // 캐릭터 로컬 좌표 타겟 IK 적용
                if (_leftArmCharacterTargetInfo.HasTarget)
                {
                    Matrix4x4f worldTransform = ModelMatrix * _animator.GetRootTransform(_leftHand);
                    Vertex3f target = worldTransform.Rot3x3f() * _leftArmCharacterTargetInfo.TargetPosition
                        + worldTransform.Position;

                    _leftArmTwoBoneIK.Solve(
                        target,
                        _transform.Forward,
                        ModelMatrix,
                        _animator);

                    if (_isArmRollEnabled) _leftArmRollIK.Solve(_hipWorldPosition, ModelMatrix, _animator);

                    return target;
                }

                return Vertex3f.Zero;
            }
        }

        /// <summary>
        /// 팔 IK 의 1번 관절(어깨) 월드 위치를 현재 포즈에서 구한다.
        /// </summary>
        /// <param name="isLeft">true면 왼팔, false면 오른팔</param>
        public Vertex3f GetArmRootPosition(bool isLeft)
        {
            Bone upper = isLeft ? _leftArm : _rightArm;
            return (ModelMatrix * _animator.RootTransforms[upper.Index]).Position;
        }

        /// <summary>
        /// 손 월드 위치 가져오기
        /// </summary>
        public Vertex3f GetLeftHandPosition()
        {
            _leftHandWorldPosition = (ModelMatrix * _animator.RootTransforms[_leftHand.Index]).Position;
            return _leftHandWorldPosition;
        }

        public Vertex3f GetRightHandPosition()
        {
            _rightHandWorldPosition = (ModelMatrix * _animator.RootTransforms[_rightHand.Index]).Position;
            return _rightHandWorldPosition;
        }

        public Vertex3f GetLeftFootToePosition()
        {
            _leftFootToeWorldPosition = (ModelMatrix * _animator.RootTransforms[_leftFootToe.Index]).Position;
            return _leftFootToeWorldPosition;
        }

        public Vertex3f GetRightFootToePosition()
        {
            _rightFootToeWorldPosition = (ModelMatrix * _animator.RootTransforms[_rightFootToe.Index]).Position;
            return _rightFootToeWorldPosition;
        }

        protected void AddHingeConstraint(string boneName, float minBendAngle, float maxBendAngle, float minTwistAngle, float maxTwistAngle, LocalSpaceAxis axis)
        {
            Bone bone = _aniRig.Armature[boneName];
            HingeConstraint constraint = new HingeConstraint(bone, minBendAngle, maxBendAngle, minTwistAngle, maxTwistAngle, axis);
            bone.SetJointConstraint(constraint);
        }

        protected void AddSwingTwistConstraint(string boneName, float swingAngle, float twistAngle, LocalSpaceAxis forward)
        {
            Bone bone = _aniRig.Armature[boneName];
            SwingTwistConstraint constraint = new SwingTwistConstraint(bone, swingAngle, -twistAngle, twistAngle, forward);
            bone.SetJointConstraint(constraint);
        }

        private void AddJointSphericalConstraint(string boneName, float coneAngle, float twistAngle, LocalSpaceAxis forward, LocalSpaceAxis up)
        {
            Bone bone = _aniRig.Armature[boneName];
            SphericalConstraint constraint = new SphericalConstraint(bone, coneAngle, twistAngle, forward, up);
            bone.SetJointConstraint(constraint);
        }

        public override HUMAN_ACTION RandomAction => (HUMAN_ACTION)Rand.NextInt(0, (int)(HUMAN_ACTION.RANDOM - 1));

        public override void SetMotionImmediately(HUMAN_ACTION action)
        {
            if (action == HUMAN_ACTION.RANDOM) action = RandomAction;
            SetMotion(HumanActions.ActionMap[action], transitionDuration: 0.0f);
        }

        public override void SetMotion(HUMAN_ACTION action)
        {
            if (action == HUMAN_ACTION.RANDOM) action = RandomAction;
            SetMotion(HumanActions.ActionMap[action]);
        }

        public override void SetMotionOnce(HUMAN_ACTION action)
        {
            if (action == HUMAN_ACTION.RANDOM) action = RandomAction;
            SetMotionOnce(HumanActions.ActionMap[action]);
        }

        protected override string GetActionName(HUMAN_ACTION action)
        {
            return action.IsCommonAction() ? action.GetName() : HumanActions.GetActionName(action);
        }


        /// <summary>
        /// # 손 감싸쥐기
        /// 손가락(엄지 제외)을 `intensity` 도만큼 구부려 손을 감싸쥔다
        ///
        /// ## 동작
        /// 1. 손가락 뼈를 한 번만 모아 둔다 (매 프레임 찾지 않는다)
        /// 2. 매 프레임 애니메이터가 포즈를 만든 직후(`_updateAfter`)에 손가락의 로컬 변환을 `바인드 포즈 * X축 회전` 으로 덮어쓴다
        /// 3. 손 아래 뼈대의 변환과 스키닝 행렬을 다시 계산한다
        ///
        /// ---
        /// > 이미 접고 있을 때 다시 부르면 새 `intensity` 로 바꾼다
        /// > `UnfoldHand` 로 풀면 다음 갱신에서 모션이 포즈를 다시 만들어 원래대로 돌아온다
        /// ! 손가락 포즈는 모션을 무시하고 바인드 포즈에서 회전시킨다. 손가락 모션이 있어도 접힌 동안은 쓰이지 않는다
        /// </summary>
        /// <param name="isLeft">왼손이면 true</param>
        /// <param name="intensity">구부리는 각도 (도)</param>
        public void FoldHand(bool isLeft, float intensity = 60.0f)
        {
            UnfoldHand(isLeft);   // 이미 접고 있으면 풀고 새 각도로 다시 만든다

            string handName = (isLeft ? "LeftHand" : "RightHand");
            Bone hand = AniRig.Armature["mixamorig_" + handName];
            if (hand == null) return;

            // 손가락 뼈(엄지 제외)를 한 번만 모아 둔다
            List<Bone> fingers = new List<Bone>();
            foreach (Bone bone in hand.GetCachedBFSList(includeSelf: false))
            {
                if (bone.Name.IndexOf("Thumb") < 0) fingers.Add(bone);
            }

            Matrix4x4f curl = Matrix4x4f.RotatedX(intensity);

            Action action = () =>
            {
                for (int i = 0; i < fingers.Count; i++)
                {
                    BoneMatrixSet set = fingers[i].BoneMatrixSet;
                    set.LocalTransform = set.LocalBindTransform * curl;
                }

                // 손 아래 모든 뼈대의 변환과 스키닝 행렬을 다시 계산한다
                hand.UpdateAnimatorTransforms(_animator, isSelfIncluded: false);
            };

            _actions["fold" + handName] = action;
            _updateAfter += action;
        }

        /// <summary>
        /// 손 감싸쥐기를 푼다. 접고 있지 않으면 아무것도 하지 않는다.
        /// </summary>
        /// <param name="isLeft">왼손이면 true</param>
        public void UnfoldHand(bool isLeft)
        {
            string keyName = "fold" + (isLeft ? "Left" : "Right") + "Hand";
            if (_actions.ContainsKey(keyName))
            {
                Action action = _actions[keyName];
                _updateAfter -= action;
                _actions.Remove(keyName);
            }
        }

        public override void Render(Camera camera, Matrix4x4f vp, AnimateShader ashader)
        {
            base.Render(camera, vp, ashader);

            /*
            // 디버깅용 발끝 위치 렌더링
            Renderer3d.RenderPoint(_colorShader, _leftKneeWorldPosition, camera, new Vertex4f(1, 1, 0, 1), 0.015f);
            Renderer3d.RenderPoint(_colorShader, _leftFootWorldPosition, camera, new Vertex4f(1, 1, 0, 1), 0.015f);
            Renderer3d.RenderPoint(_colorShader, _leftFootToeWorldPosition, camera, new Vertex4f(1, 1, 0, 1), 0.015f);
            
            // 디버깅용 손 위치 렌더링
            if (_leftArmWorldTargetInfo.HasTarget)
            {
                Renderer3d.RenderPoint(_colorShader, _leftHandWorldPosition, camera, new Vertex4f(0, 1, 0, 1), 0.02f);
                Renderer3d.RenderPoint(_colorShader, _leftArmWorldTargetInfo.TargetPosition, camera, new Vertex4f(1, 0, 0, 1), 0.025f);
            }

            if (_rightArmWorldTargetInfo.HasTarget)
            {
                Renderer3d.RenderPoint(_colorShader, _rightHandWorldPosition, camera, new Vertex4f(0, 1, 0, 1), 0.02f);
                Renderer3d.RenderPoint(_colorShader, _rightArmWorldTargetInfo.TargetPosition, camera, new Vertex4f(1, 0, 0, 1), 0.025f);
            }
            */
        }

        /// <summary>
        /// 애니메이션을 갱신하고 발 배치 IK 를 적용한 뒤 주요 본(엉덩이, 머리, 발, 무릎, 손)의 월드 위치를 다시 구한다
        /// 1. 애니메이터 포즈, `updateAfter`
        /// 2. 발 배치 IK (`IsFootIKEnabled`)
        /// 3. 주요 본 월드 위치
        /// 4. 눈동자와 깜빡임 (`ViewerPosition` 이 가까울 때)
        /// 5. 도포 자락, 소매와 고름 (그런 뼈가 있는 옷을 입었을 때)
        /// ! 위치는 갱신 시점에 한 번만 구해 둔다. 팔 IK 로 포즈를 바꾼 뒤에는 값이 낡을 수 있다
        /// </summary>
        /// <param name="duration">지난 시간 (초)</param>
        public override void UpdateSeconds(float duration)
        {
            // 함께 갱신하는 동안에는 모두가 쓰는 뼈대에 적지 않는다
            _animator.WritesBones = !CanUpdateInParallel;

            _animator.Gesture?.Advance(duration);

            // 기본 업데이트 수행(최종 애니메이션 행렬 갱신 등)
            base.UpdateSeconds(duration);

            // 발 배치 IK: 골반을 내리면 상체도 움직이므로 아래 월드 위치 계산보다 먼저 한다
            if (_isFootIKEnabled) _footIK.Apply(duration, ModelMatrix, _transform.Forward, _animator);

            _hipWorldPosition = (ModelMatrix * _animator.RootTransforms[_hip.Index]).Position;
            _headWorldPosition = (ModelMatrix * _animator.RootTransforms[_head.Index]).Position;

            // 발끝의 월드좌표 계산
            _leftFootToeWorldPosition = (ModelMatrix * _animator.RootTransforms[_leftFootToe.Index]).Position;
            _rightFootToeWorldPosition = (ModelMatrix * _animator.RootTransforms[_rightFootToe.Index]).Position;
            _leftFootWorldPosition = (ModelMatrix * _animator.RootTransforms[_leftFoot.Index]).Position;
            _rightFootWorldPosition = (ModelMatrix * _animator.RootTransforms[_rightFoot.Index]).Position;
            _leftKneeWorldPosition = (ModelMatrix * _animator.RootTransforms[_leftLeg.Index]).Position;
            _rightKneeWorldPosition = (ModelMatrix * _animator.RootTransforms[_rightLeg.Index]).Position;

            // 손의 월드좌표 계산
            _leftHandWorldPosition = (ModelMatrix * _animator.RootTransforms[_leftHand.Index]).Position;
            _rightHandWorldPosition = (ModelMatrix * _animator.RootTransforms[_rightHand.Index]).Position;

            // 눈: 머리 자세가 정해진 뒤에 눈 뼈를 돌린다
            _eyeGaze.Update(duration, ModelMatrix, _animator, ViewerPosition);

            // 자락: 골반과 다리가 정해진 뒤에 자락 뼈를 돌린다. 벗었으면 다음에 입을 때 본래 모양에서 시작한다
            if (_outfit != null && _outfit.HasHem) _hemSway.Update(duration, ModelMatrix, _animator, ViewerPosition);
            else _hemSway.Reset();

            // 소매와 고름: 고름의 아래쪽이 자락 위에 얹히므로 자락 다음에 한다
            if (_outfit != null && _outfit.HasTrail) _trailSway.Update(duration, ModelMatrix, _animator, _outfit.HasHem, ViewerPosition);
            else _trailSway.Reset();
        }
    }

    /// <summary>
    /// 팔 하나의 타겟 정보
    /// </summary>
    public struct ArmTargetInfo
    {
        public bool HasTarget;
        public Vertex3f TargetPosition;
        public Vertex3f LookAt;
    }

    public static class MIxAMORIG_BONENAME
    {
        // Hips (Root)
        public const string mixamorig_Hips = "mixamorig_Hips";

        // Spine
        public const string mixamorig_Spine = "mixamorig_Spine";
        public const string mixamorig_Spine1 = "mixamorig_Spine1";
        public const string mixamorig_Spine2 = "mixamorig_Spine2";

        // Neck and Head
        public const string mixamorig_Neck = "mixamorig_Neck";
        public const string mixamorig_Head = "mixamorig_Head";
        public const string mixamorig_HeadTop_End = "mixamorig_HeadTop_End";

        // Left Leg
        public const string mixamorig_LeftUpLeg = "mixamorig_LeftUpLeg";
        public const string mixamorig_LeftLeg = "mixamorig_LeftLeg";
        public const string mixamorig_LeftFoot = "mixamorig_LeftFoot";
        public const string mixamorig_LeftToeBase = "mixamorig_LeftToeBase";
        public const string mixamorig_LeftToe_End = "mixamorig_LeftToe_End";

        // Right Leg
        public const string mixamorig_RightUpLeg = "mixamorig_RightUpLeg";
        public const string mixamorig_RightLeg = "mixamorig_RightLeg";
        public const string mixamorig_RightFoot = "mixamorig_RightFoot";
        public const string mixamorig_RightToeBase = "mixamorig_RightToeBase";
        public const string mixamorig_RightToe_End = "mixamorig_RightToe_End";

        // Left Arm
        public const string mixamorig_LeftShoulder = "mixamorig_LeftShoulder";
        public const string mixamorig_LeftArm = "mixamorig_LeftArm";
        public const string mixamorig_LeftForeArm = "mixamorig_LeftForeArm";
        public const string mixamorig_LeftHand = "mixamorig_LeftHand";

        // Left Hand Fingers
        public const string mixamorig_LeftHandThumb1 = "mixamorig_LeftHandThumb1";
        public const string mixamorig_LeftHandThumb2 = "mixamorig_LeftHandThumb2";
        public const string mixamorig_LeftHandThumb3 = "mixamorig_LeftHandThumb3";
        public const string mixamorig_LeftHandThumb4 = "mixamorig_LeftHandThumb4";
        public const string mixamorig_LeftHandIndex1 = "mixamorig_LeftHandIndex1";
        public const string mixamorig_LeftHandIndex2 = "mixamorig_LeftHandIndex2";
        public const string mixamorig_LeftHandIndex3 = "mixamorig_LeftHandIndex3";
        public const string mixamorig_LeftHandIndex4 = "mixamorig_LeftHandIndex4";
        public const string mixamorig_LeftHandMiddle1 = "mixamorig_LeftHandMiddle1";
        public const string mixamorig_LeftHandMiddle2 = "mixamorig_LeftHandMiddle2";
        public const string mixamorig_LeftHandMiddle3 = "mixamorig_LeftHandMiddle3";
        public const string mixamorig_LeftHandMiddle4 = "mixamorig_LeftHandMiddle4";
        public const string mixamorig_LeftHandRing1 = "mixamorig_LeftHandRing1";
        public const string mixamorig_LeftHandRing2 = "mixamorig_LeftHandRing2";
        public const string mixamorig_LeftHandRing3 = "mixamorig_LeftHandRing3";
        public const string mixamorig_LeftHandRing4 = "mixamorig_LeftHandRing4";
        public const string mixamorig_LeftHandPinky1 = "mixamorig_LeftHandPinky1";
        public const string mixamorig_LeftHandPinky2 = "mixamorig_LeftHandPinky2";
        public const string mixamorig_LeftHandPinky3 = "mixamorig_LeftHandPinky3";
        public const string mixamorig_LeftHandPinky4 = "mixamorig_LeftHandPinky4";

        // Right Arm
        public const string mixamorig_RightShoulder = "mixamorig_RightShoulder";
        public const string mixamorig_RightArm = "mixamorig_RightArm";
        public const string mixamorig_RightForeArm = "mixamorig_RightForeArm";
        public const string mixamorig_RightHand = "mixamorig_RightHand";

        // Right Hand Fingers
        public const string mixamorig_RightHandThumb1 = "mixamorig_RightHandThumb1";
        public const string mixamorig_RightHandThumb2 = "mixamorig_RightHandThumb2";
        public const string mixamorig_RightHandThumb3 = "mixamorig_RightHandThumb3";
        public const string mixamorig_RightHandThumb4 = "mixamorig_RightHandThumb4";
        public const string mixamorig_RightHandIndex1 = "mixamorig_RightHandIndex1";
        public const string mixamorig_RightHandIndex2 = "mixamorig_RightHandIndex2";
        public const string mixamorig_RightHandIndex3 = "mixamorig_RightHandIndex3";
        public const string mixamorig_RightHandIndex4 = "mixamorig_RightHandIndex4";
        public const string mixamorig_RightHandMiddle1 = "mixamorig_RightHandMiddle1";
        public const string mixamorig_RightHandMiddle2 = "mixamorig_RightHandMiddle2";
        public const string mixamorig_RightHandMiddle3 = "mixamorig_RightHandMiddle3";
        public const string mixamorig_RightHandMiddle4 = "mixamorig_RightHandMiddle4";
        public const string mixamorig_RightHandRing1 = "mixamorig_RightHandRing1";
        public const string mixamorig_RightHandRing2 = "mixamorig_RightHandRing2";
        public const string mixamorig_RightHandRing3 = "mixamorig_RightHandRing3";
        public const string mixamorig_RightHandRing4 = "mixamorig_RightHandRing4";
        public const string mixamorig_RightHandPinky1 = "mixamorig_RightHandPinky1";
        public const string mixamorig_RightHandPinky2 = "mixamorig_RightHandPinky2";
        public const string mixamorig_RightHandPinky3 = "mixamorig_RightHandPinky3";
        public const string mixamorig_RightHandPinky4 = "mixamorig_RightHandPinky4";
    }


}