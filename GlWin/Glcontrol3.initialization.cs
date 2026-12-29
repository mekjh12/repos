using Camera3d;
using Common;
using Common.Abstractions;
using OpenGL;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using UiText2;
using ZetaExt;

namespace GlWindow
{
    public partial class GlControl3
    {
        // ==================================================================================
        //                              초기화 및 시작/정지
        // ==================================================================================
        // 예: 5초마다 출력 (60 FPS 기준 300프레임)
        public const int PRINT_INTERVAL_FRAMES = 10_000;

        private bool _pendingExit = false;                     // 종료 예약 (프레임 끝에서 UI 해제 후 Application.Exit)
        private bool _exitUiWasOn = false;                     // 종료 확인 창을 띄울 때 UI 모드가 이미 켜져 있었는가
        private Action<UiText2.UiDialogResult> _onExitResult;          // 종료 확인 결과 콜백 (한 번만 만든다)
        private bool _escDown = false;   // Esc 가 눌린 채인가 (키 반복으로 창이 닫히자마자 다시 뜨는 것 방지)

        /// <summary>
        /// 엔진 시작
        /// </summary>
        public void Start()
        {
            // 필수 이벤트들이 설정되어 있는지 확인
            var requiredEvents = new Dictionary<string, object>
            {
                { "Init", _init },
                { "Init3d", _init3d },
                { "Init2d", _init2d },
                { "UpdateFrame", _update },
                { "RenderFrame", _render },
            };

            foreach (var eventPair in requiredEvents)
            {
                if (eventPair.Value == null)
                {
                    throw new InvalidOperationException($"필수 이벤트가 설정되지 않았습니다. {eventPair.Key} 이벤트를 먼저 설정해주세요.");
                }
            }

            _isRunning = true;
        }

        /// <summary>
        /// 엔진 정지
        /// </summary>
        public void Stop()
        {
            _isRunning = false;
        }

        /// <summary>
        /// 카메라 설정
        /// </summary>
        public void SetCamera(float x, float y, float z, float distance, float pitch, float yaw)
        {
            _camera = new OrbitCamera("orbitCamera", x, y, z, distance);
            _camera.CameraPitch = pitch;
            _camera.CameraYaw = yaw;
            _camera.FAR = 10000.0f;
            _camera.NEAR = 1.0f;
        }

        /// <summary>
        /// 해상도 조절
        /// </summary>
        public void SetResolution(int w, int h)
        {
            _prevLocation = new Point(Parent.Left, Parent.Top);
            _prevSize = new Size(Width, Height);
            _width = w;
            _height = h;
            _camera.SetResolution(w, h);
            Gl.Viewport(0, 0, _width, _height);

            // 렌더 타겟 리사이즈
            if (_useGBuffer && _gbuffer != null)
            {
                _gbuffer.Dispose();
                _gbuffer.Initialize(w, h);
                Console.WriteLine($"✅ 렌더 타겟 리사이즈: {w}x{h}");
            }
        }

        /// <summary>
        /// 그리드 셰이더 초기화
        /// </summary>
        public void InitGridShader(string path)
        {
            // grid를 초기화한다.
            _grid.Init(path, Width, Height);
        }

        /// <summary>
        /// UI 모드(Tab) 전환. UI 모드에서는 새 UI 가 마우스를 받고 게임 입력은 막힌다.
        /// 카메라 회전(오른쪽 버튼 드래그)과 휠 줌은 UI 모드에서도 유지된다.
        /// </summary>
        public void ShowUi2dDialog(bool isUi2d)
        {
            if (_uiRoot == null) return;

            _isUi2dMode = isUi2d;
            SetVisibleMouse(isUi2d);

            // UI 모드를 끝내면 마우스를 화면 중앙으로 돌려놓는다
            if (!_isUi2dMode)
                SetCursorPos((int)(Width * 0.5f), (int)(Height * 0.5f));
        }

        /// <summary>
        /// 종료 확인 창(새 UI 모달)을 띄운다. Esc 키와 메뉴의 "끝내기" 버튼이 같이 쓴다.
        /// "예"면 설정을 저장하고 프레임이 끝날 때 종료한다. "아니오"(또는 X)면 창만 닫고,
        /// 확인 창 때문에 UI 모드가 켜진 경우에는 원래 모드로 되돌린다.
        /// 확인 창이 이미 열려 있거나 UI 가 아직 준비되지 않았으면 무시한다.
        /// </summary>
        public void RequestExit()
        {
            if (_uiRoot == null || _uiRoot.HasModal) return;

            _exitUiWasOn = _isUi2dMode;
            if (_onExitResult == null)
                _onExitResult = OnExitResult;

            UiText2.MessageDialog.Show(_uiRoot, "종료", "정말로 끝내시겠습니까?", UiText2.UiDialogButtons.YesNo, _onExitResult);
        }

