using Animate;
using Characters;
using Common;
using Common.Abstractions;
using OpenGL;
using System;
using System.Windows.Forms;
using ZetaExt;

namespace csgl3d
{
    /// <summary>
    /// # 팔 IK 테스트 (임시)
    ///
    /// 플레이어(`Human`)의 팔 `TwoBoneIK` 를 폼에서 시험한다. 확인이 끝나면 이 파일만 지운다.
    ///
    /// ## 연결 위치
    /// 1. `UpdateFrame` -> `PrepareCharacters` 바로 뒤에서 `UpdateIkTest`
    /// 2. `BlitToScreen` -> 디퍼드 합성 뒤에서 `RenderIkTestMarkers`
    /// 3. `KeyUpEvent` -> 핫바 키 처리 앞에서 `HandleIkTestKey`
    ///
    /// ## 키 (Ctrl + 숫자열, 숫자패드도 같은 번호로 동작)
    /// | 키 | 동작 |
    /// |---|---|
    /// | Ctrl+0 | IK 테스트 켜기/끄기 |
    /// | Ctrl+5 | 시나리오 순환 |
    /// | Ctrl+4 / Ctrl+6 | 타겟 좌 / 우 |
    /// | Ctrl+8 / Ctrl+2 | 타겟 위 / 아래 |
    /// | Ctrl+7 / Ctrl+9 | 타겟 앞 / 뒤 |
    /// | Ctrl+1 | 팔 선택: 왼쪽 -> 오른쪽 -> 양쪽 |
    /// | Ctrl+3 | 롤(ThreeBoneRoll) 켜기/끄기 |
    /// | Ctrl+. | 마커 켜기/끄기 |
    /// | Ctrl+- | 측정 최대값 초기화 |
    /// | Ctrl+= | 손가락 감싸쥐기 켜기/끄기 (IK 테스트가 꺼져 있어도 동작) |
    ///
    /// > Ctrl 없는 숫자열은 핫바가 쓰므로 Ctrl 을 함께 눌러야 한다
    /// > `HandleHotbarKey` 보다 먼저 불러야 Ctrl 을 먼저 뗀 경우를 막을 수 있다
    /// > 포즈는 매 프레임 `Model.Update` 가 키프레임으로 다시 만든다. 그래서 IK 는 그 직후 한 번만 적용한다
    /// ! 곡괭이질 중에는 팔 IK 가 모션을 덮어쓰니 시험 중에는 곡괭이질을 하지 않는다
    /// </summary>
    public partial class FormTerrain2
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const float IK_TEST_MOVE_STEP = 0.05f;          // 수동 타겟을 한 번에 옮기는 거리 (m)
        private const float IK_TEST_DEFAULT_FORWARD = 0.4f;     // 수동 타겟의 처음 앞쪽 거리 (m)
        private const float IK_TEST_ORBIT_RADIUS = 0.25f;       // 원 궤도 시나리오의 반지름 (m)
        private const float IK_TEST_ORBIT_PERIOD = 4.0f;        // 원 궤도 시나리오의 한 바퀴 시간 (초)
        private const float IK_TEST_FALLBACK_REACH = 0.7f;      // 팔 길이를 아직 모를 때 쓰는 값 (m)
        private const float IK_TEST_OVER_REACH_RATIO = 1.5f;    // 도달 밖 시나리오: 최대 도달 거리의 배수
        private const float IK_TEST_MIN_REACH_MARGIN = 0.01f;   // 최소 도달 시나리오: 최소 도달 거리에 더하는 값 (m)
        private const float IK_TEST_ABOVE_HEAD = 0.3f;          // 폴 소실 시나리오: 어깨 높이 위로 올리는 값 (m)
        private const float IK_TEST_HAND_ERROR_LIMIT = 0.01f;   // 손 오차 허용치 (m)
        private const float IK_TEST_ELBOW_JUMP_LIMIT = 0.05f;   // 프레임당 팔꿈치 이동 허용치 (m)
        private const float IK_TEST_HUD_INTERVAL = 0.2f;        // HUD 문구 갱신 주기 (초)
        private const float IK_TEST_POLE_LENGTH = 0.1f;         // 폴벡터 선 길이 (m)
        private const int IK_TEST_LINE_DOTS = 10;               // 마커 선 하나를 이루는 점 개수
        private const float IK_TEST_LINE_DOT_SIZE = 0.006f;     // 마커 선을 이루는 점 크기 (m)
        private const int IK_TEST_ARM_LEFT = 0;                 // 팔 선택: 왼쪽
        private const int IK_TEST_ARM_RIGHT = 1;                // 팔 선택: 오른쪽
        private const int IK_TEST_ARM_BOTH = 2;                 // 팔 선택: 양쪽
        private const int IK_TEST_LOG_HAND = 1;                 // 이상 로그 비트: 손 오차
        private const int IK_TEST_LOG_JUMP = 2;                 // 이상 로그 비트: 팔꿈치 점프
        private const int IK_TEST_LOG_NAN = 4;                  // 이상 로그 비트: NaN
        private const float IK_TEST_FOLD_ANGLE = 60f;           // 손가락 감싸쥐기 각도 (도)
        private static readonly string[] IK_TEST_SCENARIO_NAMES =    // 시나리오 번호 -> 이름
        {
            "수동", "고정+재생", "어깨 겹침", "도달 밖", "최소 도달", "폴 소실", "원 궤도"
        };

