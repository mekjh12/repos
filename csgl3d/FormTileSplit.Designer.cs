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
            // 
            // lblInputDir
            // 
            this.lblInputDir.Location = new System.Drawing.Point(12, 15);
            this.lblInputDir.Name = "lblInputDir";
            this.lblInputDir.Size = new System.Drawing.Size(70, 20);
            this.lblInputDir.TabIndex = 0;
            this.lblInputDir.Text = "입력 폴더:";
            // 
            // txtInputDir
            // 
            this.txtInputDir.Location = new System.Drawing.Point(85, 12);
            this.txtInputDir.Name = "txtInputDir";
            this.txtInputDir.ReadOnly = true;
            this.txtInputDir.Size = new System.Drawing.Size(380, 21);
            this.txtInputDir.TabIndex = 1;
            // 
            // btnBrowseInput
            // 
            this.btnBrowseInput.Location = new System.Drawing.Point(472, 11);
            this.btnBrowseInput.Name = "btnBrowseInput";
            this.btnBrowseInput.Size = new System.Drawing.Size(60, 25);
            this.btnBrowseInput.TabIndex = 2;
            this.btnBrowseInput.Text = "찾기...";
            this.btnBrowseInput.Click += new System.EventHandler(this.btnBrowseInput_Click);
            // 
            // lblSuffix
            // 
            this.lblSuffix.Location = new System.Drawing.Point(12, 48);
            this.lblSuffix.Name = "lblSuffix";
            this.lblSuffix.Size = new System.Drawing.Size(70, 20);
            this.lblSuffix.TabIndex = 3;
            this.lblSuffix.Text = "타입:";
            // 
            // cmbSuffix
            // 
            this.cmbSuffix.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cmbSuffix.Items.AddRange(new object[] {
            "_rgb3u8_elev",
            "_rgb3u8_elev_low",
            "_rgb3u8_normal",
            "_rgb3u8_normal_low",
            "_feature"});
            this.cmbSuffix.Location = new System.Drawing.Point(85, 45);
            this.cmbSuffix.Name = "cmbSuffix";
            this.cmbSuffix.Size = new System.Drawing.Size(200, 20);
            this.cmbSuffix.TabIndex = 4;
            // 
            // lblSubTileSize
            // 
            this.lblSubTileSize.Location = new System.Drawing.Point(295, 48);
            this.lblSubTileSize.Name = "lblSubTileSize";
            this.lblSubTileSize.Size = new System.Drawing.Size(60, 20);
            this.lblSubTileSize.TabIndex = 5;
            this.lblSubTileSize.Text = "서브타일:";
            // 
            // cmbSubTileSize
            // 
            this.cmbSubTileSize.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cmbSubTileSize.Items.AddRange(new object[] {
            "512 × 512",
            "256 × 256",
            "128 × 128"});
            this.cmbSubTileSize.Location = new System.Drawing.Point(358, 45);
            this.cmbSubTileSize.Name = "cmbSubTileSize";
            this.cmbSubTileSize.Size = new System.Drawing.Size(100, 20);
            this.cmbSubTileSize.TabIndex = 6;
            // 
            // btnScan
            // 
            this.btnScan.Location = new System.Drawing.Point(472, 44);
            this.btnScan.Name = "btnScan";
            this.btnScan.Size = new System.Drawing.Size(60, 25);
            this.btnScan.TabIndex = 7;
            this.btnScan.Text = "스캔";
            this.btnScan.Click += new System.EventHandler(this.btnScan_Click);
            // 
            // lstFiles
            // 
            this.lstFiles.HorizontalScrollbar = true;
            this.lstFiles.ItemHeight = 12;
            this.lstFiles.Location = new System.Drawing.Point(12, 80);
            this.lstFiles.Name = "lstFiles";
            this.lstFiles.Size = new System.Drawing.Size(520, 172);
            this.lstFiles.TabIndex = 8;
            // 
            // lblFileCount
            // 
            this.lblFileCount.Location = new System.Drawing.Point(12, 265);
            this.lblFileCount.Name = "lblFileCount";
            this.lblFileCount.Size = new System.Drawing.Size(200, 20);
            this.lblFileCount.TabIndex = 9;
            this.lblFileCount.Text = "파일: 0개";
            // 
            // progressBar
            // 
            this.progressBar.Location = new System.Drawing.Point(12, 292);
            this.progressBar.Name = "progressBar";
            this.progressBar.Size = new System.Drawing.Size(520, 20);
            this.progressBar.TabIndex = 12;
            // 
            // lblProgress
            // 
            this.lblProgress.Location = new System.Drawing.Point(12, 317);
            this.lblProgress.Name = "lblProgress";
            this.lblProgress.Size = new System.Drawing.Size(400, 20);
            this.lblProgress.TabIndex = 13;
            this.lblProgress.Text = "대기 중...";
            // 
            // btnConvert
            // 
            this.btnConvert.Location = new System.Drawing.Point(360, 312);
            this.btnConvert.Name = "btnConvert";
            this.btnConvert.Size = new System.Drawing.Size(80, 28);
            this.btnConvert.TabIndex = 14;
            this.btnConvert.Text = "변환 시작";
            this.btnConvert.Click += new System.EventHandler(this.btnConvert_Click);
            // 
            // btnCancel
            // 
            this.btnCancel.Enabled = false;
            this.btnCancel.Location = new System.Drawing.Point(452, 312);
            this.btnCancel.Name = "btnCancel";
            this.btnCancel.Size = new System.Drawing.Size(80, 28);
            this.btnCancel.TabIndex = 15;
            this.btnCancel.Text = "취소";
            this.btnCancel.Click += new System.EventHandler(this.btnCancel_Click);
            // 
            // lstLog
            // 
            this.lstLog.HorizontalScrollbar = true;
            this.lstLog.ItemHeight = 12;
            this.lstLog.Location = new System.Drawing.Point(12, 350);
            this.lstLog.Name = "lstLog";
            this.lstLog.Size = new System.Drawing.Size(520, 148);
            this.lstLog.TabIndex = 16;
            // 
            // chkDeleteOriginal
            // 
            this.chkDeleteOriginal.Location = new System.Drawing.Point(385, 263);
            this.chkDeleteOriginal.Name = "chkDeleteOriginal";
            this.chkDeleteOriginal.Size = new System.Drawing.Size(140, 20);
            this.chkDeleteOriginal.TabIndex = 11;
            this.chkDeleteOriginal.Text = "변환 후 원본 삭제";
            // 
            // chkSkipExisting
            // 
            this.chkSkipExisting.Checked = true;
            this.chkSkipExisting.CheckState = System.Windows.Forms.CheckState.Checked;
            this.chkSkipExisting.Location = new System.Drawing.Point(220, 263);
            this.chkSkipExisting.Name = "chkSkipExisting";
            this.chkSkipExisting.Size = new System.Drawing.Size(160, 20);
            this.chkSkipExisting.TabIndex = 10;
            this.chkSkipExisting.Text = "이미 변환된 파일 건너뜀";
            // 
            // FormTileSplit
            // 
            this.ClientSize = new System.Drawing.Size(550, 520);
            this.Controls.Add(this.lblInputDir);
            this.Controls.Add(this.txtInputDir);
            this.Controls.Add(this.btnBrowseInput);
            this.Controls.Add(this.lblSuffix);
            this.Controls.Add(this.cmbSuffix);
            this.Controls.Add(this.lblSubTileSize);
            this.Controls.Add(this.cmbSubTileSize);
            this.Controls.Add(this.btnScan);
            this.Controls.Add(this.lstFiles);
            this.Controls.Add(this.lblFileCount);
            this.Controls.Add(this.chkSkipExisting);
            this.Controls.Add(this.chkDeleteOriginal);
            this.Controls.Add(this.progressBar);
            this.Controls.Add(this.lblProgress);
            this.Controls.Add(this.btnConvert);
            this.Controls.Add(this.btnCancel);
            this.Controls.Add(this.lstLog);
            this.Name = "FormTileSplit";
            this.Text = "타일 → 서브타일 변환기";
            this.Load += new System.EventHandler(this.FormTileSplit_Load_1);
            this.ResumeLayout(false);
            this.PerformLayout();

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