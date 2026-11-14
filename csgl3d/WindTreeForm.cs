using Common;
using Common.Abstractions;
using FastMath;
using Foliage;
using GlWindow;
using Light;
using Lights;
using OpenGL;
using Renderer;
using Shader;
using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using UiText2;
using ZetaExt;

namespace csgl3d
{
    public class WindTreeForm : Form, GlControlerable
    {
        private System.ComponentModel.IContainer components = null;
        protected override void Dispose(bool disposing)
        {
            if (disposing && components != null) components.Dispose();
            base.Dispose(disposing);
        }

        private void InitializeComponent()
        {
            this.SuspendLayout();
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 12F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(1280, 800);
            this.Name = "WindTreeForm";
            this.Text = "WindTreeForm";
            this.Load += new System.EventHandler(this.WindTreeForm_Load);
            this.ResumeLayout(false);
        }

        readonly string TITLE = "Tree Wind Test";
        readonly string EXE_PATH = Application.StartupPath;

        private GlControl3 _glControl3;
        private bool _isLoaded = false;
        private bool _isStarted = false;
        private float _lastFps = 0f;

        // ── UI ───────────────────────────────────────────────────────
        private UiText2.Panel _hudGroup;

        // ── 셰이더 ───────────────────────────────────────────────────
        private ColorShader _colorShader;

        // ── 카메라 / 광원 ────────────────────────────────────────────
        private Matrix4x4f _vp = Matrix4x4f.Identity;
        private LightingManager _lightingManager;
        private SunLight _sunLight;

        // ── 월드축 ───────────────────────────────────────────────────
        private WorldAxisRenderer _worldAxisRenderer;
        private bool _isVisibleWorldAxis = true;

        // ── 트리 ─────────────────────────────────────────────────────
        private DateTime _startTime = DateTime.Now;

        // 모드 1: 1차 가지 단일
        private TreeMeshBuilder _treeMesh;
        private TreeWindShader _treeShader;

        // 모드 2: 2차 가지 단일
        private TreeMeshBuilder2 _treeMesh2;
        private TreeWindShader2 _treeShader2;

        // 모드 3: 2차 가지 인스턴스
        private TreeWindInstancedShader _treeWindInstancedShader;
        private TreeInstanceRenderer _treeRenderer;

        // 현재 렌더 모드 (1/2/3)
        private int _renderMode = 1;

        static readonly string[] MODE_LABELS = {
            "",
            "[1] 1차 가지 단일",
            "[2] 2차 가지 단일",
            "[3] 2차 가지 인스턴스 (900그루)",
        };

        // ── 생성자 ───────────────────────────────────────────────────
        public WindTreeForm()
        {
            InitializeComponent();
            this.Text = TITLE;

            _glControl3 = new GlControl3(TITLE, Application.StartupPath,
                StrRes.FONT_RESOURCES_FILENAME, @"\Res\",
                useUi2dScreen: false, useGBuffer: false, autoBlitToScreen: true);

            _glControl3.Init += (w, h) => Init(w, h);
            _glControl3.Init3d += (w, h) => Init3d(w, h);
            _glControl3.Init2d += (w, h) => Init2d(w, h);
            _glControl3.UpdateFrame = (dt, w, h, cam) => UpdateFrame(dt, w, h, cam);
            _glControl3.RenderFrame = (dt, w, h, bg, cam) => RenderFrame(dt, bg, cam);
            _glControl3.MouseDown += (s, e) => MouseDnEvent(s, e);
            _glControl3.MouseUp += (s, e) => MouseUpEvent(s, e);
            _glControl3.KeyDown += (s, e) => KeyDownEvent(s, e);
            _glControl3.KeyUp += (s, e) => KeyUpEvent(s, e);
            _glControl3.Load += (s, e) => WindTreeForm_Load(s, e);
            _glControl3.PreviewKeyDown += PreviewKeyDownEvent;
            _glControl3.Start();

            Controls.Add(_glControl3);

            FileHashManager.ROOT_FILE_PATH = StrRes.PROJECT_PATH;
            LogProfile.Create(StrRes.PROJECT_PATH + "\\log.txt");
        }