        // ── 멤버 ─────────────────────────────────────────────────────
        private bool _isIkTestOn = false;                      // IK 테스트 켜짐 여부
        private bool _isIkTestMarkers = true;                   // 마커 표시 여부
        private bool _isIkTestHudReady = false;                 // HUD 문구를 만들었는가
        private bool _isIkTestHandFolded = false;               // 손가락을 감싸쥐고 있는가 (Ctrl+=)
        private int _ikTestArm = IK_TEST_ARM_LEFT;              // 대상 팔
        private int _ikTestScenario = 0;                        // 현재 시나리오 번호
        private float _ikTestTime = 0f;                         // 현재 시나리오 경과 시간 (초)
        private float _ikTestHudTimer = 0f;                     // HUD 갱신 주기 제한
        private Vertex3f _ikTestOffset = new Vertex3f(0f, IK_TEST_DEFAULT_FORWARD, 0f);   // 수동 타겟의 어깨 기준 오프셋 (x 오른쪽, y 앞, z 위)
        private readonly Vertex3f[] _ikTestFixed = new Vertex3f[2];       // 고정 시나리오의 월드 타겟 (왼쪽, 오른쪽)
        private bool _isIkTestFixedSet = false;                 // 고정 타겟을 정했는가

        private readonly bool[] _ikTestActive = new bool[2];    // 이번 프레임에 팔별로 IK 를 적용했는가
        private readonly Vertex3f[] _ikTestTargets = new Vertex3f[2];     // 이번 프레임의 팔별 타겟
        private readonly Vertex3f[] _ikTestHands = new Vertex3f[2];       // IK 뒤 팔별 실제 손 위치
        private readonly Vertex3f[] _ikTestPrevElbow = new Vertex3f[2];   // 이전 프레임의 팔별 팔꿈치 위치
        private readonly bool[] _ikTestHasPrev = new bool[2];   // 이전 팔꿈치 위치가 있는가
        private float _ikTestHandError = 0f;                    // 마지막 손 오차 (m, 대표 팔)
        private float _ikTestMaxHandError = 0f;                 // 손 오차 최대값 (m)
        private float _ikTestMaxElbowJump = 0f;                 // 팔꿈치 점프 최대값 (m)
        private int _ikTestNanCount = 0;                        // NaN 이 나온 횟수
        private int _ikTestLogMask = 0;                         // 이번 시나리오에서 이미 남긴 이상 로그 비트

        // ── 공개 함수 ────────────────────────────────────────────────

