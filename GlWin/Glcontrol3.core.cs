using Camera3d;
using Common;
using Common.Abstractions;
using OpenGL;
using Shader;
using System;
using System.Drawing;
using System.Windows.Forms;
using ZetaExt;

namespace GlWindow
{
    /// <summary>
    /// 호출순서: formload->init->init3d->init2d->loop(update->render)
    /// UI 는 새 시스템(UiText2.UiRoot, Glcontrol3.uiroot.cs)만 쓴다.
    /// </summary>
    public partial class GlControl3 : GlControl
    {
        // ==================================================================================
        //                              열거형 및 구조체
        // ==================================================================================

        public enum MOUSE_GAME_MODE
        {
            NONE,
            CAMERA_ROUND_ROT,
            CAMERA_ROUND_ROT2
        }

        // ==================================================================================
        //                              멤버 변수 - 기본 설정
        // ==================================================================================

        private string _formName = "glcontrol";
        private string _Ui2dResourcePath = "";  // UI 리소스 폴더 (커서 PNG 등)
        private string _RootPath = "";

        // ==================================================================================
        //                              멤버 변수 - 상태 플래그
        // ==================================================================================

        private uint _tick = 0;
        private bool _isInitiazed = false;
        private bool _isRunning = false;
        private bool _isUi2dMode = false;           // UI 모드(Tab): 새 UI 가 마우스 입력을 받고 게임 입력은 막힌다
        private bool _isEnableCameraMove = true;
        private bool _isMouseVisible = true;
        private bool _isVisibleGrid = true;
        private bool _isVisibleDebug = false;
        private bool _isFullscreen = false;
        private int _prevWidth = 0;
        private int _prevHeight = 0;

        // ==================================================================================
        //                              멤버 변수 - 렌더링 설정
        // ==================================================================================

        private Vertex3f _backColor = Vertex3f.Zero;
        private PolygonMode _polygonMode = PolygonMode.Fill;
        private MOUSE_GAME_MODE _mouseMode = MOUSE_GAME_MODE.NONE;
        private Point _heldCursor;                  // 돌리는 동안 커서를 잡아 두는 자리 (컨트롤 좌표)

        // ==================================================================================
        //                              멤버 변수 - 카메라 및 뷰포트
        // ==================================================================================

        private Camera _camera;
        private int _width = 0;
        private int _height = 0;
        private Size _prevSize = new Size(0, 0);
        private Point _prevLocation = new Point(0, 0);
        private CameraUBO _cameraUBO;

        // ==================================================================================
        //                              멤버 변수 - 셰이더 및 렌더링 객체
        // ==================================================================================

        private ColorShader _colorShader;
        private InfiniteGrid _grid;

        // ==================================================================================
        //                              멤버 변수 - 렌더 타겟
        // ==================================================================================

        private GBuffer _gbuffer;
        private bool _useGBuffer = false;
        private bool _autoBlitToScreen = false;

        // ==================================================================================
        //                              보호된 이벤트
        // ==================================================================================

        protected event Action<int, int> _init;
        protected event Action<int, int> _init3d;
        protected event Action<int, int, int, Camera> _update;
        protected event Action<int, int> _init2d;
        protected event Action<int, float, float, Vertex4f, Camera> _render;
        protected Action<object, System.Windows.Forms.KeyEventArgs> _keyUp;
        protected Action<object, System.Windows.Forms.KeyEventArgs> _keyDown;
        protected Action<int, Camera> _blitScreen;

        // ==================================================================================
        //                              공개 속성
        // ==================================================================================

        public float CameraStepLength { get => Constants.CAMERA_MOVE_DELTA; set => Constants.CAMERA_MOVE_DELTA = value; }
        public bool IsUi2dMode { get => _isUi2dMode; set { _isUi2dMode = value; _isMouseVisible = value; } }
        public bool IsEnableCameraMove { get => _isEnableCameraMove; set => _isEnableCameraMove = value; }
        public bool IsVisibleGrid { get => _isVisibleGrid; set => _isVisibleGrid = value; }
        public Vertex3f BackClearColor { get => _backColor; set => _backColor = value; }
        public PolygonMode PolygonMode { get => _polygonMode; set => _polygonMode = value; }
        public Camera Camera { get => _camera; set => _camera = value; }
        public Action<int, int> Init { set => _init += value; get => _init; }
        public Action<int, int> Init3d { set => _init3d = value; get => _init3d; }
        public Action<int, int> Init2d { set => _init2d = value; get => _init2d; }
        public Action<int, int, int, Camera> UpdateFrame { get => _update; set => _update = value; }
        public Action<int, float, float, Vertex4f, Camera> RenderFrame { get => _render; set => _render = value; }
        public bool IsMouseVisible { get => _isMouseVisible; }
        public bool IsVisibleDebug { get => _isVisibleDebug; set => _isVisibleDebug = value; }
        /// <summary>휠을 줌보다 먼저 받는 함수 (인자: Delta). true 를 돌려주면 줌을 하지 않는다. null = 항상 줌.</summary>
        public Func<int, bool> MouseWheelFilter { get; set; }
        /// <summary>Esc 를 종료 확인 창보다 먼저 받는 함수. true 를 돌려주면 확인 창을 띄우지 않는다. null = 항상 띄움.</summary>
        public Func<bool> EscapeFilter { get; set; }
        /// <summary>기본 단축키(F 와이어프레임, G 그리드, P 멈추기, F1 전체 화면)를 쓰는가. 단축키를 스스로 정하는 폼은 끈다. Tab 과 Esc 는 언제나 쓴다.</summary>
        public bool UseBuiltInKeys { get; set; } = true;
        /// <summary>그리기를 계속하는가. false 이면 화면이 멈춘다.</summary>
        public bool IsRunning { get => _isRunning; set => _isRunning = value; }
        /// <summary>마우스로 카메라를 돌리는 중인가. 돌리기 시작할 때 커서를 잡아 둘 자리를 적는다 (`IsCursorHeld`)</summary>
        public MOUSE_GAME_MODE MouseMode
        {
            get => _mouseMode;
            set
            {
                if (IsCursorHeld && _mouseMode == MOUSE_GAME_MODE.NONE && value != MOUSE_GAME_MODE.NONE) _heldCursor = PointToClient(Cursor.Position);
                _mouseMode = value;
            }
        }
        /// <summary>마우스를 한 픽셀 옮길 때 카메라가 도는 각도 (도)</summary>
        public float MouseSensitivity { get; set; } = 1.0f;
        /// <summary>카메라를 돌리는 동안 커서를 제자리에 잡아 두는가. 창 끝에 닿아도 계속 돌 수 있다. 오른쪽 버튼으로 돌리는 폼만 켠다</summary>
        public bool IsCursorHeld { get; set; }
        public uint Tick { get => _tick; set => _tick = value; }
        public ColorShader ColorShader { get => _colorShader; set => _colorShader = value; }
        public uint DepthTextureId => _gbuffer?.DepthTextureId ?? 0;
        public uint AlbedoTextureId => _gbuffer?.AlbedoTextureId ?? 0;
        public uint NormalTextureId => _gbuffer?.NormalTextureId ?? 0;