        // ── Init ─────────────────────────────────────────────────────
        public void Init(int width, int height)
        {
            MathFast.Initialize();
            Rand.InitSeed(42);

            ShaderManager.Instance.AddShader(new ColorShader(StrRes.PROJECT_PATH));
            _colorShader = ShaderManager.Instance.GetShader<ColorShader>();

            _treeShader = new TreeWindShader(StrRes.PROJECT_PATH);
            _treeShader2 = new TreeWindShader2(StrRes.PROJECT_PATH);
            //_treeWindInstancedShader = new TreeWindInstancedShader(StrRes.PROJECT_PATH);
        }

        // ── Init2d ───────────────────────────────────────────────────
        public void Init2d(int width, int height)
        {
            TextGLConfig.Aspect = (float)width / height;
            TextGLConfig.ProjectPath = StrRes.PROJECT_PATH;
            UiText2.FontFamilySet.AddFromFile(
                Path.GetDirectoryName(Application.ExecutablePath) + @"\fonts\fontList.txt");
            ShaderManager.Instance.AddShader(new UiText2.FontShader(StrRes.PROJECT_PATH));

            _hudGroup = new UiText2.Panel("root");
            _hudGroup.Bounds = Rect.Full;
            _hudGroup.AddText("fps", x: 0.5f, y: 0.02f);
            _hudGroup.AddText("info", x: 0.01f, y: 0.02f, initialText: TITLE);
            _hudGroup.AddText("mode", x: 0.01f, y: 0.06f, fontSize: 0.9f);
            _hudGroup.AddText("sun", x: 0.01f, y: 0.10f, fontSize: 0.8f);
            _hudGroup.AddText("camPos", x: 0.01f, y: 0.13f, fontSize: 0.8f, maxChars: 120);
            _hudGroup.AddText("hint", x: 0.01f, y: 0.95f, fontSize: 0.75f,
                initialText: "1=1차단일  2=2차단일  3=인스턴스  ←→↑↓=태양  G=그리드  ?=축  Space=이동속도");
        }

        // ── Init3d ───────────────────────────────────────────────────
        public void Init3d(int width, int height)
        {
            _glControl3.InitGridShader(StrRes.PROJECT_PATH);
            _worldAxisRenderer = new WorldAxisRenderer(StrRes.PROJECT_PATH);

            float azimuth = float.Parse(IniFile.GetPrivateProfileString("sunlight", "Azimuth", "30"));
            float elevation = float.Parse(IniFile.GetPrivateProfileString("sunlight", "elevation", "45"));
            _sunLight = new SunLight(azimuth, elevation);

            _lightingManager = new LightingManager();
            _lightingManager.SetSunDirection(_sunLight.Direction);

            _treeMesh = new TreeMeshBuilder(seed: 42);
            _treeMesh.Build();

            _treeMesh2 = new TreeMeshBuilder2(seed: 42);
            _treeMesh2.Build();

            _treeRenderer = new TreeInstanceRenderer(_treeMesh2, seed: 1234);
            _treeRenderer.PlaceGrid(columns: 30, rows: 30, spacing: 5f);  // 100그루
            _treeRenderer.Upload();

            _isLoaded = true;
        }

        // ── Start ────────────────────────────────────────────────────
        public void Start()
        {
            ShaderManager.PrintCompileMessages();
            FileHashManager.Finalize();

            Constants.CAMERA_MOVE_DELTA = 10.0f;
            UpdateModeHud();
        }