        /// <summary>
        /// Ctrl+숫자열(또는 숫자패드)로 IK 테스트를 조작한다. 처리했으면 true.
        /// 켜기(0) 외의 키는 테스트가 켜진 동안에만 처리한다.
        /// </summary>
        private bool HandleIkTestKey(KeyEventArgs e)
        {
            Keys key = NormalizeIkTestKey(e);
            if (key == Keys.None) return false;

            if (key == Keys.NumPad0)
            {
                SetIkTestOn(!_isIkTestOn);
                return true;
            }

            if (key == Keys.Add)
            {
                ToggleIkTestHandFold();
                return true;
            }

            if (!_isIkTestOn) return false;

            switch (key)
            {
                case Keys.NumPad5: CycleIkTestScenario(); return true;
                case Keys.NumPad4: MoveIkTestOffset(-IK_TEST_MOVE_STEP, 0f, 0f); return true;
                case Keys.NumPad6: MoveIkTestOffset(IK_TEST_MOVE_STEP, 0f, 0f); return true;
                case Keys.NumPad8: MoveIkTestOffset(0f, 0f, IK_TEST_MOVE_STEP); return true;
                case Keys.NumPad2: MoveIkTestOffset(0f, 0f, -IK_TEST_MOVE_STEP); return true;
                case Keys.NumPad7: MoveIkTestOffset(0f, IK_TEST_MOVE_STEP, 0f); return true;
                case Keys.NumPad9: MoveIkTestOffset(0f, -IK_TEST_MOVE_STEP, 0f); return true;
                case Keys.NumPad1: CycleIkTestArm(); return true;
                case Keys.NumPad3: ToggleIkTestRoll(); return true;
                case Keys.Decimal:
                    _isIkTestMarkers = !_isIkTestMarkers;
                    _hudGroup.SetText("culled", $"IK 마커 {(_isIkTestMarkers ? "ON" : "OFF")}");
                    return true;
                case Keys.Divide:
                    ResetIkTestStats();
                    _hudGroup.SetText("culled", "IK 측정 초기화");
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 매 프레임: 시나리오 타겟을 계산해 팔 IK 를 적용하고 결과를 잰다.
        /// `PrepareCharacters` 가 포즈를 새로 만든 직후에 불러야 한다.
        /// </summary>
        private void UpdateIkTest(float duration)
        {
            if (!_isIkTestOn) return;

            Character player = _characters?.Player;
            if (_human == null || player == null || !_isActorPlaced)
            {
                _ikTestActive[0] = false;
                _ikTestActive[1] = false;
                return;
            }

            _ikTestTime += duration;

            // 캐릭터 기준 축 (x 오른쪽, y 앞, z 위)
            Vertex3f forward, right;
            GetIkTestAxes(player.Forward, out forward, out right);

            for (int side = 0; side < 2; side++)
            {
                bool isLeft = side == IK_TEST_ARM_LEFT;
                bool use = _ikTestArm == IK_TEST_ARM_BOTH || _ikTestArm == side;

                if (!use)
                {
                    if (_ikTestActive[side]) _human.ClearArmTarget(isLeft);
                    _ikTestActive[side] = false;
                    _ikTestHasPrev[side] = false;
                    continue;
                }

                TwoBoneIK ik = isLeft ? _human.LeftArmIK : _human.RightArmIK;
                Vertex3f root = _human.GetArmRootPosition(isLeft);
                Vertex3f target = ComputeIkTestTarget(side, ik, root, forward, right);

                _human.SetArmWorldTarget(isLeft, target, target);
                _ikTestTargets[side] = target;
                _ikTestActive[side] = true;
            }

            // 두 팔의 타겟을 모두 정한 뒤 한 번에 적용한다.
            _human.ApplyArmIK();

            for (int side = 0; side < 2; side++)
            {
                if (!_ikTestActive[side]) continue;
                MeasureIkTest(side);
            }

            UpdateIkTestHud(duration);
        }

        /// <summary>
        /// 타겟, 실제 손, 팔꿈치, 어깨를 점과 선으로 그린다. 깊이 테스트 없이 그린다.
        /// 디퍼드 합성 뒤, 2D UI 앞에서 부른다.
        /// </summary>
        private void RenderIkTestMarkers(Camera camera)
        {
            if (!_isIkTestOn || !_isIkTestMarkers || _colorShader == null) return;

            Gl.Disable(EnableCap.DepthTest);
            Gl.Disable(EnableCap.CullFace);
            Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);

            Vertex4f red = new Vertex4f(1f, 0f, 0f, 1f);
            Vertex4f green = new Vertex4f(0f, 1f, 0f, 1f);
            Vertex4f yellow = new Vertex4f(1f, 1f, 0f, 1f);
            Vertex4f white = new Vertex4f(1f, 1f, 1f, 1f);
            Vertex4f cyan = new Vertex4f(0f, 1f, 1f, 1f);
            Vertex4f blue = new Vertex4f(0.3f, 0.5f, 1f, 1f);

            for (int side = 0; side < 2; side++)
            {
                if (!_ikTestActive[side]) continue;

                TwoBoneIK ik = side == IK_TEST_ARM_LEFT ? _human.LeftArmIK : _human.RightArmIK;
                Vertex3f root = ik.RootWorld;
                Vertex3f elbow = ik.NewMidWorld;
                Vertex3f hand = _ikTestHands[side];
                Vertex3f poleEnd = elbow + ik.PoleVector * IK_TEST_POLE_LENGTH;

                RenderIkTestSegment(camera, root, elbow, cyan);
                RenderIkTestSegment(camera, elbow, hand, cyan);
                RenderIkTestSegment(camera, elbow, poleEnd, blue);

                Renderer.Renderer3d.RenderPoint(_colorShader, root, camera, white, 0.02f);
                Renderer.Renderer3d.RenderPoint(_colorShader, elbow, camera, yellow, 0.02f);
                Renderer.Renderer3d.RenderPoint(_colorShader, hand, camera, green, 0.02f);
                Renderer.Renderer3d.RenderPoint(_colorShader, _ikTestTargets[side], camera, red, 0.025f);
            }
        }

        // ── 비공개 함수 ──────────────────────────────────────────────

        /// <summary>
        /// 두 점 사이를 작은 점들로 이어 선처럼 그린다.
        /// 폼의 `_colorShader`(Shader.ColorShader)로 그릴 수 있게 점 렌더러만 쓴다.
        ///
        /// > Animate.Renderer3d.RenderLine 은 Animate.ColorShader 를 요구하는데 이 폼은 그 셰이더를 만들지 않는다
        /// </summary>
        private void RenderIkTestSegment(Camera camera, Vertex3f start, Vertex3f end, Vertex4f color)
        {
            for (int i = 0; i <= IK_TEST_LINE_DOTS; i++)
            {
                float t = (float)i / IK_TEST_LINE_DOTS;
                Vertex3f p = start + (end - start) * t;
                Renderer.Renderer3d.RenderPoint(_colorShader, p, camera, color, IK_TEST_LINE_DOT_SIZE);
            }
        }

        /// <summary>
        /// 테스트를 켜거나 끈다. 끄면 팔 타겟을 풀어 원래 모션으로 돌아간다.
        /// </summary>
        private void SetIkTestOn(bool isOn)
        {
            if (isOn && _human == null)
            {
                _hudGroup.SetText("culled", "IK 테스트: 캐릭터가 없습니다");
                return;
            }

            _isIkTestOn = isOn;

            if (isOn)
            {
                EnsureIkTestHud();
                ResetIkTestScenarioState();
                ResetIkTestStats();
                _hudGroup.SetText("culled", "IK 테스트 ON (Ctrl+5: 시나리오)");
                return;
            }

            if (_human != null)
            {
                _human.ClearArmTarget(true);
                _human.ClearArmTarget(false);
            }
            _ikTestActive[0] = false;
            _ikTestActive[1] = false;
            _hudGroup.SetText("ik", "IK 테스트 OFF");
            _hudGroup.SetText("culled", "IK 테스트 OFF");
        }

        /// <summary>
        /// 시나리오를 다음 번호로 넘긴다. 상태와 측정값을 새로 시작한다.
        /// </summary>
        private void CycleIkTestScenario()
        {
            _ikTestScenario = (_ikTestScenario + 1) % IK_TEST_SCENARIO_NAMES.Length;
            ResetIkTestScenarioState();
            ResetIkTestStats();
            _hudGroup.SetText("culled", $"IK 시나리오 {_ikTestScenario}: {IK_TEST_SCENARIO_NAMES[_ikTestScenario]}");
        }

        /// <summary>
        /// 대상 팔을 왼쪽 -> 오른쪽 -> 양쪽 순으로 바꾼다.
        /// </summary>
        private void CycleIkTestArm()
        {
            _ikTestArm = (_ikTestArm + 1) % 3;
            ResetIkTestScenarioState();
            string name = _ikTestArm == IK_TEST_ARM_LEFT ? "왼쪽" : (_ikTestArm == IK_TEST_ARM_RIGHT ? "오른쪽" : "양쪽");
            _hudGroup.SetText("culled", $"IK 대상 팔: {name}");
        }

        /// <summary>
        /// 롤(ThreeBoneRoll) 단계를 켜거나 끈다. 끄면 손 오차는 TwoBoneIK 자체의 값이다.
        /// </summary>
        private void ToggleIkTestRoll()
        {
            _human.IsArmRollEnabled = !_human.IsArmRollEnabled;
            ResetIkTestStats();
            _hudGroup.SetText("culled", $"IK 롤 {(_human.IsArmRollEnabled ? "ON" : "OFF")}");
        }

        /// <summary>
        /// 두 손의 손가락 감싸쥐기를 켜거나 끈다. IK 테스트가 꺼져 있어도 동작한다.
        /// </summary>
        private void ToggleIkTestHandFold()
        {
            if (_human == null) return;

            _isIkTestHandFolded = !_isIkTestHandFolded;
            if (_isIkTestHandFolded)
            {
                _human.FoldHand(true, IK_TEST_FOLD_ANGLE);
                _human.FoldHand(false, IK_TEST_FOLD_ANGLE);
            }
            else
            {
                _human.UnfoldHand(true);
                _human.UnfoldHand(false);
            }
            _hudGroup.SetText("culled", $"손가락 감싸쥐기 {(_isIkTestHandFolded ? "ON" : "OFF")}");
        }

        /// <summary>
        /// 수동 타겟 오프셋을 옮긴다. (x 오른쪽, y 앞, z 위)
        /// </summary>
        private void MoveIkTestOffset(float dx, float dy, float dz)
        {
            _ikTestOffset = new Vertex3f(_ikTestOffset.x + dx, _ikTestOffset.y + dy, _ikTestOffset.z + dz);
            _hudGroup.SetText("culled",
                $"IK 수동 오프셋 오른쪽 {_ikTestOffset.x:F2} 앞 {_ikTestOffset.y:F2} 위 {_ikTestOffset.z:F2} (m)");
        }

        /// <summary>
        /// 시나리오나 팔이 바뀔 때 시간, 고정 타겟, 이전 팔꿈치를 새로 시작한다.
        /// </summary>
        private void ResetIkTestScenarioState()
        {
            _ikTestTime = 0f;
            _isIkTestFixedSet = false;
            _ikTestHasPrev[0] = false;
            _ikTestHasPrev[1] = false;
        }

        /// <summary>
        /// 측정 최대값, NaN 횟수, 이상 로그 기록을 지운다.
        /// </summary>
        private void ResetIkTestStats()
        {
            _ikTestHandError = 0f;
            _ikTestMaxHandError = 0f;
            _ikTestMaxElbowJump = 0f;
            _ikTestNanCount = 0;
            _ikTestLogMask = 0;
        }

        /// <summary>
        /// HUD 에 IK 한 줄을 처음 한 번 만든다.
        /// </summary>
        private void EnsureIkTestHud()
        {
            if (_isIkTestHudReady) return;

            _hudGroup.AddText("ik", x: 0.01f, y: 0.88f, fontSize: 0.7f, maxChars: 200,
                color: new Vertex4f(1f, 1f, 0f, 1f), initialText: "IK");
            _isIkTestHudReady = true;
        }

        /// <summary>
        /// 시나리오에 맞는 월드 타겟을 구한다.
        /// </summary>
        /// <param name="side">0 왼쪽, 1 오른쪽</param>
        /// <param name="ik">대상 팔의 IK</param>
        /// <param name="root">어깨 월드 위치</param>
        /// <param name="forward">캐릭터 앞 단위벡터 (수평)</param>
        /// <param name="right">캐릭터 오른쪽 단위벡터 (수평)</param>
        private Vertex3f ComputeIkTestTarget(int side, TwoBoneIK ik, Vertex3f root, Vertex3f forward, Vertex3f right)
        {
            Vertex3f up = Vertex3f.UnitZ;
            float maxReach = ik.MaxReach > 0f ? ik.MaxReach : IK_TEST_FALLBACK_REACH;
            float minReach = ik.MaxReach > 0f ? ik.MinReach : 0f;

            switch (_ikTestScenario)
            {
                case 1:   // 고정 + 재생: 처음 정한 월드 위치에 계속 둔다
                    if (!_isIkTestFixedSet)
                    {
                        _ikTestFixed[side] = root + forward * IK_TEST_DEFAULT_FORWARD;
                        if (side == 1 || _ikTestArm != IK_TEST_ARM_BOTH) _isIkTestFixedSet = true;
                    }
                    return _ikTestFixed[side];

                case 2:   // 어깨 겹침
                    return root;

                case 3:   // 도달 밖
                    return root + forward * (maxReach * IK_TEST_OVER_REACH_RATIO);

                case 4:   // 최소 도달
                    return root + forward * (minReach + IK_TEST_MIN_REACH_MARGIN);

                case 5:   // 폴 소실: 캐릭터 원점 바로 위 (모델 로컬 x = y = 0)
                    {
                        Vertex3f origin = _human.ModelMatrix.Position;
                        return new Vertex3f(origin.x, origin.y, root.z + IK_TEST_ABOVE_HEAD);
                    }

                case 6:   // 원 궤도: 어깨 앞쪽 중심을 도는 원 (오른쪽-위 평면)
                    {
                        float angle = 2f * (float)Math.PI * _ikTestTime / IK_TEST_ORBIT_PERIOD;
                        Vertex3f center = root + forward * IK_TEST_DEFAULT_FORWARD;
                        return center
                            + right * ((float)Math.Cos(angle) * IK_TEST_ORBIT_RADIUS)
                            + up * ((float)Math.Sin(angle) * IK_TEST_ORBIT_RADIUS);
                    }

                default:  // 0 수동
                    return root + right * _ikTestOffset.x + forward * _ikTestOffset.y + up * _ikTestOffset.z;
            }
        }

        /// <summary>
        /// 팔 하나의 IK 결과를 잰다: 손 오차, 팔꿈치 점프, NaN. 이상이 처음 나오면 콘솔에 남긴다.
        /// </summary>
        private void MeasureIkTest(int side)
        {
            bool isLeft = side == IK_TEST_ARM_LEFT;
            TwoBoneIK ik = isLeft ? _human.LeftArmIK : _human.RightArmIK;

            Vertex3f hand = isLeft ? _human.GetLeftHandPosition() : _human.GetRightHandPosition();
            _ikTestHands[side] = hand;

            Vertex3f elbow = ik.NewMidWorld;

            // NaN
            if (HasNaN(elbow) || HasNaN(ik.PoleVector) || HasNaN(hand))
            {
                _ikTestNanCount++;
                LogIkTestOnce(IK_TEST_LOG_NAN, $"NaN 발생 (팔 {(isLeft ? "왼쪽" : "오른쪽")})");
                _ikTestHasPrev[side] = false;
                return;
            }

            // 손 오차: 도달 가능할 때만 의미가 있다
            float handError = (hand - ik.TargetWorld).Length();
            if (!ik.IsOutOfReach)
            {
                _ikTestHandError = handError;
                if (handError > _ikTestMaxHandError) _ikTestMaxHandError = handError;
                if (handError > IK_TEST_HAND_ERROR_LIMIT)
                    LogIkTestOnce(IK_TEST_LOG_HAND, $"손 오차 {handError * 100f:F1}cm (거리 {ik.TargetDistance:F2}m)");
            }

            // 팔꿈치 점프: 이전 프레임과의 거리
            if (_ikTestHasPrev[side])
            {
                float jump = (elbow - _ikTestPrevElbow[side]).Length();
                if (jump > _ikTestMaxElbowJump) _ikTestMaxElbowJump = jump;
                if (jump > IK_TEST_ELBOW_JUMP_LIMIT)
                    LogIkTestOnce(IK_TEST_LOG_JUMP, $"팔꿈치 점프 {jump * 100f:F1}cm");
            }
            _ikTestPrevElbow[side] = elbow;
            _ikTestHasPrev[side] = true;
        }

        /// <summary>
        /// 같은 종류의 이상은 시나리오마다 한 번만 콘솔에 남긴다.
        /// </summary>
        private void LogIkTestOnce(int bit, string message)
        {
            if ((_ikTestLogMask & bit) != 0) return;
            _ikTestLogMask |= bit;
            Console.WriteLine($"[IK 테스트] 시나리오 {_ikTestScenario}({IK_TEST_SCENARIO_NAMES[_ikTestScenario]}): {message}");
        }

        /// <summary>
        /// HUD 한 줄을 일정 주기로만 갱신한다. (문자열 할당 때문에)
        /// </summary>
        private void UpdateIkTestHud(float duration)
        {
            _ikTestHudTimer += duration;
            if (_ikTestHudTimer < IK_TEST_HUD_INTERVAL) return;
            _ikTestHudTimer = 0f;

            // 대표 팔: 왼쪽 우선
            int side = _ikTestActive[0] ? 0 : 1;
            if (!_ikTestActive[side]) return;

            TwoBoneIK ik = side == 0 ? _human.LeftArmIK : _human.RightArmIK;
            float elbowDegree = ik.ElbowAngle * 180f / (float)Math.PI;

            _hudGroup.SetText("ik",
                $"IK[{_ikTestScenario}:{IK_TEST_SCENARIO_NAMES[_ikTestScenario]}] {(side == 0 ? "L" : "R")} 롤{(_human.IsArmRollEnabled ? "O" : "X")} | " +
                $"거리 {ik.TargetDistance:F2}/{ik.MaxReach:F2}m{(ik.IsOutOfReach ? " 범위밖" : "")} 팔꿈치 {elbowDegree:F0}도 | " +
                $"손오차 {_ikTestHandError * 100f:F1}cm(최대 {_ikTestMaxHandError * 100f:F1}) 점프 최대 {_ikTestMaxElbowJump * 100f:F1}cm NaN {_ikTestNanCount}");
        }

        // ── 정적 함수 ────────────────────────────────────────────────

        /// <summary>
        /// 눌린 키를 숫자패드 키 번호로 바꾼다.
        /// 숫자패드 키는 그대로, Ctrl+숫자열은 같은 번호의 숫자패드 키, Ctrl+`.` 은 Decimal, Ctrl+`-` 는 Divide, Ctrl+`=` 는 Add.
        /// IK 테스트 키가 아니면 Keys.None.
        /// </summary>
        private static Keys NormalizeIkTestKey(KeyEventArgs e)
        {
            if (e.KeyCode >= Keys.NumPad0 && e.KeyCode <= Keys.NumPad9) return e.KeyCode;
            if (e.KeyCode == Keys.Decimal || e.KeyCode == Keys.Divide) return e.KeyCode;

            if (!e.Control || e.Alt || e.Shift) return Keys.None;

            if (e.KeyCode >= Keys.D0 && e.KeyCode <= Keys.D9)
                return (Keys)((int)Keys.NumPad0 + (e.KeyCode - Keys.D0));
            if (e.KeyCode == Keys.OemPeriod) return Keys.Decimal;
            if (e.KeyCode == Keys.OemMinus) return Keys.Divide;
            if (e.KeyCode == Keys.Oemplus) return Keys.Add;

            return Keys.None;
        }

        /// <summary>
        /// 캐릭터 앞 방향에서 수평 앞/오른쪽 단위벡터를 만든다. (z 가 위)
        /// 앞 방향이 거의 0 이면 월드 +y 를 앞으로 쓴다.
        /// </summary>
        private static void GetIkTestAxes(Vertex3f characterForward, out Vertex3f forward, out Vertex3f right)
        {
            Vertex3f flat = new Vertex3f(characterForward.x, characterForward.y, 0f);
            float length = flat.Length();
            forward = length > 1.0e-4f ? flat / length : Vertex3f.UnitY;
            right = forward.Cross(Vertex3f.UnitZ).Normalized;
        }

        /// <summary>
        /// 벡터에 NaN 이나 무한대가 있는가
        /// </summary>
        private static bool HasNaN(Vertex3f v)
        {
            return float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z)
                || float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z);
        }
    }
}