using Animate;
using AutoGenEnums;
using Common;
using Common.Abstractions;
using FastMath;
using GlWindow;
using OpenGL;
using Shader;
using System.IO;
using System.Windows.Forms;
using ZetaExt;

namespace csgl3d
{
    /// <summary>
    /// 캐릭터 애니메이션 1차 확인용 폼.
    /// 키: 1=BindPose, 2=Breathing Idle, 3=Slow Run, F=와이어프레임, M=정지/재생, 0=카메라 중심 복귀
    /// </summary>
    public partial class FormAni : Form
    {
        private const string PROJECT_PATH = @"C:\Users\mekjh\OneDrive\바탕 화면\OpenEng3d\"; // 리소스와 셰이더의 루트 (끝에 \ 필수)
        private const string ACTOR_FILE = @"Res\Themes\Common\Actors\abe\abe.dae"; // 캐릭터 모델
        private const string MOTION_FOLDER = @"Res\Action\Human\"; // 믹사모 모션 폴더
        private const string HIP_BONE_NAME = "mixamorig_Hips"; // 엉덩이 본 이름

        private readonly GlControl3 _glControl3; // GL 컨트롤
        private Animate.ColorShader _colorShader; // 점 표시용 셰이더
        private AnimateShader _animateShader; // 스키닝 셰이더
        private Human _human; // 확인할 캐릭터

        public FormAni()
        {
            InitializeComponent();

            Text = "characterAnimation";
            Width = 1280;
            Height = 720;

            // 파일 해시 경로는 셰이더를 만들기 전에 지정한다.
            FileHashManager.ROOT_FILE_PATH = PROJECT_PATH;

            _glControl3 = new GlControl3("characterAnimation", Application.StartupPath, @"\Res\")
            {
                Location = new System.Drawing.Point(0, 0),
                Dock = DockStyle.Fill,
                IsVisibleGrid = true,
                PolygonMode = PolygonMode.Fill,
                BackClearColor = new Vertex3f(0, 0, 0),
                //IsVisibleUi2d = true,   // 삭제된 속성: 이 주석 줄은 지우셔도 됩니다
            };

            _glControl3.Init += (w, h) => Init(w, h);
            _glControl3.Init3d += (w, h) => Init3d(w, h);
            _glControl3.Init2d += (w, h) => Init2d(w, h);
            _glControl3.UpdateFrame = UpdateFrame;
            _glControl3.RenderFrame = RenderFrame;
            _glControl3.MouseDown += (s, e) => MouseDnEvent(s, e);
            _glControl3.MouseUp += (s, e) => MouseUpEvent(s, e);
            _glControl3.KeyUp += (s, e) => KeyUpEvent(s, e);

            _glControl3.Start();
            _glControl3.SetVisibleMouse(true);
            Controls.Add(_glControl3);
        }

        private void Init(int width, int height)
        {
            Rand.InitSeed(500);
            MathFast.Initialize();

            ShaderManager.Instance.AddShader(new Animate.ColorShader(PROJECT_PATH));
            ShaderManager.Instance.AddShader(new AnimateShader(PROJECT_PATH));

            _colorShader = ShaderManager.Instance.GetShader<Animate.ColorShader>();
            _animateShader = ShaderManager.Instance.GetShader<AnimateShader>();
        }

        private void Init3d(int w, int h)
        {
            _glControl3.InitGridShader(PROJECT_PATH);

            // 캐릭터 모델
            PrimateRig rig = new PrimateRig(PROJECT_PATH + ACTOR_FILE, HIP_BONE_NAME, isLoadAnimation: false);

            // 모션 로드와 리타겟팅
            MixamoRotMotionStorage storage = new MixamoRotMotionStorage();
            foreach (string fileName in Directory.GetFiles(PROJECT_PATH + MOTION_FOLDER, "*.dae"))
            {
                storage.AddMotion(MotionLoader.LoadMixamoMotion(rig, fileName));
            }
            storage.TransferRetargetMotions(targetAniRig: rig, sourceAniRig: rig);

            // 처음에는 바인드 포즈로 스키닝이 정상인지 확인한다.
            _human = new Human("abe", rig);
            _human.SetMotion(HUMAN_ACTION.BindPose);

            _glControl3.Camera.PivotPosition = new Vertex3f(0, 0, 1.0f);
            _glControl3.CameraStepLength = 0.01f;

            FileHashManager.Finalize();
        }

        // GlControl3의 필수 이벤트. 지금은 2D UI가 없다.
        private void Init2d(int w, int h)
        {
        }

        private void UpdateFrame(int deltaTime, int w, int h, Camera camera)
        {
            if (w == 0 || h == 0)
            {
                _glControl3.SetResolution(Width, Height);
                _glControl3.FullScreen(false);
            }

            _human?.Update(deltaTime);
        }

        private void RenderFrame(int deltaTime, float w, float h, Vertex4f backcolor, Camera camera)
        {
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            Gl.Viewport(0, 0, (int)w, (int)h);
            Gl.Clear(ClearBufferMask.DepthBufferBit | ClearBufferMask.ColorBufferBit);
            Gl.Enable(EnableCap.DepthTest);

            _human?.Render(camera, camera.VPMatrix, _animateShader);

            // 카메라 중심점
            Renderer3d.RenderPoint(_colorShader, camera.PivotPosition, camera, new Vertex4f(1, 0, 0, 1), 0.025f);

            Gl.PolygonMode(MaterialFace.FrontAndBack, _glControl3.PolygonMode);
        }

        private void MouseDnEvent(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
                _glControl3.MouseMode = GlControl3.MOUSE_GAME_MODE.CAMERA_ROUND_ROT;
        }

        private void MouseUpEvent(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
                _glControl3.MouseMode = GlControl3.MOUSE_GAME_MODE.NONE;
        }

        private void KeyUpEvent(object sender, KeyEventArgs e)
        {
            if (_human == null) return;

            switch (e.KeyCode)
            {
                case Keys.D1:
                    _human.SetMotion(HUMAN_ACTION.BindPose);
                    break;
                case Keys.D2:
                    _human.SetMotion(HUMAN_ACTION.BREATHING_IDLE);
                    break;
                case Keys.D3:
                    _human.SetMotion(HUMAN_ACTION.SLOW_RUN);
                    break;
                case Keys.D0:
                    _glControl3.Camera.PivotPosition = new Vertex3f(0, 0, 1.0f);
                    break;
                case Keys.F:
                    _human.PolygonMode = _human.PolygonMode == PolygonMode.Fill ? PolygonMode.Line : PolygonMode.Fill;
                    break;
                case Keys.M:
                    if (_human.Animator.IsPlaying) _human.Animator.Stop();
                    else _human.Animator.Play();
                    break;
            }
        }
    }
}