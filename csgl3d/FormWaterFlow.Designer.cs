namespace csgl3d
{
    partial class FormWaterFlow
    {
        private System.ComponentModel.IContainer components = null;

        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
                components.Dispose();
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        private void InitializeComponent()
        {
            this.picOriginal = new System.Windows.Forms.PictureBox();
            this.picReadBuffer = new System.Windows.Forms.PictureBox();
            this.picWriteBuffer = new System.Windows.Forms.PictureBox();
            this.menuStrip1 = new System.Windows.Forms.MenuStrip();
            this.팡리ToolStripMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            this.열기ToolStripMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            this.toolStripSeparator1 = new System.Windows.Forms.ToolStripSeparator();
            this.종료ToolStripMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            this.실행ToolStripMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            this.초기화ToolStripMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            this.실행ToolStripMenuItem1 = new System.Windows.Forms.ToolStripMenuItem();
            this.중앙에물뿌리기ToolStripMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            this.테스트ToolStripMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            this.랜덤하게물뿌리기ToolStripMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            this.보기ToolStripMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            this.gPU에서가져오기ToolStripMenuItem = new System.Windows.Forms.ToolStripMenuItem();
            this.openFileDialog1 = new System.Windows.Forms.OpenFileDialog();
            this.saveFileDialog1 = new System.Windows.Forms.SaveFileDialog();
            this.txtPrint = new System.Windows.Forms.TextBox();
            this.glControl1 = new OpenGL.GlControl();
            this.chk_useHeightMap = new System.Windows.Forms.CheckBox();
            this.chk_auto_rain = new System.Windows.Forms.CheckBox();
            this.chk_play = new System.Windows.Forms.CheckBox();
            this.chk_river_pass1 = new System.Windows.Forms.CheckBox();
            this.btnExport = new System.Windows.Forms.Button();
            this.sld_velocity = new LabeledSlider();
            this.sld_color_scaled = new LabeledSlider();
            this.sld_rain_amout = new LabeledSlider();
            this.sld_evaporationFactor = new LabeledSlider();
            this.sld_minWaterDepth = new LabeledSlider();
            this.sld_minFluxMagnitude = new LabeledSlider();
            this.sld_deepWaterDepth = new LabeledSlider();
            this.sld_iterations = new LabeledSlider();

            // 패널들
            this.pnlRight = new System.Windows.Forms.Panel();
            this.pnlSim = new System.Windows.Forms.Panel();
            this.pnlRiver = new System.Windows.Forms.Panel();
            this.pnlPreview = new System.Windows.Forms.Panel();
            this.lblSim = new System.Windows.Forms.Label();
            this.lblRiver = new System.Windows.Forms.Label();
            this.lblPreview = new System.Windows.Forms.Label();
            this.lblLog = new System.Windows.Forms.Label();

            ((System.ComponentModel.ISupportInitialize)(this.picOriginal)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.picReadBuffer)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.picWriteBuffer)).BeginInit();
            this.menuStrip1.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.sld_velocity.TrackBar)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.sld_color_scaled.TrackBar)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.sld_rain_amout.TrackBar)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.sld_evaporationFactor.TrackBar)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.sld_minWaterDepth.TrackBar)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.sld_minFluxMagnitude.TrackBar)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.sld_deepWaterDepth.TrackBar)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.sld_iterations.TrackBar)).BeginInit();
            this.SuspendLayout();

            // ════════════════════════════════════════════
            // menuStrip1
            // ════════════════════════════════════════════
            this.menuStrip1.BackColor = System.Drawing.Color.FromArgb(20, 30, 40);
            this.menuStrip1.ForeColor = System.Drawing.Color.FromArgb(180, 210, 230);
            this.menuStrip1.Items.AddRange(new System.Windows.Forms.ToolStripItem[] {
                this.팡리ToolStripMenuItem,
                this.실행ToolStripMenuItem,
                this.보기ToolStripMenuItem });
            this.menuStrip1.Location = new System.Drawing.Point(0, 0);
            this.menuStrip1.Name = "menuStrip1";
            this.menuStrip1.Size = new System.Drawing.Size(1540, 24);
            this.menuStrip1.TabIndex = 0;

            this.팡리ToolStripMenuItem.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] {
                this.열기ToolStripMenuItem, this.toolStripSeparator1, this.종료ToolStripMenuItem });
            this.팡리ToolStripMenuItem.Name = "팡리ToolStripMenuItem";
            this.팡리ToolStripMenuItem.Text = "파일";

            this.열기ToolStripMenuItem.Name = "열기ToolStripMenuItem";
            this.열기ToolStripMenuItem.ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.O;
            this.열기ToolStripMenuItem.Text = "열기";
            this.열기ToolStripMenuItem.Click += new System.EventHandler(this.열기ToolStripMenuItem_Click);

            this.toolStripSeparator1.Name = "toolStripSeparator1";

            this.종료ToolStripMenuItem.Name = "종료ToolStripMenuItem";
            this.종료ToolStripMenuItem.Text = "종료";
            this.종료ToolStripMenuItem.Click += new System.EventHandler(this.종료ToolStripMenuItem_Click);

            this.실행ToolStripMenuItem.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] {
                this.초기화ToolStripMenuItem, this.실행ToolStripMenuItem1,
                this.중앙에물뿌리기ToolStripMenuItem, this.테스트ToolStripMenuItem,
                this.랜덤하게물뿌리기ToolStripMenuItem });
            this.실행ToolStripMenuItem.Name = "실행ToolStripMenuItem";
            this.실행ToolStripMenuItem.Text = "실행";

            this.초기화ToolStripMenuItem.Name = "초기화ToolStripMenuItem";
            this.초기화ToolStripMenuItem.ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Q;
            this.초기화ToolStripMenuItem.Text = "초기화";
            this.초기화ToolStripMenuItem.Click += new System.EventHandler(this.초기화ToolStripMenuItem_Click);

            this.실행ToolStripMenuItem1.Name = "실행ToolStripMenuItem1";
            this.실행ToolStripMenuItem1.ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.R;
            this.실행ToolStripMenuItem1.Text = "실행";
            this.실행ToolStripMenuItem1.Click += new System.EventHandler(this.실행ToolStripMenuItem1_Click);

            this.중앙에물뿌리기ToolStripMenuItem.Name = "중앙에물뿌리기ToolStripMenuItem";
            this.중앙에물뿌리기ToolStripMenuItem.ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.W;
            this.중앙에물뿌리기ToolStripMenuItem.Text = "중앙에 물 뿌리기";
            this.중앙에물뿌리기ToolStripMenuItem.Click += new System.EventHandler(this.중앙에물뿌리기ToolStripMenuItem_Click);

            this.테스트ToolStripMenuItem.Name = "테스트ToolStripMenuItem";
            this.테스트ToolStripMenuItem.ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.E;
            this.테스트ToolStripMenuItem.Text = "테스트";
            this.테스트ToolStripMenuItem.Click += new System.EventHandler(this.테스트ToolStripMenuItem_Click);

            this.랜덤하게물뿌리기ToolStripMenuItem.Name = "랜덤하게물뿌리기ToolStripMenuItem";
            this.랜덤하게물뿌리기ToolStripMenuItem.Text = "랜덤하게 물 뿌리기";

            this.보기ToolStripMenuItem.DropDownItems.AddRange(new System.Windows.Forms.ToolStripItem[] {
                this.gPU에서가져오기ToolStripMenuItem });
            this.보기ToolStripMenuItem.Name = "보기ToolStripMenuItem";
            this.보기ToolStripMenuItem.Text = "보기";

            this.gPU에서가져오기ToolStripMenuItem.Name = "gPU에서가져오기ToolStripMenuItem";
            this.gPU에서가져오기ToolStripMenuItem.ShortcutKeys = System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.F;
            this.gPU에서가져오기ToolStripMenuItem.Text = "GPU에서 가져오기";
            this.gPU에서가져오기ToolStripMenuItem.Click += new System.EventHandler(this.gPU에서가져오기ToolStripMenuItem_Click);

            // ════════════════════════════════════════════
            // glControl1  (좌측 메인 뷰포트, Anchor로 리사이즈 대응)
            // ════════════════════════════════════════════
            this.glControl1.Anchor = System.Windows.Forms.AnchorStyles.Top
                                   | System.Windows.Forms.AnchorStyles.Bottom
                                   | System.Windows.Forms.AnchorStyles.Left
                                   | System.Windows.Forms.AnchorStyles.Right;
            this.glControl1.Animation = true;
            this.glControl1.BackColor = System.Drawing.Color.FromArgb(10, 14, 20);
            this.glControl1.ColorBits = 24u;
            this.glControl1.DepthBits = 24u;
            this.glControl1.Location = new System.Drawing.Point(0, 24);
            this.glControl1.MultisampleBits = 0u;
            this.glControl1.Name = "glControl1";
            this.glControl1.Size = new System.Drawing.Size(1060, 916);
            this.glControl1.StencilBits = 0u;
            this.glControl1.TabIndex = 1;
            this.glControl1.Render += new System.EventHandler<OpenGL.GlControlEventArgs>(this.glControl1_Render);
            this.glControl1.KeyUp += new System.Windows.Forms.KeyEventHandler(this.glControl1_KeyUp);

            // ════════════════════════════════════════════
            // pnlRight  — 우측 전체 컨테이너 (고정 폭 480)
            // ════════════════════════════════════════════
            this.pnlRight.Anchor = System.Windows.Forms.AnchorStyles.Top
                                    | System.Windows.Forms.AnchorStyles.Bottom
                                    | System.Windows.Forms.AnchorStyles.Right;
            this.pnlRight.BackColor = System.Drawing.Color.FromArgb(14, 20, 28);
            this.pnlRight.Location = new System.Drawing.Point(1060, 24);
            this.pnlRight.Name = "pnlRight";
            this.pnlRight.Size = new System.Drawing.Size(480, 916);

            // ── § 시뮬레이션 섹션 ──────────────────────────
            int PW = 460; // 패널 내부 컨트롤 폭
            int X0 = 10;  // 좌측 여백

            this.lblSim.AutoSize = false;
            this.lblSim.BackColor = System.Drawing.Color.FromArgb(20, 35, 50);
            this.lblSim.ForeColor = System.Drawing.Color.FromArgb(74, 158, 255);
            this.lblSim.Font = new System.Drawing.Font("Consolas", 8.5f, System.Drawing.FontStyle.Bold);
            this.lblSim.Location = new System.Drawing.Point(0, 0);
            this.lblSim.Name = "lblSim";
            this.lblSim.Size = new System.Drawing.Size(480, 22);
            this.lblSim.Text = "  ▸ 시뮬레이션";
            this.lblSim.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;

            // 체크박스 그룹
            int cy = 28;
            SetChk(this.chk_play, "▶ Play / Stop", X0, cy, true); cy += 24;
            SetChk(this.chk_auto_rain, "☁ Auto Rain", X0, cy, true); cy += 24;
            SetChk(this.chk_useHeightMap, "🗻 Height Map", X0 + 150, 28, true);

            // 슬라이더들
            SetSld(this.sld_velocity, "이동속도", 1, 100, 1, X0, cy); cy += 34;
            SetSld(this.sld_color_scaled, "색상스케일", 1, 100, 1, X0, cy); cy += 34;
            SetSld(this.sld_rain_amout, "비의 양", 1, 200, 5, X0, cy); cy += 34;
            SetSld(this.sld_evaporationFactor, "증발률", 1, 1000, 1, X0, cy); cy += 34;

            this.sld_color_scaled.DragLeave += new System.EventHandler(this.sld_color_scaled_DragLeave);

            // ── § River Mask 섹션 ──────────────────────────
            cy += 6;
            this.lblRiver.AutoSize = false;
            this.lblRiver.BackColor = System.Drawing.Color.FromArgb(20, 35, 50);
            this.lblRiver.ForeColor = System.Drawing.Color.FromArgb(64, 192, 255);
            this.lblRiver.Font = new System.Drawing.Font("Consolas", 8.5f, System.Drawing.FontStyle.Bold);
            this.lblRiver.Location = new System.Drawing.Point(0, cy);
            this.lblRiver.Name = "lblRiver";
            this.lblRiver.Size = new System.Drawing.Size(480, 22);
            this.lblRiver.Text = "  ▸ River Mask";
            this.lblRiver.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            cy += 24;

            SetChk(this.chk_river_pass1, "강 마스크 표시", X0, cy, true); cy += 28;

            SetSld(this.sld_minWaterDepth, "MinWaterD", 1, 1000, 80, X0, cy); cy += 34;
            SetSld(this.sld_minFluxMagnitude, "MinFluxMa", 1, 1000, 10, X0, cy); cy += 34;
            SetSld(this.sld_deepWaterDepth, "DeepWater", 1, 1000, 200, X0, cy); cy += 34;
            SetSld(this.sld_iterations, "침식+팽창", 1, 20, 3, X0, cy); cy += 34;

            // ── Export 버튼 ────────────────────────────────
            cy += 8;
            this.btnExport.BackColor = System.Drawing.Color.FromArgb(14, 40, 80);
            this.btnExport.FlatAppearance.BorderColor = System.Drawing.Color.FromArgb(42, 90, 160);
            this.btnExport.FlatAppearance.BorderSize = 1;
            this.btnExport.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.btnExport.ForeColor = System.Drawing.Color.FromArgb(74, 158, 255);
            this.btnExport.Font = new System.Drawing.Font("Consolas", 9f, System.Drawing.FontStyle.Bold);
            this.btnExport.Location = new System.Drawing.Point(X0, cy);
            this.btnExport.Name = "btnExport";
            this.btnExport.Size = new System.Drawing.Size(PW, 32);
            this.btnExport.TabIndex = 50;
            this.btnExport.Text = "💾  내보내기 (PNG)";
            this.btnExport.Click += new System.EventHandler(this.btnExport_Click);
            cy += 40;

            // ── § 프리뷰 섹션 ──────────────────────────────
            this.lblPreview.AutoSize = false;
            this.lblPreview.BackColor = System.Drawing.Color.FromArgb(20, 35, 50);
            this.lblPreview.ForeColor = System.Drawing.Color.FromArgb(100, 180, 100);
            this.lblPreview.Font = new System.Drawing.Font("Consolas", 8.5f, System.Drawing.FontStyle.Bold);
            this.lblPreview.Location = new System.Drawing.Point(0, cy);
            this.lblPreview.Name = "lblPreview";
            this.lblPreview.Size = new System.Drawing.Size(480, 22);
            this.lblPreview.Text = "  ▸ 버퍼 프리뷰";
            this.lblPreview.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            cy += 24;

            int picW = (PW - 6) / 3; // 세 개 나란히
            SetPic(this.picOriginal, "picOriginal", X0, cy, picW);
            SetPic(this.picReadBuffer, "picReadBuffer", X0 + picW + 3, cy, picW);
            SetPic(this.picWriteBuffer, "picWriteBuffer", X0 + (picW + 3) * 2, cy, picW);
            cy += picW + 6;

            // ── § 로그 ─────────────────────────────────────
            this.lblLog.AutoSize = false;
            this.lblLog.BackColor = System.Drawing.Color.FromArgb(20, 35, 50);
            this.lblLog.ForeColor = System.Drawing.Color.FromArgb(96, 140, 160);
            this.lblLog.Font = new System.Drawing.Font("Consolas", 8.5f, System.Drawing.FontStyle.Bold);
            this.lblLog.Location = new System.Drawing.Point(0, cy);
            this.lblLog.Name = "lblLog";
            this.lblLog.Size = new System.Drawing.Size(480, 22);
            this.lblLog.Text = "  ▸ 로그";
            this.lblLog.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            cy += 24;

            this.txtPrint.Anchor = System.Windows.Forms.AnchorStyles.Top
                                      | System.Windows.Forms.AnchorStyles.Bottom
                                      | System.Windows.Forms.AnchorStyles.Left
                                      | System.Windows.Forms.AnchorStyles.Right;
            this.txtPrint.BackColor = System.Drawing.Color.FromArgb(8, 12, 18);
            this.txtPrint.ForeColor = System.Drawing.Color.FromArgb(140, 190, 210);
            this.txtPrint.BorderStyle = System.Windows.Forms.BorderStyle.None;
            this.txtPrint.Font = new System.Drawing.Font("Consolas", 8.5f);
            this.txtPrint.Location = new System.Drawing.Point(X0, cy);
            this.txtPrint.Multiline = true;
            this.txtPrint.Name = "txtPrint";
            this.txtPrint.ReadOnly = true;
            this.txtPrint.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this.txtPrint.Size = new System.Drawing.Size(PW, 150);
            this.txtPrint.TabIndex = 60;

            // pnlRight에 컨트롤 추가
            this.pnlRight.Controls.Add(this.lblSim);
            this.pnlRight.Controls.Add(this.chk_play);
            this.pnlRight.Controls.Add(this.chk_auto_rain);
            this.pnlRight.Controls.Add(this.chk_useHeightMap);
            this.pnlRight.Controls.Add(this.sld_velocity);
            this.pnlRight.Controls.Add(this.sld_color_scaled);
            this.pnlRight.Controls.Add(this.sld_rain_amout);
            this.pnlRight.Controls.Add(this.sld_evaporationFactor);
            this.pnlRight.Controls.Add(this.lblRiver);
            this.pnlRight.Controls.Add(this.chk_river_pass1);
            this.pnlRight.Controls.Add(this.sld_minWaterDepth);
            this.pnlRight.Controls.Add(this.sld_minFluxMagnitude);
            this.pnlRight.Controls.Add(this.sld_deepWaterDepth);
            this.pnlRight.Controls.Add(this.sld_iterations);
            this.pnlRight.Controls.Add(this.btnExport);
            this.pnlRight.Controls.Add(this.lblPreview);
            this.pnlRight.Controls.Add(this.picOriginal);
            this.pnlRight.Controls.Add(this.picReadBuffer);
            this.pnlRight.Controls.Add(this.picWriteBuffer);
            this.pnlRight.Controls.Add(this.lblLog);
            this.pnlRight.Controls.Add(this.txtPrint);

            // ════════════════════════════════════════════
            // openFileDialog
            // ════════════════════════════════════════════
            this.openFileDialog1.FileName = "openFileDialog1";

            // ════════════════════════════════════════════
            // FormWaterFlow
            // ════════════════════════════════════════════
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 12F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.BackColor = System.Drawing.Color.FromArgb(10, 14, 20);
            this.ClientSize = new System.Drawing.Size(1540, 940);
            this.Controls.Add(this.glControl1);
            this.Controls.Add(this.pnlRight);
            this.Controls.Add(this.menuStrip1);
            this.MainMenuStrip = this.menuStrip1;
            this.MinimumSize = new System.Drawing.Size(1200, 700);
            this.Name = "FormWaterFlow";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
            this.Text = "🌊 Water Flow Simulation";
            this.Load += new System.EventHandler(this.FormWaterFlow_Load);

            ((System.ComponentModel.ISupportInitialize)(this.picOriginal)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.picReadBuffer)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.picWriteBuffer)).EndInit();
            this.menuStrip1.ResumeLayout(false);
            this.menuStrip1.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.sld_velocity.TrackBar)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.sld_color_scaled.TrackBar)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.sld_rain_amout.TrackBar)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.sld_evaporationFactor.TrackBar)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.sld_minWaterDepth.TrackBar)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.sld_minFluxMagnitude.TrackBar)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.sld_deepWaterDepth.TrackBar)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.sld_iterations.TrackBar)).EndInit();
            this.ResumeLayout(false);
            this.PerformLayout();
        }

        // ── 헬퍼: 슬라이더 공통 설정 ───────────────────────────────────────
        private void SetSld(LabeledSlider s, string title, int min, int max, int val, int x, int y)
        {
            s.BackColor = System.Drawing.Color.FromArgb(14, 20, 28);
            s.ForeColor = System.Drawing.Color.FromArgb(160, 200, 220);
            s.Location = new System.Drawing.Point(x, y);
            s.Minimum = min;
            s.Maximum = max;
            s.Value = val;
            s.LargeChange = 1;
            s.Size = new System.Drawing.Size(460, 32);
            s.Title = title;
            s.TrackBar.Minimum = min;
            s.TrackBar.Maximum = max;
            s.TrackBar.Value = val;
            s.TrackBar.LargeChange = 1;
            s.TrackBar.TickStyle = System.Windows.Forms.TickStyle.None;
            s.TrackBar.Location = new System.Drawing.Point(100, 4);
            s.TrackBar.Size = new System.Drawing.Size(250, 24);
        }

        // ── 헬퍼: 체크박스 공통 설정 ────────────────────────────────────────
        private void SetChk(System.Windows.Forms.CheckBox c, string text, int x, int y, bool chk)
        {
            c.AutoSize = true;
            c.Checked = chk;
            c.CheckState = chk ? System.Windows.Forms.CheckState.Checked
                               : System.Windows.Forms.CheckState.Unchecked;
            c.Location = new System.Drawing.Point(x, y);
            c.ForeColor = System.Drawing.Color.FromArgb(180, 210, 230);
            c.BackColor = System.Drawing.Color.Transparent;
            c.Font = new System.Drawing.Font("Consolas", 8.5f);
            c.Text = text;
            c.UseVisualStyleBackColor = false;
        }

        // ── 헬퍼: PictureBox 공통 설정 ──────────────────────────────────────
        private void SetPic(System.Windows.Forms.PictureBox p, string name, int x, int y, int size)
        {
            p.BackColor = System.Drawing.Color.FromArgb(8, 12, 18);
            p.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            p.Location = new System.Drawing.Point(x, y);
            p.Name = name;
            p.Size = new System.Drawing.Size(size, size);
            p.SizeMode = System.Windows.Forms.PictureBoxSizeMode.StretchImage;
            p.TabStop = false;
        }

        #endregion

        // ── 컨트롤 선언 ─────────────────────────────────────────────────────
        private System.Windows.Forms.PictureBox picOriginal;
        private System.Windows.Forms.PictureBox picReadBuffer;
        private System.Windows.Forms.PictureBox picWriteBuffer;
        private System.Windows.Forms.MenuStrip menuStrip1;
        private System.Windows.Forms.ToolStripMenuItem 팡리ToolStripMenuItem;
        private System.Windows.Forms.ToolStripMenuItem 종료ToolStripMenuItem;
        private System.Windows.Forms.ToolStripMenuItem 열기ToolStripMenuItem;
        private System.Windows.Forms.ToolStripSeparator toolStripSeparator1;
        private System.Windows.Forms.ToolStripMenuItem 실행ToolStripMenuItem;
        private System.Windows.Forms.ToolStripMenuItem 초기화ToolStripMenuItem;
        private System.Windows.Forms.ToolStripMenuItem 실행ToolStripMenuItem1;
        private System.Windows.Forms.ToolStripMenuItem 보기ToolStripMenuItem;
        private System.Windows.Forms.ToolStripMenuItem gPU에서가져오기ToolStripMenuItem;
        private System.Windows.Forms.ToolStripMenuItem 중앙에물뿌리기ToolStripMenuItem;
        private System.Windows.Forms.ToolStripMenuItem 테스트ToolStripMenuItem;
        private System.Windows.Forms.ToolStripMenuItem 랜덤하게물뿌리기ToolStripMenuItem;
        private System.Windows.Forms.OpenFileDialog openFileDialog1;
        private System.Windows.Forms.SaveFileDialog saveFileDialog1;
        private System.Windows.Forms.TextBox txtPrint;
        private OpenGL.GlControl glControl1;
        private System.Windows.Forms.CheckBox chk_useHeightMap;
        private System.Windows.Forms.CheckBox chk_auto_rain;
        private System.Windows.Forms.CheckBox chk_play;
        private System.Windows.Forms.CheckBox chk_river_pass1;
        private System.Windows.Forms.Button btnExport;
        private LabeledSlider sld_color_scaled;
        private LabeledSlider sld_velocity;
        private LabeledSlider sld_rain_amout;
        private LabeledSlider sld_evaporationFactor;
        private LabeledSlider sld_minWaterDepth;
        private LabeledSlider sld_minFluxMagnitude;
        private LabeledSlider sld_deepWaterDepth;
        private LabeledSlider sld_iterations;

        private System.Windows.Forms.Panel pnlRight;
        private System.Windows.Forms.Panel pnlSim;
        private System.Windows.Forms.Panel pnlRiver;
        private System.Windows.Forms.Panel pnlPreview;
        private System.Windows.Forms.Label lblSim;
        private System.Windows.Forms.Label lblRiver;
        private System.Windows.Forms.Label lblPreview;
        private System.Windows.Forms.Label lblLog;
    }
}