        // ── UpdateFrame ──────────────────────────────────────────────
        public void UpdateFrame(int deltaTime, int width, int height, Camera camera)
        {
            if (!_isLoaded) return;

            if (!_isStarted) { Start(); _isStarted = true; }

            _vp = camera.VPMatrix;
            _lightingManager.Update();

            float fps = FramePerSecond.FPS;
            if (Math.Abs(fps - _lastFps) > 0.5f)
            {
                _hudGroup.SetText("fps", $"FPS: {fps:F1}");
                _lastFps = fps;
            }

            _hudGroup.SetText("sun",
                $"태양 — 방위각 {_sunLight.Azimuth:F1}°  고도각 {_sunLight.Elevation:F1}°");
            _hudGroup.SetText("camPos",
                $"카메라 ({camera.PivotPosition.x:F1}, {camera.PivotPosition.y:F1}, {camera.PivotPosition.z:F1})  Dist={camera.Distance:F1}m");
        }

        // ── RenderFrame ──────────────────────────────────────────────
        public void RenderFrame(double deltaTime, Vertex4f backcolor, Camera camera)
        {
            if (!_isLoaded || !_isStarted) return;

            int w = _glControl3.Width;
            int h = _glControl3.Height;

            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            Gl.Viewport(0, 0, w, h);
            Gl.ClearColor(0.18f, 0.20f, 0.24f, 1.0f);
            Gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
            Gl.Enable(EnableCap.DepthTest);
            Gl.Enable(EnableCap.CullFace);
            Gl.PolygonMode(MaterialFace.Front, _glControl3.PolygonMode);

            float time = (float)(DateTime.Now - _startTime).TotalSeconds;

            // ── 나무 렌더링 ──────────────────────────────────────────
            if (_renderMode == 1)
            {
                // 모드 1: 1차 가지 단일
                _treeShader.Bind();
                _treeShader.UploadMVP(camera.VPMatrix);
                _treeShader.UploadModel(Matrix4x4f.Identity);
                _treeShader.UploadTime(time);
                _treeShader.UploadWind(1f, 0f, 0.5f);
                _treeShader.UploadSunDir(_sunLight.Direction);
                _treeShader.UploadTreeHeight(8f);
                Gl.BindVertexArray(_treeMesh.Vao);
                Gl.DrawElements(PrimitiveType.Triangles, _treeMesh.IndexCount,
                    DrawElementsType.UnsignedInt, IntPtr.Zero);
                Gl.BindVertexArray(0);
                _treeShader.Unbind();
            }
            else if (_renderMode == 2)
            {
                // 모드 2: 2차 가지 단일
                _treeShader2.Bind();
                _treeShader2.UploadMVP(camera.VPMatrix);
                _treeShader2.UploadModel(Matrix4x4f.Identity);
                _treeShader2.UploadTime(time);
                _treeShader2.UploadWind(1f, 0f, 0.1f);
                _treeShader2.UploadSunDir(_sunLight.Direction);
                _treeShader2.UploadTreeHeight(8f);
                Gl.BindVertexArray(_treeMesh2.Vao);
                Gl.DrawElements(PrimitiveType.Triangles, _treeMesh2.IndexCount,
                    DrawElementsType.UnsignedInt, IntPtr.Zero);
                Gl.BindVertexArray(0);
                _treeShader2.Unbind();
            }
            else // _renderMode == 3
            {
                // 모드 3: 2차 가지 인스턴스 900그루
                _treeWindInstancedShader.Bind();
                _treeWindInstancedShader.UploadVP(camera.VPMatrix);
                _treeWindInstancedShader.UploadTime(time);
                _treeWindInstancedShader.UploadWind(1f, 0f, 0.5f);
                _treeWindInstancedShader.UploadSunDir(_sunLight.Direction);
                //_treeWindInstancedShader.UploadTreeHeight(8f);
                _treeRenderer.Draw();
                _treeWindInstancedShader.Unbind();
            }

            // ── 월드축 ───────────────────────────────────────────────
            if (_isVisibleWorldAxis)
                _worldAxisRenderer.Render(camera.VPMatrix);

            // ── 2D HUD ───────────────────────────────────────────────
            Gl.Disable(EnableCap.DepthTest);
            Gl.Enable(EnableCap.Blend);
            Gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
            Gl.Disable(EnableCap.CullFace);
            Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);
            _hudGroup.Render(Rect.Full);
            Gl.Disable(EnableCap.Blend);
            Gl.Enable(EnableCap.DepthTest);
        }