        /// <summary>종료 확인 결과 처리. 예 → 종료 예약, 아니오 → 필요하면 UI 모드 복원.</summary>
        private void OnExitResult(UiText2.UiDialogResult result)
        {
            if (result == UiText2.UiDialogResult.Yes)
                ExitApplication();
            else if (!_exitUiWasOn)
                ShowUi2dDialog(false);
        }

        /// <summary>카메라 등 설정을 저장하고 종료를 예약한다(실제 종료는 UI 갱신이 끝난 프레임 끝에서 한다).</summary>
        private void ExitApplication()
        {
            OrbitCamera camera = _camera as OrbitCamera;
            if (camera != null)
            {
                IniFile.WritePrivateProfileString("camera", "x", camera.PivotPosition.x);
                IniFile.WritePrivateProfileString("camera", "y", camera.PivotPosition.y);
                IniFile.WritePrivateProfileString("camera", "z", camera.PivotPosition.z);
                IniFile.WritePrivateProfileString("camera", "yaw", camera.CameraYaw);
                IniFile.WritePrivateProfileString("camera", "pitch", camera.CameraPitch);
                IniFile.WritePrivateProfileString("camera", "dist", camera.Distance);
            }

            FileHashManager.Finalize(StrRes.PROJECT_PATH + "\\Shader\\");

            _pendingExit = true;
        }

        /// <summary>전체화면과 창모드를 번갈아 바꾼다.</summary>
        public void ToggleFullScreen()
        {
            _isFullscreen = !_isFullscreen;
            FullScreen(_isFullscreen);
        }

        /// <summary>
        /// 전체화면/창모드 전환
        /// </summary>
        public void FullScreen(bool isFullScreen)
        {
            // 전체화면을 설정한다.
            Form frm = (Form)Parent;
            _prevWidth = frm.Width;
            _prevHeight = frm.Height;
            if (isFullScreen)
            {
                SetResolution(Screen.PrimaryScreen.Bounds.Size.Width, Screen.PrimaryScreen.Bounds.Size.Height);
                frm.Width = _width;
                frm.Height = _height;
                frm.Location = new System.Drawing.Point(0, 0);
                frm.ControlBox = false;
                frm.FormBorderStyle = FormBorderStyle.None;
                frm.WindowState = FormWindowState.Maximized;
                if (!_isInitiazed) _init(_width, _height);
            }
            // 창모드로 전환한다.
            else
            {
                SetResolution(_prevWidth, _prevHeight);
                Parent.Location = _prevLocation;
                Parent.Size = _prevSize;
                frm.ControlBox = true;
                frm.WindowState = FormWindowState.Normal;
                frm.FormBorderStyle = FormBorderStyle.FixedSingle;
            }
        }

        // ==================================================================================
        //                              메인 렌더 루프
        // ==================================================================================

