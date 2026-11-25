namespace csgl3d
{
    partial class FormTilePack
    {
        /// <summary>
        /// Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        // ── 컨트롤 선언 ──────────────────────────────────────────────────
        // 폴더 그룹
        private System.Windows.Forms.GroupBox grpFolder;
        private System.Windows.Forms.Label lblInputFolder;
        private System.Windows.Forms.TextBox _txtInputFolder;
        private System.Windows.Forms.Button _btnBrowseInput;
        private System.Windows.Forms.Label lblOutputFolder;
        private System.Windows.Forms.TextBox _txtOutputFolder;
        private System.Windows.Forms.Button _btnBrowseOutput;

        // 팩 설정 그룹
        private System.Windows.Forms.GroupBox grpConfig;
        private System.Windows.Forms.Label lblTileName;
        private System.Windows.Forms.TextBox _txtTileName;
        private System.Windows.Forms.Label lblSuffix;
        private System.Windows.Forms.TextBox _txtSuffix;
        private System.Windows.Forms.Label lblPackFile;
        private System.Windows.Forms.TextBox _txtPackFile;
        private System.Windows.Forms.Label lblTileBytes;
        private System.Windows.Forms.TextBox _txtTileBytes;
        private System.Windows.Forms.Label lblMaxTiles;
        private System.Windows.Forms.ComboBox _cboMaxTiles;
        private System.Windows.Forms.TextBox _txtMaxTilesCustom;
        private System.Windows.Forms.Label lblFileType;
        private System.Windows.Forms.ComboBox _cboFileType;
        private System.Windows.Forms.Label lblFileTypeHint;
        private System.Windows.Forms.Button _btnAdd;
        private System.Windows.Forms.Button _btnRemove;

        // 프로파일 리스트
        private System.Windows.Forms.ListBox _listProfiles;

        // Build All
        private System.Windows.Forms.Button _btnBuildAll;

        // 로그
        private System.Windows.Forms.TextBox _txtLog;

        // 프로그레스
        private System.Windows.Forms.ProgressBar _progressBar;
        private System.Windows.Forms.Label _lblProgress;

        // .pack 파일 목록
        private System.Windows.Forms.Label lblSeparator;
        private System.Windows.Forms.Label lblPackListHeader;
        private System.Windows.Forms.ListBox _listPackFiles;

        // 언팩 그룹
        private System.Windows.Forms.GroupBox grpUnpack;
        private System.Windows.Forms.Label lblUnpackFile;
        private System.Windows.Forms.TextBox _txtUnpackFile;
        private System.Windows.Forms.Button _btnBrowseUnpackFile;
        private System.Windows.Forms.Button btnFromList;
        private System.Windows.Forms.Label lblUnpackOutput;
        private System.Windows.Forms.TextBox _txtUnpackOutputFolder;
        private System.Windows.Forms.Button _btnBrowseUnpackOutput;
        private System.Windows.Forms.Button _btnUnpack;

        /// <summary>
        /// Clean up any resources being used.
        /// </summary>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
                components.Dispose();
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        /// <summary>
        /// Required method for Designer support - do not modify
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            this.grpFolder = new System.Windows.Forms.GroupBox();
            this.lblInputFolder = new System.Windows.Forms.Label();
            this._txtInputFolder = new System.Windows.Forms.TextBox();
            this._btnBrowseInput = new System.Windows.Forms.Button();
            this.lblOutputFolder = new System.Windows.Forms.Label();
            this._txtOutputFolder = new System.Windows.Forms.TextBox();
            this._btnBrowseOutput = new System.Windows.Forms.Button();
            this.grpConfig = new System.Windows.Forms.GroupBox();
            this.button12 = new System.Windows.Forms.Button();
            this.button11 = new System.Windows.Forms.Button();
            this.button10 = new System.Windows.Forms.Button();
            this.button9 = new System.Windows.Forms.Button();
            this.button8 = new System.Windows.Forms.Button();
            this.button7 = new System.Windows.Forms.Button();
            this.button6 = new System.Windows.Forms.Button();
            this.button5 = new System.Windows.Forms.Button();
            this.button4 = new System.Windows.Forms.Button();
            this.button3 = new System.Windows.Forms.Button();
            this.button2 = new System.Windows.Forms.Button();
            this.button1 = new System.Windows.Forms.Button();
            this.lblTileName = new System.Windows.Forms.Label();
            this._txtTileName = new System.Windows.Forms.TextBox();
            this.lblSuffix = new System.Windows.Forms.Label();
            this._txtSuffix = new System.Windows.Forms.TextBox();
            this.lblPackFile = new System.Windows.Forms.Label();
            this._txtPackFile = new System.Windows.Forms.TextBox();
            this.lblTileBytes = new System.Windows.Forms.Label();
            this._txtTileBytes = new System.Windows.Forms.TextBox();
            this.lblMaxTiles = new System.Windows.Forms.Label();
            this._cboMaxTiles = new System.Windows.Forms.ComboBox();
            this._txtMaxTilesCustom = new System.Windows.Forms.TextBox();
            this.lblFileType = new System.Windows.Forms.Label();
            this._cboFileType = new System.Windows.Forms.ComboBox();
            this.lblFileTypeHint = new System.Windows.Forms.Label();
            this._btnAdd = new System.Windows.Forms.Button();
            this._btnRemove = new System.Windows.Forms.Button();
            this._listProfiles = new System.Windows.Forms.ListBox();
            this._btnBuildAll = new System.Windows.Forms.Button();
            this._txtLog = new System.Windows.Forms.TextBox();
            this._progressBar = new System.Windows.Forms.ProgressBar();
            this._lblProgress = new System.Windows.Forms.Label();
            this.lblSeparator = new System.Windows.Forms.Label();
            this.lblPackListHeader = new System.Windows.Forms.Label();
            this._listPackFiles = new System.Windows.Forms.ListBox();
            this.grpUnpack = new System.Windows.Forms.GroupBox();
            this.lblUnpackFile = new System.Windows.Forms.Label();
            this._txtUnpackFile = new System.Windows.Forms.TextBox();
            this._btnBrowseUnpackFile = new System.Windows.Forms.Button();
            this.btnFromList = new System.Windows.Forms.Button();
            this.lblUnpackOutput = new System.Windows.Forms.Label();
            this._txtUnpackOutputFolder = new System.Windows.Forms.TextBox();
            this._btnBrowseUnpackOutput = new System.Windows.Forms.Button();
            this._btnUnpack = new System.Windows.Forms.Button();
            this._btnAllRemove = new System.Windows.Forms.Button();
            this.button13 = new System.Windows.Forms.Button();
            this.grpFolder.SuspendLayout();
            this.grpConfig.SuspendLayout();
            this.grpUnpack.SuspendLayout();
            this.SuspendLayout();
            // 
            // grpFolder
            // 
            this.grpFolder.Controls.Add(this.lblInputFolder);
            this.grpFolder.Controls.Add(this._txtInputFolder);
            this.grpFolder.Controls.Add(this._btnBrowseInput);
            this.grpFolder.Controls.Add(this.lblOutputFolder);
            this.grpFolder.Controls.Add(this._txtOutputFolder);
            this.grpFolder.Controls.Add(this._btnBrowseOutput);
            this.grpFolder.Location = new System.Drawing.Point(8, 12);
            this.grpFolder.Name = "grpFolder";
            this.grpFolder.Size = new System.Drawing.Size(806, 80);
            this.grpFolder.TabIndex = 0;
            this.grpFolder.TabStop = false;
            this.grpFolder.Text = "폴더";
            // 
            // lblInputFolder
            // 
            this.lblInputFolder.AutoSize = true;
            this.lblInputFolder.Location = new System.Drawing.Point(12, 21);
            this.lblInputFolder.Name = "lblInputFolder";
            this.lblInputFolder.Size = new System.Drawing.Size(57, 12);
            this.lblInputFolder.TabIndex = 0;
            this.lblInputFolder.Text = "입력 폴더";
            // 
            // _txtInputFolder
            // 
            this._txtInputFolder.Location = new System.Drawing.Point(90, 18);
            this._txtInputFolder.Name = "_txtInputFolder";
            this._txtInputFolder.Size = new System.Drawing.Size(620, 21);
            this._txtInputFolder.TabIndex = 1;
            // 
            // _btnBrowseInput
            // 
            this._btnBrowseInput.Location = new System.Drawing.Point(714, 17);
            this._btnBrowseInput.Name = "_btnBrowseInput";
            this._btnBrowseInput.Size = new System.Drawing.Size(92, 24);
            this._btnBrowseInput.TabIndex = 2;
            this._btnBrowseInput.Text = "...";
            this._btnBrowseInput.Click += new System.EventHandler(this.OnBrowseInput);
            // 
            // lblOutputFolder
            // 
            this.lblOutputFolder.AutoSize = true;
            this.lblOutputFolder.Location = new System.Drawing.Point(12, 51);
            this.lblOutputFolder.Name = "lblOutputFolder";
            this.lblOutputFolder.Size = new System.Drawing.Size(57, 12);
            this.lblOutputFolder.TabIndex = 3;
            this.lblOutputFolder.Text = "출력 폴더";
            // 
            // _txtOutputFolder
            // 
            this._txtOutputFolder.Location = new System.Drawing.Point(90, 48);
            this._txtOutputFolder.Name = "_txtOutputFolder";
            this._txtOutputFolder.Size = new System.Drawing.Size(620, 21);
            this._txtOutputFolder.TabIndex = 4;
            this._txtOutputFolder.TextChanged += new System.EventHandler(this.OnOutputFolderChanged);
            // 
            // _btnBrowseOutput
            // 
            this._btnBrowseOutput.Location = new System.Drawing.Point(714, 47);
            this._btnBrowseOutput.Name = "_btnBrowseOutput";
            this._btnBrowseOutput.Size = new System.Drawing.Size(92, 24);
            this._btnBrowseOutput.TabIndex = 5;
            this._btnBrowseOutput.Text = "...";
            this._btnBrowseOutput.Click += new System.EventHandler(this.OnBrowseOutput);
            // 
            // grpConfig
            // 
            this.grpConfig.Controls.Add(this.button13);
            this.grpConfig.Controls.Add(this.button12);
            this.grpConfig.Controls.Add(this.button11);
            this.grpConfig.Controls.Add(this.button10);
            this.grpConfig.Controls.Add(this.button9);
            this.grpConfig.Controls.Add(this.button8);
            this.grpConfig.Controls.Add(this.button7);
            this.grpConfig.Controls.Add(this.button6);
            this.grpConfig.Controls.Add(this.button5);
            this.grpConfig.Controls.Add(this.button4);
            this.grpConfig.Controls.Add(this.button3);
            this.grpConfig.Controls.Add(this.button2);
            this.grpConfig.Controls.Add(this.button1);
            this.grpConfig.Controls.Add(this.lblTileName);
            this.grpConfig.Controls.Add(this._txtTileName);
            this.grpConfig.Controls.Add(this.lblSuffix);
            this.grpConfig.Controls.Add(this._txtSuffix);
            this.grpConfig.Controls.Add(this.lblPackFile);
            this.grpConfig.Controls.Add(this._txtPackFile);
            this.grpConfig.Controls.Add(this.lblTileBytes);
            this.grpConfig.Controls.Add(this._txtTileBytes);
            this.grpConfig.Controls.Add(this.lblMaxTiles);
            this.grpConfig.Controls.Add(this._cboMaxTiles);
            this.grpConfig.Controls.Add(this._txtMaxTilesCustom);
            this.grpConfig.Controls.Add(this.lblFileType);
            this.grpConfig.Controls.Add(this._cboFileType);
            this.grpConfig.Controls.Add(this.lblFileTypeHint);
            this.grpConfig.Location = new System.Drawing.Point(8, 102);
            this.grpConfig.Name = "grpConfig";
            this.grpConfig.Size = new System.Drawing.Size(806, 306);
            this.grpConfig.TabIndex = 1;
            this.grpConfig.TabStop = false;
            this.grpConfig.Text = "팩 설정";
            // 
            // button12
            // 
            this.button12.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(192)))), ((int)(((byte)(64)))), ((int)(((byte)(0)))));
            this.button12.ForeColor = System.Drawing.Color.White;
            this.button12.Location = new System.Drawing.Point(300, 241);
            this.button12.Name = "button12";
            this.button12.Size = new System.Drawing.Size(137, 24);
            this.button12.TabIndex = 27;
            this.button12.Text = "Near_Feature(비동기)";
            this.button12.UseVisualStyleBackColor = false;
            this.button12.Click += new System.EventHandler(this.button12_Click);
            // 
            // button11
            // 
            this.button11.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(192)))), ((int)(((byte)(64)))), ((int)(((byte)(0)))));
            this.button11.ForeColor = System.Drawing.Color.White;
            this.button11.Location = new System.Drawing.Point(300, 210);
            this.button11.Name = "button11";
            this.button11.Size = new System.Drawing.Size(137, 24);
            this.button11.TabIndex = 26;
            this.button11.Text = "Near_Curv(비동기)";
            this.button11.UseVisualStyleBackColor = false;
            this.button11.Click += new System.EventHandler(this.button11_Click);
            // 
            // button10
            // 
            this.button10.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(192)))), ((int)(((byte)(64)))), ((int)(((byte)(0)))));
            this.button10.ForeColor = System.Drawing.Color.White;
            this.button10.Location = new System.Drawing.Point(300, 180);
            this.button10.Name = "button10";
            this.button10.Size = new System.Drawing.Size(137, 24);
            this.button10.TabIndex = 25;
            this.button10.Text = "Near_Norm(비동기)";
            this.button10.UseVisualStyleBackColor = false;
            this.button10.Click += new System.EventHandler(this.button10_Click);
            // 
            // button9
            // 
            this.button9.BackColor = System.Drawing.Color.Fuchsia;
            this.button9.ForeColor = System.Drawing.Color.White;
            this.button9.Location = new System.Drawing.Point(157, 210);
            this.button9.Name = "button9";
            this.button9.Size = new System.Drawing.Size(137, 24);
            this.button9.TabIndex = 24;
            this.button9.Text = "Mid_Feature(비동기)";
            this.button9.UseVisualStyleBackColor = false;
            this.button9.Click += new System.EventHandler(this.button9_Click);
            // 
            // button8
            // 
            this.button8.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(192)))), ((int)(((byte)(64)))), ((int)(((byte)(0)))));
            this.button8.ForeColor = System.Drawing.Color.White;
            this.button8.Location = new System.Drawing.Point(300, 271);
            this.button8.Name = "button8";
            this.button8.Size = new System.Drawing.Size(137, 24);
            this.button8.TabIndex = 23;
            this.button8.Text = "Near_Meta(동기)";
            this.button8.UseVisualStyleBackColor = false;
            this.button8.Click += new System.EventHandler(this.button8_Click);
            // 
            // button7
            // 
            this.button7.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(192)))), ((int)(((byte)(64)))), ((int)(((byte)(0)))));
            this.button7.ForeColor = System.Drawing.Color.White;
            this.button7.Location = new System.Drawing.Point(300, 150);
            this.button7.Name = "button7";
            this.button7.Size = new System.Drawing.Size(137, 24);
            this.button7.TabIndex = 22;
            this.button7.Text = "Near_Elev(비동기)";
            this.button7.UseVisualStyleBackColor = false;
            this.button7.Click += new System.EventHandler(this.button7_Click);
            // 
            // button6
            // 
            this.button6.BackColor = System.Drawing.Color.Fuchsia;
            this.button6.ForeColor = System.Drawing.Color.White;
            this.button6.Location = new System.Drawing.Point(14, 241);
            this.button6.Name = "button6";
            this.button6.Size = new System.Drawing.Size(137, 24);
            this.button6.TabIndex = 21;
            this.button6.Text = "Mid_Meta(동기)";
            this.button6.UseVisualStyleBackColor = false;
            this.button6.Click += new System.EventHandler(this.button6_Click);
            // 
            // button5
            // 
            this.button5.BackColor = System.Drawing.Color.Fuchsia;
            this.button5.ForeColor = System.Drawing.Color.White;
            this.button5.Location = new System.Drawing.Point(157, 180);
            this.button5.Name = "button5";
            this.button5.Size = new System.Drawing.Size(137, 24);
            this.button5.TabIndex = 20;
            this.button5.Text = "Mid_Norm(비동기)";
            this.button5.UseVisualStyleBackColor = false;
            this.button5.Click += new System.EventHandler(this.button5_Click);
            // 
            // button4
            // 
            this.button4.BackColor = System.Drawing.Color.Fuchsia;
            this.button4.ForeColor = System.Drawing.Color.White;
            this.button4.Location = new System.Drawing.Point(157, 150);
            this.button4.Name = "button4";
            this.button4.Size = new System.Drawing.Size(137, 24);
            this.button4.TabIndex = 19;
            this.button4.Text = "Mid_Elev(비동기)";
            this.button4.UseVisualStyleBackColor = false;
            this.button4.Click += new System.EventHandler(this.button4_Click);
            // 
            // button3
            // 
            this.button3.BackColor = System.Drawing.Color.Fuchsia;
            this.button3.ForeColor = System.Drawing.Color.White;
            this.button3.Location = new System.Drawing.Point(14, 210);
            this.button3.Name = "button3";
            this.button3.Size = new System.Drawing.Size(137, 24);
            this.button3.TabIndex = 18;
            this.button3.Text = "Mid_Curv_Low(동기)";
            this.button3.UseVisualStyleBackColor = false;
            this.button3.Click += new System.EventHandler(this.button3_Click);
            // 
            // button2
            // 
            this.button2.BackColor = System.Drawing.Color.Fuchsia;
            this.button2.ForeColor = System.Drawing.Color.White;
            this.button2.Location = new System.Drawing.Point(14, 180);
            this.button2.Name = "button2";
            this.button2.Size = new System.Drawing.Size(137, 24);
            this.button2.TabIndex = 17;
            this.button2.Text = "Mid_Norm_Low(동기)";
            this.button2.UseVisualStyleBackColor = false;
            this.button2.Click += new System.EventHandler(this.button2_Click);
            // 
            // button1
            // 
            this.button1.BackColor = System.Drawing.Color.Fuchsia;
            this.button1.ForeColor = System.Drawing.Color.White;
            this.button1.Location = new System.Drawing.Point(14, 150);
            this.button1.Name = "button1";
            this.button1.Size = new System.Drawing.Size(137, 24);
            this.button1.TabIndex = 16;
            this.button1.Text = "Mid_Elev_Low(동기)";
            this.button1.UseVisualStyleBackColor = false;
            this.button1.Click += new System.EventHandler(this.button1_Click);
            // 
            // lblTileName
            // 
            this.lblTileName.AutoSize = true;
            this.lblTileName.Location = new System.Drawing.Point(12, 21);
            this.lblTileName.Name = "lblTileName";
            this.lblTileName.Size = new System.Drawing.Size(60, 12);
            this.lblTileName.TabIndex = 0;
            this.lblTileName.Text = "TileName";
            // 
            // _txtTileName
            // 
            this._txtTileName.Location = new System.Drawing.Point(90, 18);
            this._txtTileName.Name = "_txtTileName";
            this._txtTileName.Size = new System.Drawing.Size(150, 21);
            this._txtTileName.TabIndex = 1;
            this._txtTileName.TextChanged += new System.EventHandler(this.OnTileNameChanged);
            // 
            // lblSuffix
            // 
            this.lblSuffix.AutoSize = true;
            this.lblSuffix.Location = new System.Drawing.Point(248, 21);
            this.lblSuffix.Name = "lblSuffix";
            this.lblSuffix.Size = new System.Drawing.Size(36, 12);
            this.lblSuffix.TabIndex = 2;
            this.lblSuffix.Text = "Suffix";
            // 
            // _txtSuffix
            // 
            this._txtSuffix.Location = new System.Drawing.Point(306, 18);
            this._txtSuffix.Name = "_txtSuffix";
            this._txtSuffix.Size = new System.Drawing.Size(150, 21);
            this._txtSuffix.TabIndex = 3;
            this._txtSuffix.TextChanged += new System.EventHandler(this.OnSuffixChanged);
            // 
            // lblPackFile
            // 
            this.lblPackFile.AutoSize = true;
            this.lblPackFile.Location = new System.Drawing.Point(12, 51);
            this.lblPackFile.Name = "lblPackFile";
            this.lblPackFile.Size = new System.Drawing.Size(53, 12);
            this.lblPackFile.TabIndex = 4;
            this.lblPackFile.Text = "PackFile";
            // 
            // _txtPackFile
            // 
            this._txtPackFile.Location = new System.Drawing.Point(90, 48);
            this._txtPackFile.Name = "_txtPackFile";
            this._txtPackFile.Size = new System.Drawing.Size(620, 21);
            this._txtPackFile.TabIndex = 5;
            // 
            // lblTileBytes
            // 
            this.lblTileBytes.AutoSize = true;
            this.lblTileBytes.Location = new System.Drawing.Point(12, 81);
            this.lblTileBytes.Name = "lblTileBytes";
            this.lblTileBytes.Size = new System.Drawing.Size(58, 12);
            this.lblTileBytes.TabIndex = 6;
            this.lblTileBytes.Text = "TileBytes";
            // 
            // _txtTileBytes
            // 
            this._txtTileBytes.Location = new System.Drawing.Point(90, 78);
            this._txtTileBytes.Name = "_txtTileBytes";
            this._txtTileBytes.Size = new System.Drawing.Size(150, 21);
            this._txtTileBytes.TabIndex = 7;
            this._txtTileBytes.Text = "50700";
            // 
            // lblMaxTiles
            // 
            this.lblMaxTiles.AutoSize = true;
            this.lblMaxTiles.Location = new System.Drawing.Point(248, 81);
            this.lblMaxTiles.Name = "lblMaxTiles";
            this.lblMaxTiles.Size = new System.Drawing.Size(58, 12);
            this.lblMaxTiles.TabIndex = 8;
            this.lblMaxTiles.Text = "MaxTiles";
            // 
            // _cboMaxTiles
            // 
            this._cboMaxTiles.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this._cboMaxTiles.Items.AddRange(new object[] {
            "256",
            "512",
            "1024",
            "10000",
            "기타"});
            this._cboMaxTiles.Location = new System.Drawing.Point(306, 78);
            this._cboMaxTiles.Name = "_cboMaxTiles";
            this._cboMaxTiles.Size = new System.Drawing.Size(150, 20);
            this._cboMaxTiles.TabIndex = 9;
            this._cboMaxTiles.SelectedIndexChanged += new System.EventHandler(this.OnMaxTilesChanged);
            // 
            // _txtMaxTilesCustom
            // 
            this._txtMaxTilesCustom.Location = new System.Drawing.Point(464, 78);
            this._txtMaxTilesCustom.Name = "_txtMaxTilesCustom";
            this._txtMaxTilesCustom.Size = new System.Drawing.Size(120, 21);
            this._txtMaxTilesCustom.TabIndex = 10;
            this._txtMaxTilesCustom.Visible = false;
            // 
            // lblFileType
            // 
            this.lblFileType.AutoSize = true;
            this.lblFileType.Location = new System.Drawing.Point(12, 111);
            this.lblFileType.Name = "lblFileType";
            this.lblFileType.Size = new System.Drawing.Size(54, 12);
            this.lblFileType.TabIndex = 11;
            this.lblFileType.Text = "FileType";
            // 
            // _cboFileType
            // 
            this._cboFileType.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this._cboFileType.Items.AddRange(new object[] {
            "Raw (.raw)",
            "MetaTxt (.txt)"});
            this._cboFileType.Location = new System.Drawing.Point(90, 108);
            this._cboFileType.Name = "_cboFileType";
            this._cboFileType.Size = new System.Drawing.Size(160, 20);
            this._cboFileType.TabIndex = 12;
            this._cboFileType.SelectedIndexChanged += new System.EventHandler(this.OnFileTypeChanged);
            // 
            // lblFileTypeHint
            // 
            this.lblFileTypeHint.Font = new System.Drawing.Font("Consolas", 7.5F);
            this.lblFileTypeHint.ForeColor = System.Drawing.Color.Gray;
            this.lblFileTypeHint.Location = new System.Drawing.Point(258, 111);
            this.lblFileTypeHint.Name = "lblFileTypeHint";
            this.lblFileTypeHint.Size = new System.Drawing.Size(490, 18);
            this.lblFileTypeHint.TabIndex = 13;
            this.lblFileTypeHint.Text = "MetaTxt → 13B : ver(1) + minHeight(4) + maxHeight(4) + heightOffset(4)";
            // 
            // _btnAdd
            // 
            this._btnAdd.Location = new System.Drawing.Point(186, 414);
            this._btnAdd.Name = "_btnAdd";
            this._btnAdd.Size = new System.Drawing.Size(110, 35);
            this._btnAdd.TabIndex = 14;
            this._btnAdd.Text = "Add";
            this._btnAdd.Click += new System.EventHandler(this.OnAddProfile);
            // 
            // _btnRemove
            // 
            this._btnRemove.Location = new System.Drawing.Point(337, 414);
            this._btnRemove.Name = "_btnRemove";
            this._btnRemove.Size = new System.Drawing.Size(110, 35);
            this._btnRemove.TabIndex = 15;
            this._btnRemove.Text = "Remove";
            this._btnRemove.Click += new System.EventHandler(this.OnRemoveProfile);
            // 
            // _listProfiles
            // 
            this._listProfiles.Font = new System.Drawing.Font("Consolas", 9F);
            this._listProfiles.ItemHeight = 14;
            this._listProfiles.Location = new System.Drawing.Point(12, 458);
            this._listProfiles.Name = "_listProfiles";
            this._listProfiles.Size = new System.Drawing.Size(806, 116);
            this._listProfiles.TabIndex = 2;
            this._listProfiles.SelectedIndexChanged += new System.EventHandler(this.OnProfileSelected);
            this._listProfiles.DoubleClick += new System.EventHandler(this.OnProfileDoubleClick);
            // 
            // _btnBuildAll
            // 
            this._btnBuildAll.BackColor = System.Drawing.Color.SteelBlue;
            this._btnBuildAll.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this._btnBuildAll.ForeColor = System.Drawing.Color.White;
            this._btnBuildAll.Location = new System.Drawing.Point(12, 589);
            this._btnBuildAll.Name = "_btnBuildAll";
            this._btnBuildAll.Size = new System.Drawing.Size(806, 28);
            this._btnBuildAll.TabIndex = 3;
            this._btnBuildAll.Text = "Build All";
            this._btnBuildAll.UseVisualStyleBackColor = false;
            this._btnBuildAll.Click += new System.EventHandler(this.OnBuildAll);
            // 
            // _txtLog
            // 
            this._txtLog.BackColor = System.Drawing.Color.Black;
            this._txtLog.Font = new System.Drawing.Font("Consolas", 8.5F);
            this._txtLog.ForeColor = System.Drawing.Color.LightGreen;
            this._txtLog.Location = new System.Drawing.Point(12, 625);
            this._txtLog.Multiline = true;
            this._txtLog.Name = "_txtLog";
            this._txtLog.ReadOnly = true;
            this._txtLog.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this._txtLog.Size = new System.Drawing.Size(806, 196);
            this._txtLog.TabIndex = 4;
            // 
            // _progressBar
            // 
            this._progressBar.Location = new System.Drawing.Point(12, 827);
            this._progressBar.Name = "_progressBar";
            this._progressBar.Size = new System.Drawing.Size(686, 20);
            this._progressBar.TabIndex = 5;
            // 
            // _lblProgress
            // 
            this._lblProgress.Location = new System.Drawing.Point(703, 435);
            this._lblProgress.Name = "_lblProgress";
            this._lblProgress.Size = new System.Drawing.Size(112, 20);
            this._lblProgress.TabIndex = 6;
            this._lblProgress.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            // 
            // lblSeparator
            // 
            this.lblSeparator.BorderStyle = System.Windows.Forms.BorderStyle.Fixed3D;
            this.lblSeparator.Location = new System.Drawing.Point(12, 855);
            this.lblSeparator.Name = "lblSeparator";
            this.lblSeparator.Size = new System.Drawing.Size(806, 1);
            this.lblSeparator.TabIndex = 7;
            // 
            // lblPackListHeader
            // 
            this.lblPackListHeader.AutoSize = true;
            this.lblPackListHeader.Font = new System.Drawing.Font("Consolas", 8F);
            this.lblPackListHeader.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(130)))), ((int)(((byte)(150)))), ((int)(((byte)(180)))));
            this.lblPackListHeader.Location = new System.Drawing.Point(9, 467);
            this.lblPackListHeader.Name = "lblPackListHeader";
            this.lblPackListHeader.Size = new System.Drawing.Size(268, 13);
            this.lblPackListHeader.TabIndex = 8;
            this.lblPackListHeader.Text = "출력 폴더의 .pack 파일  (더블클릭 → 정보 보기)";
            // 
            // _listPackFiles
            // 
            this._listPackFiles.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(24)))), ((int)(((byte)(24)))), ((int)(((byte)(24)))));
            this._listPackFiles.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this._listPackFiles.Font = new System.Drawing.Font("Consolas", 9F);
            this._listPackFiles.ForeColor = System.Drawing.Color.FromArgb(((int)(((byte)(200)))), ((int)(((byte)(220)))), ((int)(((byte)(200)))));
            this._listPackFiles.ItemHeight = 14;
            this._listPackFiles.Location = new System.Drawing.Point(820, 17);
            this._listPackFiles.Name = "_listPackFiles";
            this._listPackFiles.Size = new System.Drawing.Size(735, 268);
            this._listPackFiles.TabIndex = 9;
            this._listPackFiles.SelectedIndexChanged += new System.EventHandler(this.OnPackFileSelected);
            this._listPackFiles.DoubleClick += new System.EventHandler(this.OnPackFileDoubleClick);
            // 
            // grpUnpack
            // 
            this.grpUnpack.Controls.Add(this.lblUnpackFile);
            this.grpUnpack.Controls.Add(this._txtUnpackFile);
            this.grpUnpack.Controls.Add(this._btnBrowseUnpackFile);
            this.grpUnpack.Controls.Add(this.btnFromList);
            this.grpUnpack.Controls.Add(this.lblUnpackOutput);
            this.grpUnpack.Controls.Add(this._txtUnpackOutputFolder);
            this.grpUnpack.Controls.Add(this._btnBrowseUnpackOutput);
            this.grpUnpack.Controls.Add(this._btnUnpack);
            this.grpUnpack.Location = new System.Drawing.Point(820, 298);
            this.grpUnpack.Name = "grpUnpack";
            this.grpUnpack.Size = new System.Drawing.Size(735, 110);
            this.grpUnpack.TabIndex = 10;
            this.grpUnpack.TabStop = false;
            this.grpUnpack.Text = "언팩";
            // 
            // lblUnpackFile
            // 
            this.lblUnpackFile.AutoSize = true;
            this.lblUnpackFile.Location = new System.Drawing.Point(12, 21);
            this.lblUnpackFile.Name = "lblUnpackFile";
            this.lblUnpackFile.Size = new System.Drawing.Size(61, 12);
            this.lblUnpackFile.TabIndex = 0;
            this.lblUnpackFile.Text = "Pack 파일";
            // 
            // _txtUnpackFile
            // 
            this._txtUnpackFile.Location = new System.Drawing.Point(90, 18);
            this._txtUnpackFile.Name = "_txtUnpackFile";
            this._txtUnpackFile.Size = new System.Drawing.Size(489, 21);
            this._txtUnpackFile.TabIndex = 1;
            // 
            // _btnBrowseUnpackFile
            // 
            this._btnBrowseUnpackFile.Location = new System.Drawing.Point(645, 17);
            this._btnBrowseUnpackFile.Name = "_btnBrowseUnpackFile";
            this._btnBrowseUnpackFile.Size = new System.Drawing.Size(65, 24);
            this._btnBrowseUnpackFile.TabIndex = 2;
            this._btnBrowseUnpackFile.Text = "...";
            this._btnBrowseUnpackFile.Click += new System.EventHandler(this.OnBrowseUnpackFile);
            // 
            // btnFromList
            // 
            this.btnFromList.Location = new System.Drawing.Point(580, 17);
            this.btnFromList.Name = "btnFromList";
            this.btnFromList.Size = new System.Drawing.Size(64, 24);
            this.btnFromList.TabIndex = 3;
            this.btnFromList.Text = "목록에서";
            this.btnFromList.Click += new System.EventHandler(this.OnBtnFromListClick);
            // 
            // lblUnpackOutput
            // 
            this.lblUnpackOutput.AutoSize = true;
            this.lblUnpackOutput.Location = new System.Drawing.Point(12, 51);
            this.lblUnpackOutput.Name = "lblUnpackOutput";
            this.lblUnpackOutput.Size = new System.Drawing.Size(57, 12);
            this.lblUnpackOutput.TabIndex = 4;
            this.lblUnpackOutput.Text = "출력 폴더";
            // 
            // _txtUnpackOutputFolder
            // 
            this._txtUnpackOutputFolder.Location = new System.Drawing.Point(90, 48);
            this._txtUnpackOutputFolder.Name = "_txtUnpackOutputFolder";
            this._txtUnpackOutputFolder.Size = new System.Drawing.Size(554, 21);
            this._txtUnpackOutputFolder.TabIndex = 5;
            // 
            // _btnBrowseUnpackOutput
            // 
            this._btnBrowseUnpackOutput.Location = new System.Drawing.Point(645, 48);
            this._btnBrowseUnpackOutput.Name = "_btnBrowseUnpackOutput";
            this._btnBrowseUnpackOutput.Size = new System.Drawing.Size(65, 24);
            this._btnBrowseUnpackOutput.TabIndex = 6;
            this._btnBrowseUnpackOutput.Text = "...";
            this._btnBrowseUnpackOutput.Click += new System.EventHandler(this.OnBrowseUnpackOutput);
            // 
            // _btnUnpack
            // 
            this._btnUnpack.BackColor = System.Drawing.Color.DarkSlateBlue;
            this._btnUnpack.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this._btnUnpack.ForeColor = System.Drawing.Color.White;
            this._btnUnpack.Location = new System.Drawing.Point(90, 82);
            this._btnUnpack.Name = "_btnUnpack";
            this._btnUnpack.Size = new System.Drawing.Size(100, 24);
            this._btnUnpack.TabIndex = 7;
            this._btnUnpack.Text = "Unpack";
            this._btnUnpack.UseVisualStyleBackColor = false;
            this._btnUnpack.Click += new System.EventHandler(this.OnUnpack);
            // 
            // _btnAllRemove
            // 
            this._btnAllRemove.Location = new System.Drawing.Point(476, 414);
            this._btnAllRemove.Name = "_btnAllRemove";
            this._btnAllRemove.Size = new System.Drawing.Size(110, 35);
            this._btnAllRemove.TabIndex = 16;
            this._btnAllRemove.Text = "모두 지우기";
            this._btnAllRemove.Click += new System.EventHandler(this._btnAllRemove_Click);
            // 
            // button13
            // 
            this.button13.BackColor = System.Drawing.Color.DarkSlateBlue;
            this.button13.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            this.button13.ForeColor = System.Drawing.Color.White;
            this.button13.Location = new System.Drawing.Point(443, 150);
            this.button13.Name = "button13";
            this.button13.Size = new System.Drawing.Size(141, 24);
            this.button13.TabIndex = 8;
            this.button13.Text = "ｓ";
            this.button13.UseVisualStyleBackColor = false;
            this.button13.Click += new System.EventHandler(this.button13_Click);
            // 
            // FormTilePack
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 12F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(1567, 868);
            this.Controls.Add(this._btnAllRemove);
            this.Controls.Add(this.grpFolder);
            this.Controls.Add(this.grpConfig);
            this.Controls.Add(this._listProfiles);
            this.Controls.Add(this._btnBuildAll);
            this.Controls.Add(this._txtLog);
            this.Controls.Add(this._progressBar);
            this.Controls.Add(this._lblProgress);
            this.Controls.Add(this.lblSeparator);
            this.Controls.Add(this.lblPackListHeader);
            this.Controls.Add(this._listPackFiles);
            this.Controls.Add(this.grpUnpack);
            this.Controls.Add(this._btnAdd);
            this.Controls.Add(this._btnRemove);
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.Name = "FormTilePack";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
            this.Text = "Tile Pack Builder";
            this.Load += new System.EventHandler(this.FormTilePack_Load);
            this.grpFolder.ResumeLayout(false);
            this.grpFolder.PerformLayout();
            this.grpConfig.ResumeLayout(false);
            this.grpConfig.PerformLayout();
            this.grpUnpack.ResumeLayout(false);
            this.grpUnpack.PerformLayout();
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        private System.Windows.Forms.Button button1;
        private System.Windows.Forms.Button button2;
        private System.Windows.Forms.Button button3;
        private System.Windows.Forms.Button button4;
        private System.Windows.Forms.Button button5;
        private System.Windows.Forms.Button button6;
        private System.Windows.Forms.Button button8;
        private System.Windows.Forms.Button button7;
        private System.Windows.Forms.Button button9;
        private System.Windows.Forms.Button button10;
        private System.Windows.Forms.Button button11;
        private System.Windows.Forms.Button button12;
        private System.Windows.Forms.Button _btnAllRemove;
        private System.Windows.Forms.Button button13;
    }
}