        // ── 입력 ─────────────────────────────────────────────────────
        public void PreviewKeyDownEvent(object sender, PreviewKeyDownEventArgs e)
        {
            switch (e.KeyCode)
            {
                case Keys.Left:
                case Keys.Right:
                case Keys.Up:
                case Keys.Down:
                    e.IsInputKey = true; break;
            }
        }

        public void KeyDownEvent(object sender, KeyEventArgs e)
        {
            const float dTheta = 3f;
            bool dirty = false;

            switch (e.KeyCode)
            {
                case Keys.Left: _sunLight.SetDeltaAzimuth(dTheta); dirty = true; break;
                case Keys.Right: _sunLight.SetDeltaAzimuth(-dTheta); dirty = true; break;
                case Keys.Up: _sunLight.SetDeltaElevation(dTheta * 0.2f); dirty = true; break;
                case Keys.Down: _sunLight.SetDeltaElevation(-dTheta * 0.2f); dirty = true; break;
            }

            if (dirty)
            {
                _lightingManager.SetSunDirection(_sunLight.Direction);
                _lightingManager.Lighting.UpdateByElevation(_sunLight.Elevation);
                _lightingManager.SetDirty();
            }
        }

        public void KeyUpEvent(object sender, KeyEventArgs e)
        {
            switch (e.KeyCode)
            {
                // ── 렌더 모드 전환 ──────────────────────────────────
                case Keys.D1: _renderMode = 1; UpdateModeHud(); break;
                case Keys.D2: _renderMode = 2; UpdateModeHud(); break;
                case Keys.D3: _renderMode = 3; UpdateModeHud(); break;

                // ── 기타 ────────────────────────────────────────────
                case Keys.OemQuestion:
                    _isVisibleWorldAxis = !_isVisibleWorldAxis;
                    break;
                case Keys.G:
                    _glControl3.IsVisibleGrid = !_glControl3.IsVisibleGrid;
                    break;
                case Keys.Space:
                    if (Constants.CAMERA_MOVE_DELTA == 10f) Constants.CAMERA_MOVE_DELTA = 50f;
                    else if (Constants.CAMERA_MOVE_DELTA == 50f) Constants.CAMERA_MOVE_DELTA = 200f;
                    else Constants.CAMERA_MOVE_DELTA = 10f;
                    _hudGroup.SetText("info", $"이동속도 {Constants.CAMERA_MOVE_DELTA} m/s");
                    break;
            }
        }

        private void UpdateModeHud()
        {
            if (_hudGroup == null) return;
            _hudGroup.SetText("mode", MODE_LABELS[_renderMode]);
        }

        public void MouseDnEvent(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
                _glControl3.MouseMode = GlControl3.MOUSE_GAME_MODE.CAMERA_ROUND_ROT;
        }

        public void MouseUpEvent(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
                _glControl3.MouseMode = GlControl3.MOUSE_GAME_MODE.NONE;
        }

        // ── 창 관련 ──────────────────────────────────────────────────
        public void WindTreeForm_Load(object sender, EventArgs e)
        {
            this.ClientSize = new Size(1280, 800);
            this.Location = new Point(600, 100);
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.StartPosition = FormStartPosition.Manual;
        }

        private void WindTreeForm_Resize(object sender, EventArgs e)
        {
            int w = _glControl3.Width, h = _glControl3.Height;
            if (w <= 0 || h <= 0) return;
            TextGLConfig.Aspect = (float)w / h;
            _hudGroup?.RebuildAll();
        }

        private void WindTreeForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            IniFile.WritePrivateProfileString("sunlight", "Azimuth", _sunLight.Azimuth);
            IniFile.WritePrivateProfileString("sunlight", "Elevation", _sunLight.Elevation);
            _hudGroup?.Dispose();
        }

        public void Form_Load(object sender, EventArgs e)
        {

        }
    }
}