        /// <summary>
        /// 매 프레임마다 호출되는 메인 렌더링 함수
        /// </summary>
        private void GlControl3_Render(object sender, GlControlEventArgs e)
        {
            if (!_isRunning) return;

            // 전 프레임 GPU 샘플 수집 (비동기, 블로킹 없음)
            GpuTimerManager.Collect();
            FrameTimeline.Begin();

            if (!_isInitiazed)
            {
                // GPU 정보 표기
                string vendor = Gl.GetString(StringName.Vendor);
                string renderer = Gl.GetString(StringName.Renderer);
                string version = Gl.GetString(StringName.Version);
                Console.WriteLine($"*** 실행: {(Environment.Is64BitProcess ? 64 : 32)}비트");
                Console.WriteLine($"*** GPU 제조사: {vendor}");
                Console.WriteLine($"\t- 렌더러: {renderer}");
                Console.WriteLine($"\t- OpenGL 버전: {version}");
                // 버전 파싱 (예: "4.5.0" -> 메이저 버전 4, 마이너 버전 5)
                string[] parts = version.Split('.');
                if (parts.Length >= 2)
                {
                    int major = int.Parse(parts[0]);
                    int minor = int.Parse(parts[1]);
                    if (major < 4 || (major == 4 && minor < 3))
                    {
                        Console.WriteLine("경고: 컴퓨트 셰이더는 OpenGL 4.3 이상이 필요합니다!");
                    }
                }
                InitGlControl();
                // 렌더 타겟 초기화
                if (_useGBuffer)
                {
                    _gbuffer = new GBuffer();
                    _gbuffer.Initialize(Width, Height);
                    Console.WriteLine($"\t- [성공] GlControl3 렌더 타겟 활성화: {Width}x{Height}");
                }
                InitUiRoot();   // 새 UI: 사용자 _init2d 보다 먼저 (Init2d 에서 Ui 를 쓸 수 있도록)
                if (_init2d != null) _init2d(Width, Height);
                // 카메라 UBO 생성하기
                _cameraUBO = new CameraUBO();
                _cameraUBO.UpdateViewProjMatrices(_camera.ViewMatrix, _camera.ProjectiveMatrix, _camera.Position, _camera.Time);
                _isInitiazed = true;
            }

            // 프레임 카운트 증가
            _tick++;
            if (_tick >= uint.MaxValue) _tick = 0;

            // 엔진 루프, 처음 로딩시 deltaTime이 커지는 것을 방지
            if (FramePerSecond.DeltaTime < 1000)
            {
                int deltaTime = FramePerSecond.DeltaTime;

                // 새 UI 입력/갱신 (게임 Update 보다 먼저: 이번 프레임의 WantsMouse 가 게임 입력에 반영되도록)
                using (PerfTimer.Measure("UpdateUi"))
                {
                    UpdateUiRoot(deltaTime);
                }

                if (_update != null)
                {
                    using (PerfTimer.Measure("Update"))
                    {
                        Update(deltaTime);
                    }
                }

                if (_render != null)
                {
                    GpuTimerManager.Begin("Render3d");
                    using (PerfTimer.Measure("Render3d"))
                    {
                        Render3d(deltaTime);
                    }
                    GpuTimerManager.End("Render3d");
                }

                if (_blitScreen != null)
                {
                    GpuTimerManager.Begin("BlitScreen");
                    using (PerfTimer.Measure("BlitScreen"))
                    {
                        _blitScreen(deltaTime, _camera);
                    }
                    GpuTimerManager.End("BlitScreen");
                }

                // 새 UI 는 모든 것 위에 그린다 (HUD 위, 커서 포함)
                GpuTimerManager.Begin("RenderUi");
                using (PerfTimer.Measure("RenderUi"))
                {
                    RenderUiRoot();
                }
                GpuTimerManager.End("RenderUi");
                FrameTimeline.Mark("UI");
            }

            // 종료 예약: UI 콜백(확인 창의 버튼 처리) 안에서 UiRoot 를 해제하지 않도록 프레임 끝에서 처리한다
            if (_pendingExit)
            {
                _pendingExit = false;
                DisposeUiRoot();
                Application.Exit();
                return;
            }

            // FPS 업데이트
            FramePerSecond.Update();
            MemoryProfiler.CheckFrameGC();

            // 300프레임마다 CPU/GPU 비교 출력
            if (_tick % PRINT_INTERVAL_FRAMES == 0)
            {
                PerfTimer.PrintAll();
                GpuTimerManager.PrintAll();
                GpuTimerManager.PrintCompare("Render3d");
                GpuTimerManager.PrintCompare("BlitScreen");
                PerfTimer.Reset();  // 300프레임 구간 평균으로 리셋
            }
        }

        // ==================================================================================
        //                              GL 컨트롤 초기화
        // ==================================================================================

