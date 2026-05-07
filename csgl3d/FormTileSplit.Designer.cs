namespace csgl3d
{
    partial class FormTileSplit
    {
        private System.ComponentModel.IContainer components = null;

        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null)) components.Dispose();
            base.Dispose(disposing);
        }

        private void InitializeComponent()
        {
            this.lblInputDir = new System.Windows.Forms.Label();
            this.txtInputDir = new System.Windows.Forms.TextBox();
            this.btnBrowseInput = new System.Windows.Forms.Button();

            this.lblSuffix = new System.Windows.Forms.Label();
            this.cmbSuffix = new System.Windows.Forms.ComboBox();

            this.lblSubTileSize = new System.Windows.Forms.Label();
            this.cmbSubTileSize = new System.Windows.Forms.ComboBox();

            this.btnScan = new System.Windows.Forms.Button();
            this.lstFiles = new System.Windows.Forms.ListBox();

            this.lblFileCount = new System.Windows.Forms.Label();

            this.progressBar = new System.Windows.Forms.ProgressBar();
            this.lblProgress = new System.Windows.Forms.Label();

            this.btnConvert = new System.Windows.Forms.Button();
            this.btnCancel = new System.Windows.Forms.Button();

            this.lstLog = new System.Windows.Forms.ListBox();
            this.chkDeleteOriginal = new System.Windows.Forms.CheckBox();
            this.chkSkipExisting = new System.Windows.Forms.CheckBox();

            this.folderBrowserDialog = new System.Windows.Forms.FolderBrowserDialog();

            this.SuspendLayout();

            // ── 입력 디렉토리 ──
            this.lblInputDir.Text = "입력 폴더:";
            this.lblInputDir.Location = new System.Drawing.Point(12, 15);
            this.lblInputDir.Size = new System.Drawing.Size(70, 20);

            this.txtInputDir.Location = new System.Drawing.Point(85, 12);
            this.txtInputDir.Size = new System.Drawing.Size(380, 23);
            this.txtInputDir.ReadOnly = true;

            this.btnBrowseInput.Text = "찾기...";
            this.btnBrowseInput.Location = new System.Drawing.Point(472, 11);
            this.btnBrowseInput.Size = new System.Drawing.Size(60, 25);
            this.btnBrowseInput.Click += new System.EventHandler(this.btnBrowseInput_Click);

            // ── 접미사 필터 ──
            this.lblSuffix.Text = "타입:";
            this.lblSuffix.Location = new System.Drawing.Point(12, 48);
            this.lblSuffix.Size = new System.Drawing.Size(70, 20);

            this.cmbSuffix.Location = new System.Drawing.Point(85, 45);
            this.cmbSuffix.Size = new System.Drawing.Size(200, 23);
            this.cmbSuffix.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cmbSuffix.Items.AddRange(new object[]
            {
                "_rgb3u8_elev",
                "_rgb3u8_elev_low",
                "_rgb3u8_normal",
                "_rgb3u8_normal_low",
                "_feature"
            });
            this.cmbSuffix.SelectedIndex = 0;

            // ── 서브타일 크기 ──
            this.lblSubTileSize.Text = "서브타일:";
            this.lblSubTileSize.Location = new System.Drawing.Point(295, 48);
            this.lblSubTileSize.Size = new System.Drawing.Size(60, 20);

            this.cmbSubTileSize.Location = new System.Drawing.Point(358, 45);
            this.cmbSubTileSize.Size = new System.Drawing.Size(100, 23);
            this.cmbSubTileSize.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cmbSubTileSize.Items.AddRange(new object[]
            {
                "512 × 512",
                "256 × 256",
                "128 × 128"
            });
            this.cmbSubTileSize.SelectedIndex = 1; // 기본 256

            // ── 스캔 버튼 ──
            this.btnScan.Text = "스캔";
            this.btnScan.Location = new System.Drawing.Point(472, 44);
            this.btnScan.Size = new System.Drawing.Size(60, 25);
            this.btnScan.Click += new System.EventHandler(this.btnScan_Click);

            // ── 파일 목록 ──
            this.lstFiles.Location = new System.Drawing.Point(12, 80);
            this.lstFiles.Size = new System.Drawing.Size(520, 180);
            this.lstFiles.HorizontalScrollbar = true;

            this.lblFileCount.Text = "파일: 0개";
            this.lblFileCount.Location = new System.Drawing.Point(12, 265);
            this.lblFileCount.Size = new System.Drawing.Size(200, 20);

            // ── 옵션 ──
            this.chkSkipExisting.Text = "이미 변환된 파일 건너뜀";
            this.chkSkipExisting.Location = new System.Drawing.Point(220, 263);
            this.chkSkipExisting.Size = new System.Drawing.Size(160, 20);
            this.chkSkipExisting.Checked = true;

            this.chkDeleteOriginal.Text = "변환 후 원본 삭제";
            this.chkDeleteOriginal.Location = new System.Drawing.Point(385, 263);
            this.chkDeleteOriginal.Size = new System.Drawing.Size(140, 20);
            this.chkDeleteOriginal.Checked = false;

            // ── 진행률 ──
            this.progressBar.Location = new System.Drawing.Point(12, 292);
            this.progressBar.Size = new System.Drawing.Size(520, 20);
            this.progressBar.Minimum = 0;
            this.progressBar.Maximum = 100;

            this.lblProgress.Text = "대기 중...";
            this.lblProgress.Location = new System.Drawing.Point(12, 317);
            this.lblProgress.Size = new System.Drawing.Size(400, 20);

            // ── 변환 / 취소 버튼 ──
            this.btnConvert.Text = "변환 시작";
            this.btnConvert.Location = new System.Drawing.Point(360, 312);
            this.btnConvert.Size = new System.Drawing.Size(80, 28);
            this.btnConvert.Click += new System.EventHandler(this.btnConvert_Click);

            this.btnCancel.Text = "취소";
            this.btnCancel.Location = new System.Drawing.Point(452, 312);
            this.btnCancel.Size = new System.Drawing.Size(80, 28);
            this.btnCancel.Enabled = false;
            this.btnCancel.Click += new System.EventHandler(this.btnCancel_Click);

            // ── 로그 ──
            this.lstLog.Location = new System.Drawing.Point(12, 350);
            this.lstLog.Size = new System.Drawing.Size(520, 155);
            this.lstLog.HorizontalScrollbar = true;

            // ── Form ──
            this.ClientSize = new System.Drawing.Size(550, 520);
            this.Text = "타일 → 서브타일 변환기";
            this.Controls.AddRange(new System.Windows.Forms.Control[]
            {
                lblInputDir, txtInputDir, btnBrowseInput,
                lblSuffix, cmbSuffix,
                lblSubTileSize, cmbSubTileSize,
                btnScan,
                lstFiles, lblFileCount,
                chkSkipExisting, chkDeleteOriginal,
                progressBar, lblProgress,
                btnConvert, btnCancel,
                lstLog
            });

            this.ResumeLayout(false);
        }

        private System.Windows.Forms.Label lblInputDir;
        private System.Windows.Forms.TextBox txtInputDir;
        private System.Windows.Forms.Button btnBrowseInput;
        private System.Windows.Forms.Label lblSuffix;
        private System.Windows.Forms.ComboBox cmbSuffix;
        private System.Windows.Forms.Label lblSubTileSize;
        private System.Windows.Forms.ComboBox cmbSubTileSize;
        private System.Windows.Forms.Button btnScan;
        private System.Windows.Forms.ListBox lstFiles;
        private System.Windows.Forms.Label lblFileCount;
        private System.Windows.Forms.ProgressBar progressBar;
        private System.Windows.Forms.Label lblProgress;
        private System.Windows.Forms.Button btnConvert;
        private System.Windows.Forms.Button btnCancel;
        private System.Windows.Forms.ListBox lstLog;
        private System.Windows.Forms.CheckBox chkDeleteOriginal;
        private System.Windows.Forms.CheckBox chkSkipExisting;
        private System.Windows.Forms.FolderBrowserDialog folderBrowserDialog;
    }
}