        public GBuffer GBuffer => _gbuffer;
        public bool UseGBuffer => _useGBuffer;
        public CameraUBO CameraUBO { get => _cameraUBO; }
        public Action<int, Camera> BlitToScreen { get => _blitScreen; set => _blitScreen = value; }

        // ==================================================================================
        //                              생성자
        // ==================================================================================
        /// <summary>
        /// GlControl3 생성자
        /// </summary>
        /// <param name="name">설정 파일(setup_이름.ini)에 쓰는 이름</param>
        /// <param name="rootPath">실행 폴더(ini·리소스의 기준 경로)</param>
        /// <param name="ui2dResourcePath">rootPath 아래 UI 리소스 폴더 (예: @"\Res\", 커서 PNG 위치). 드라이브부터 적힌 경로이면 그대로 쓴다</param>
        /// <param name="winMouseUsed">시스템 마우스 커서 표시 여부</param>
        /// <param name="useGBuffer">
        /// GBuffer(오프스크린 렌더 타겟) 사용 여부 (기본값: true).<br/>
        /// <c>true</c>면 깊이/알베도/노멀을 텍스처로 FBO에 attach하여 셰이더에서 샘플링 가능.
        /// SSAO, 그림자, 포그, 아웃라인 등 포스트 프로세싱이 필요한 경우 사용.<br/>
        /// <c>false</c>면 기본 프레임버퍼에 직접 렌더링하며 포스트 프로세싱 불가.
        /// </param>
        /// <param name="autoBlitToScreen">렌더링 완료 후 자동으로 화면에 복사 여부 (기본값: false)</param>
        public GlControl3(string name, string rootPath, string ui2dResourcePath,
            bool winMouseUsed = false,
            bool useGBuffer = true,
            bool autoBlitToScreen = false)
        {
            // GL 컨트롤 기본설정
            Location = new Point(0, 0);
            Dock = DockStyle.Fill;

            // 이름 설정
            _formName = name;

            // 렌더 타겟 사용 설정
            _useGBuffer = useGBuffer;

            // 자동 화면 복사 설정 - 렌더 타겟(백버퍼) 사용 시, 렌더링 결과를 화면(주화면)에 자동으로 복사할지 여부
            _autoBlitToScreen = autoBlitToScreen;

            // 경로 설정
            _RootPath = rootPath;
            _Ui2dResourcePath = ui2dResourcePath.Contains(":") ? ui2dResourcePath : rootPath + ui2dResourcePath;   // 드라이브부터 적힌 경로는 그대로 쓴다
            IniFile.s_PATH_ROOT = rootPath;
            IniFile.SetFileName($"setup_{_formName}.ini");

            // 시스템 마우스 설정
            ShowCursor(winMouseUsed);

            // OpenGL 설정
            MultisampleBits = 0;
            ColorBits = 24;
            DepthBits = 24;
            StencilBits = 8;
            SwapInterval = 0;       // V-Sync 해제
            DoubleBuffer = true;
            AnimationTimer = false; // ① 먼저 타이머 끄기
            Animation = true;       // ② 그 다음 루프 시작
            Render += GlControl3_Render;

            // 그리드 생성
            _grid = new InfiniteGrid();

            Console.WriteLine("");
            Console.WriteLine("***** 주의사항 **************************************");
            Console.WriteLine("성능: Windows Defender 실시간 보호가 .raw 파일 읽기마다 개입해 프레임 드롭을 유발할 수 있음.");
            Console.WriteLine("타일 폴더 또는 .raw 확장자를 Defender 제외 목록에 추가할 것");
            Console.WriteLine(" (Windows 보안 → 바이러스 및 위협 방지 → 설정 관리 → 제외)");
            Console.WriteLine("----------------------------------------------------");
            Console.WriteLine("");
        }
    }
}