        /// <summary>
        /// GL 컨트롤 초기화
        /// </summary>
        private void InitGlControl()
        {
            // 난수 시스템 초기화
            Rand.InitSeed(500);

            // 사용자 정의 초기화 실행
            if (_init != null)
            {
                _init(Width, Height);
            }

            if (_init3d != null)
            {
                // 카메라 설정 로드
                float cx = float.Parse(IniFile.GetPrivateProfileString("camera", "x", "0.0"));
                float cy = float.Parse(IniFile.GetPrivateProfileString("camera", "y", "0.0"));
                float cz = float.Parse(IniFile.GetPrivateProfileString("camera", "z", "0.0"));
                float yaw = float.Parse(IniFile.GetPrivateProfileString("camera", "yaw", "0.0"));
                float pitch = float.Parse(IniFile.GetPrivateProfileString("camera", "pitch", "0.0"));
                float dist = float.Parse(IniFile.GetPrivateProfileString("camera", "dist", "10.0"));
                SetCamera(cx, cy, cz, dist, pitch, yaw);

                // 3D 초기화
                _init3d(Width, Height);
            }

            _isInitiazed = true;

            MouseLeave += (s, e) => ShowSystemMouse(true);
            MouseEnter += (s, e) => ShowSystemMouse(false);
            Resize += (s, e) => ResizeUiRoot();

            // 마우스 휠 이벤트: UI 위에서는 UI 가 쓰고, 호스트가 쓰지 않으면 UI 모드에서도 줌이 된다
            MouseWheel += (s, e) =>
            {
                OrbitCamera camera = _camera as OrbitCamera;

                if (UiWantsMouse()) return;
                if (MouseWheelFilter != null && MouseWheelFilter(e.Delta)) return;   // 호스트가 휠을 썼다 (구조물 회전 등)

                if (camera is OrbitCamera)
                {
                    camera?.FarAway(-(float)(0.001f * camera.Distance * e.Delta));
                }
            };

            // 마우스 이동 이벤트
            MouseMove += (s, e) =>
            {
                if (IsCursorHeld && MouseMode != MOUSE_GAME_MODE.NONE)
                {
                    RotateWithHeldCursor(e);
                    return;
                }

                Mouse.CurrentPosition = new Vertex2i(e.X, e.Y);
                Vertex2i delta = Mouse.DeltaPosition;

                if (MouseMode == MOUSE_GAME_MODE.CAMERA_ROUND_ROT)
                {
                    // 카메라 회전
                    _camera?.Yaw(-delta.x * MouseSensitivity);
                    _camera?.Pitch(delta.y * MouseSensitivity);
                }
                else if (MouseMode == MOUSE_GAME_MODE.CAMERA_ROUND_ROT2)
                {
                    // 카메라 회전
                    _camera?.Yaw(-delta.x * MouseSensitivity);
                    _camera?.Pitch(delta.y * MouseSensitivity);
                }

                Mouse.PrevPosition = new Vertex2i(e.X, e.Y);
            };

            KeyUp += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape)
                    _escDown = false;

                // UI 모드에서는 Tab(모드 해제)만 받는다
                if (_isUi2dMode && e.KeyCode != Keys.Tab) return;

                if (UseBuiltInKeys && e.KeyCode == Keys.F)
                {
                    _polygonMode = _polygonMode == PolygonMode.Fill ? PolygonMode.Line : PolygonMode.Fill;
                }
                else if (UseBuiltInKeys && e.KeyCode == Keys.G)
                {
                    _isVisibleGrid = !_isVisibleGrid;
                    IniFile.WritePrivateProfileString("sysInfo", "visibleGrid", _isVisibleGrid.ToString());
                }
                else if (UseBuiltInKeys && e.KeyCode == Keys.P)
                {
                    _isRunning = !_isRunning;
                }
                else if (e.KeyCode == Keys.Tab)
                {
                    // 모달 대화상자가 열려 있으면 UI 모드를 끌 수 없다
                    if (!UiHasModal())
                        ShowUi2dDialog(!_isUi2dMode);
                }
                else if (e.KeyCode == Keys.F12)
                {
                    //CaptureScreen();
                }
                else if (UseBuiltInKeys && e.KeyCode == Keys.F1)
                {
                    ToggleFullScreen();
                }

                if (_keyUp != null)
                {
                    _keyUp(s, e);
                }
            };

            KeyDown += (s, e) =>
            {
                // Esc / Enter: 종료·삭제 확인 창(모달)이 열려 있으면 예/아니오로 처리
                if (HandleDialogKey(e)) return;

                // UI 모드에서는 나머지 게임 키를 막는다
                if (_isUi2dMode) return;

                if (_keyDown != null)
                {
                    _keyDown(s, e);
                }
            };
        }

        /// <summary>
        /// Esc / Enter 처리. 확인 창이 열려 있으면 Enter = 예(첫 버튼), Esc = 아니오(닫기)로 넘기고 true.
        /// 창이 없으면 Esc 는 종료 확인 창을 띄우고(false 반환, 기존처럼 게임 키 처리도 이어감), Enter 는 무시한다.
        /// </summary>
        private bool HandleDialogKey(KeyEventArgs e)
        {
            bool isEsc = e.KeyCode == Keys.Escape;
            bool isEnter = e.KeyCode == Keys.Enter;
            if (!isEsc && !isEnter) return false;

            if (isEsc)
            {
                if (_escDown) return true;   // 누르고 있는 동안의 반복 입력은 무시
                _escDown = true;
            }

            MessageDialog dialog = _uiRoot?.TopModal as UiText2.MessageDialog;
            if (dialog != null)
            {
                if (isEsc) dialog.Cancel();
                else dialog.Accept();
                return true;
            }

            if (isEsc && EscapeFilter != null && EscapeFilter()) return true;   // 호스트가 Esc 를 썼다 (고른 것 놓기 등)
            if (isEsc)
                RequestExit();
            return false;
        }
    }
}