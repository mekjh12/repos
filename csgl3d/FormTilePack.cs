using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Terrain.Packer;
using Terrain.Streamer;

namespace csgl3d
{
    public partial class FormTilePack : Form
    {
        // ── 팩 프로파일 ──────────────────────────────────────────────
        private class PackProfile
        {
            public string TileName { get; set; }
            public string Suffix { get; set; }
            public string PackFile { get; set; }
            public int TileBytes { get; set; }
            public int MaxTiles { get; set; }

            public PackProfile()
            {
                TileName = "";
                Suffix = "";
                PackFile = "";
                TileBytes = 50700;
                MaxTiles = TilePackHeader.DEFAULT_MAX_TILES;
            }

            public override string ToString()
            {
                string label = string.IsNullOrWhiteSpace(Suffix)
                    ? TileName
                    : TileName + " / " + Suffix;
                return label + "  →  " + PackFile;
            }
        }

        // ── 설정 파일 ────────────────────────────────────────────────
        private static readonly string CfgPath = Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "TilePackBuilder.cfg");

        // ── 컨트롤 ───────────────────────────────────────────────────
        private TextBox _txtInputFolder;
        private TextBox _txtOutputFolder;
        private TextBox _txtTileName;
        private TextBox _txtSuffix;
        private TextBox _txtPackFile;
        private TextBox _txtTileBytes;
        private TextBox _txtMaxTiles;
        private Button _btnBrowseInput;
        private Button _btnBrowseOutput;
        private Button _btnAdd;
        private Button _btnRemove;
        private ListBox _listProfiles;
        private Button _btnBuildAll;
        private TextBox _txtLog;
        private ProgressBar _progressBar;
        private Label _lblProgress;
        private ListBox _listPackFiles;

        public FormTilePack()
        {
            Text = "Tile Pack Builder";
            Size = new Size(560, 840);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;

            BuildUI();
            LoadSettings();
            this.Load += delegate (object ls, EventArgs le) { RefreshPackFileList(); };
        }

        // ── 설정 저장/불러오기 ────────────────────────────────────────
        private void LoadSettings()
        {
            if (!File.Exists(CfgPath)) return;
            try
            {
                var lines = File.ReadAllLines(CfgPath);
                foreach (var line in lines)
                {
                    int eq = line.IndexOf('=');
                    if (eq < 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();
                    if (key == "InputFolder") _txtInputFolder.Text = val;
                    if (key == "OutputFolder") _txtOutputFolder.Text = val;
                }
            }
            catch { }
        }

        private void SaveSettings()
        {
            try
            {
                File.WriteAllLines(CfgPath, new[]
                {
                    "InputFolder="  + _txtInputFolder.Text.Trim(),
                    "OutputFolder=" + _txtOutputFolder.Text.Trim(),
                });
            }
            catch { }
        }

        // ── UI 생성 ──────────────────────────────────────────────────
        private void BuildUI()
        {
            int lx = 12, rx = 90, w = 350, bw = 70, row = 30;
            int y = 12;

            // ── 입력/출력 폴더 ────────────────────────────────────────
            var grpFolder = new GroupBox { Text = "폴더", Left = 8, Top = y, Width = 526, Height = 80 };
            Controls.Add(grpFolder);

            int gy = 18;
            grpFolder.Controls.Add(MakeLabel("입력 폴더", lx, gy));
            _txtInputFolder = MakeTextBox(rx, gy, w); grpFolder.Controls.Add(_txtInputFolder);
            _btnBrowseInput = MakeButton("...", rx + w + 4, gy, bw); grpFolder.Controls.Add(_btnBrowseInput);
            _btnBrowseInput.Click += OnBrowseInput;

            gy += row;
            grpFolder.Controls.Add(MakeLabel("출력 폴더", lx, gy));
            _txtOutputFolder = MakeTextBox(rx, gy, w); grpFolder.Controls.Add(_txtOutputFolder);
            _btnBrowseOutput = MakeButton("...", rx + w + 4, gy, bw); grpFolder.Controls.Add(_btnBrowseOutput);
            _btnBrowseOutput.Click += OnBrowseOutput;

            y += 90;

            // ── 팩 설정 ───────────────────────────────────────────────
            var grpConfig = new GroupBox { Text = "팩 설정", Left = 8, Top = y, Width = 526, Height = 140 };
            Controls.Add(grpConfig);

            gy = 18;
            grpConfig.Controls.Add(MakeLabel("TileName", lx, gy));
            _txtTileName = MakeTextBox(rx, gy, 100); grpConfig.Controls.Add(_txtTileName);
            grpConfig.Controls.Add(MakeLabel("Suffix", rx + 108, gy));
            _txtSuffix = MakeTextBox(rx + 160, gy, 100); grpConfig.Controls.Add(_txtSuffix);
            _txtTileName.TextChanged += OnTileNameChanged;
            _txtSuffix.TextChanged += OnSuffixChanged;

            gy += row;
            grpConfig.Controls.Add(MakeLabel("PackFile", lx, gy));
            _txtPackFile = MakeTextBox(rx, gy, w); grpConfig.Controls.Add(_txtPackFile);

            gy += row;
            grpConfig.Controls.Add(MakeLabel("TileBytes", lx, gy));
            _txtTileBytes = MakeTextBox(rx, gy, 100); _txtTileBytes.Text = "50700"; grpConfig.Controls.Add(_txtTileBytes);
            grpConfig.Controls.Add(MakeLabel("MaxTiles", rx + 108, gy));
            _txtMaxTiles = MakeTextBox(rx + 160, gy, 100); _txtMaxTiles.Text = "1024"; grpConfig.Controls.Add(_txtMaxTiles);

            gy += row + 4;
            _btnAdd = MakeButton("Add", rx, gy, 80); grpConfig.Controls.Add(_btnAdd);
            _btnRemove = MakeButton("Remove", rx + 88, gy, 80); grpConfig.Controls.Add(_btnRemove);
            _btnAdd.Click += OnAddProfile;
            _btnRemove.Click += OnRemoveProfile;

            y += 150;

            // ── 프로파일 리스트 ───────────────────────────────────────
            _listProfiles = new ListBox
            {
                Left = 8,
                Top = y,
                Width = 526,
                Height = 100,
                Font = new Font("Consolas", 9f),
            };
            _listProfiles.SelectedIndexChanged += OnProfileSelected;
            _listProfiles.DoubleClick += OnProfileDoubleClick;
            Controls.Add(_listProfiles);

            y += 108;

            // ── Build All ─────────────────────────────────────────────
            _btnBuildAll = new Button
            {
                Text = "Build All",
                Left = 8,
                Top = y,
                Width = 526,
                Height = 28,
                BackColor = Color.SteelBlue,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
            };
            _btnBuildAll.Click += OnBuildAll;
            Controls.Add(_btnBuildAll);

            y += 36;

            // ── 로그 ─────────────────────────────────────────────────
            _txtLog = new TextBox
            {
                Left = 8,
                Top = y,
                Width = 526,
                Height = 100,
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                ReadOnly = true,
                BackColor = Color.Black,
                ForeColor = Color.LightGreen,
                Font = new Font("Consolas", 8.5f),
            };
            Controls.Add(_txtLog);

            y += 108;

            // ── 프로그레스 ────────────────────────────────────────────
            _progressBar = new ProgressBar { Left = 8, Top = y, Width = 430, Height = 20 };
            Controls.Add(_progressBar);

            _lblProgress = new Label
            {
                Left = 446,
                Top = y,
                Width = 88,
                Height = 20,
                Text = "",
                TextAlign = ContentAlignment.MiddleLeft,
            };
            Controls.Add(_lblProgress);

            y += 28;

            // ── 출력 폴더 Pack 파일 목록 ──────────────────────────────
            var sep = new Label
            {
                Left = 8,
                Top = y,
                Width = 526,
                Height = 1,
                BorderStyle = BorderStyle.Fixed3D,
            };
            Controls.Add(sep);

            y += 4;

            var lblPackList = new Label
            {
                Left = 8,
                Top = y,
                AutoSize = true,
                Text = "출력 폴더의 .pack 파일  (더블클릭 → 정보 보기)",
                ForeColor = Color.FromArgb(130, 150, 180),
                Font = new Font("Consolas", 8f),
            };
            Controls.Add(lblPackList);

            y += 18;

            _listPackFiles = new ListBox
            {
                Left = 8,
                Top = y,
                Width = 526,
                Height = 190,
                Font = new Font("Consolas", 9f),
                BackColor = Color.FromArgb(24, 24, 24),
                ForeColor = Color.FromArgb(200, 220, 200),
                BorderStyle = BorderStyle.FixedSingle,
            };
            _listPackFiles.DoubleClick += OnPackFileDoubleClick;
            Controls.Add(_listPackFiles);

            // 출력 폴더 변경 시 목록 새로고침
            _txtOutputFolder.TextChanged += OnOutputFolderChanged;

            Size = new Size(Size.Width, y + 230);
        }

        // ── 이벤트 ───────────────────────────────────────────────────

        private void OnBrowseInput(object s, EventArgs e) { BrowseFolder(_txtInputFolder); }
        private void OnBrowseOutput(object s, EventArgs e) { BrowseFolder(_txtOutputFolder); }

        private void OnOutputFolderChanged(object s, EventArgs e)
        {
            RefreshPackFileList();
        }

        private void RefreshPackFileList()
        {
            _listPackFiles.Items.Clear();
            string folder = _txtOutputFolder.Text.Trim();
            if (!Directory.Exists(folder)) return;
            var files = Directory.GetFiles(folder, "*.pack");
            Array.Sort(files);
            foreach (string f in files)
                _listPackFiles.Items.Add(Path.GetFileName(f));
        }

        private void OnPackFileDoubleClick(object s, EventArgs e)
        {
            string name = _listPackFiles.SelectedItem as string;
            if (name == null) return;
            string folder = _txtOutputFolder.Text.Trim();
            string packPath = Path.Combine(folder, name);
            using (var form = new FormPackInfo(packPath))
                form.ShowDialog(this);
        }

        private void OnTileNameChanged(object s, EventArgs e) { AutoFillPackFile(); }
        private void OnSuffixChanged(object s, EventArgs e) { AutoFillPackFile(); }

        private void AutoFillPackFile()
        {
            _txtPackFile.Text = TilePackWriter.MakeDefaultPackName(
                _txtTileName.Text.Trim(), _txtSuffix.Text.Trim());
        }

        private void OnAddProfile(object s, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_txtTileName.Text)) { Warn("TileName 을 입력하세요."); return; }
            if (string.IsNullOrWhiteSpace(_txtPackFile.Text)) { Warn("PackFile 을 입력하세요."); return; }
            int tb, mt;
            if (!int.TryParse(_txtTileBytes.Text, out tb)) { Warn("TileBytes 가 유효하지 않습니다."); return; }
            if (!int.TryParse(_txtMaxTiles.Text, out mt)) { Warn("MaxTiles 가 유효하지 않습니다."); return; }

            var p = new PackProfile
            {
                TileName = _txtTileName.Text.Trim(),
                Suffix = _txtSuffix.Text.Trim(),
                PackFile = _txtPackFile.Text.Trim(),
                TileBytes = tb,
                MaxTiles = mt,
            };
            _listProfiles.Items.Add(p);
        }

        private void OnRemoveProfile(object s, EventArgs e)
        {
            if (_listProfiles.SelectedIndex >= 0)
                _listProfiles.Items.RemoveAt(_listProfiles.SelectedIndex);
        }

        private void OnProfileDoubleClick(object s, EventArgs e)
        {
            var p = _listProfiles.SelectedItem as PackProfile;
            if (p == null) return;

            string outputFolder = _txtOutputFolder.Text.Trim();
            string packPath = Path.Combine(outputFolder, p.PackFile);

            using (var form = new FormPackInfo(packPath))
                form.ShowDialog(this);
        }

        private void OnProfileSelected(object s, EventArgs e)
        {
            var p = _listProfiles.SelectedItem as PackProfile;
            if (p == null) return;
            _txtTileName.Text = p.TileName;
            _txtSuffix.Text = p.Suffix;
            _txtPackFile.Text = p.PackFile;
            _txtTileBytes.Text = p.TileBytes.ToString();
            _txtMaxTiles.Text = p.MaxTiles.ToString();
        }

        private async void OnBuildAll(object s, EventArgs e)
        {
            if (_listProfiles.Items.Count == 0) { Warn("프로파일을 추가하세요."); return; }

            string inputFolder = _txtInputFolder.Text.Trim();
            string outputFolder = _txtOutputFolder.Text.Trim();

            if (!Directory.Exists(inputFolder)) { Warn("입력 폴더가 존재하지 않습니다."); return; }
            if (string.IsNullOrWhiteSpace(outputFolder)) { Warn("출력 폴더를 입력하세요."); return; }

            // 빌드 예정 파일 목록 확인
            var profiles = new List<PackProfile>();
            foreach (var item in _listProfiles.Items)
            {
                var pp = item as PackProfile;
                if (pp != null) profiles.Add(pp);
            }

            var sb = new StringBuilder();
            sb.AppendLine(string.Format("총 {0}개 팩 파일을 빌드합니다.", profiles.Count));
            sb.AppendLine();
            int previewCount = Math.Min(profiles.Count, 8);
            for (int i = 0; i < previewCount; i++)
            {
                var pp = profiles[i];
                // 합쳐질 raw 파일 수 계산
                string patStr = string.IsNullOrWhiteSpace(pp.Suffix)
                    ? string.Format(@"^{0}_(-?\d+)_(-?\d+)\.raw$", Regex.Escape(pp.TileName))
                    : string.Format(@"^{0}_(-?\d+)_(-?\d+)_{1}\.raw$",
                        Regex.Escape(pp.TileName), Regex.Escape(pp.Suffix));
                var rx = new Regex(patStr, RegexOptions.IgnoreCase);
                int rawCount = 0;
                if (Directory.Exists(inputFolder))
                {
                    foreach (string f in Directory.GetFiles(inputFolder, "*.raw"))
                        if (rx.IsMatch(Path.GetFileName(f))) rawCount++;
                }
                string outPath = Path.Combine(outputFolder, pp.PackFile);
                sb.AppendLine(string.Format("  [{0}] {1}  ({2}개 raw → {3})",
                    i + 1, pp.PackFile, rawCount, outPath));
            }
            if (profiles.Count > previewCount)
                sb.AppendLine(string.Format("  ... 외 {0}개", profiles.Count - previewCount));
            sb.AppendLine();
            sb.Append("계속 진행하시겠습니까?");

            if (MessageBox.Show(sb.ToString(), "Build All 확인",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            SaveSettings();
            SetBusy(true);
            ClearLog();

            try
            {

                await Task.Run(() =>
                {
                    for (int pi = 0; pi < profiles.Count; pi++)
                    {
                        var p = profiles[pi];
                        string outPath = Path.Combine(outputFolder, p.PackFile);

                        int capturedPi = pi;
                        AppendLog(string.Format("[{0}/{1}] {2}", pi + 1, profiles.Count, p));

                        var writer = new TilePackWriter(
                            inputFolder, outPath,
                            p.TileName, p.Suffix,
                            p.TileBytes, p.MaxTiles);

                        writer.OnLog += delegate (string msg) { AppendLog("  " + msg); };
                        writer.OnProgress += delegate (int cur, int total)
                        {
                            int pct = (int)((capturedPi * 100 + cur * 100.0 / total) / profiles.Count);
                            SetProgress(pct, cur, total);
                        };

                        writer.Build();
                    }
                });

                SetProgress(100, 0, 0);
                AppendLog("=== 전체 빌드 완료 ===");
                Invoke(new Action(() => RefreshPackFileList()));
            }
            catch (Exception ex)
            {
                AppendLog("[오류] " + ex.Message);
            }
            finally
            {
                SetBusy(false);
            }
        }

        // ── 헬퍼 ─────────────────────────────────────────────────────

        private void BrowseFolder(TextBox target)
        {
            using (var dlg = new FolderBrowserDialog())
            {
                if (!string.IsNullOrWhiteSpace(target.Text) && Directory.Exists(target.Text))
                    dlg.SelectedPath = target.Text;
                if (dlg.ShowDialog() == DialogResult.OK)
                    target.Text = dlg.SelectedPath;
            }
        }

        private void SetBusy(bool busy)
        {
            Invoke(new Action(() =>
            {
                _btnBuildAll.Enabled = !busy;
                _btnAdd.Enabled = !busy;
                _btnRemove.Enabled = !busy;
            }));
        }

        private void AppendLog(string msg)
        {
            Invoke(new Action(() =>
            {
                _txtLog.AppendText(msg + Environment.NewLine);
                _txtLog.ScrollToCaret();
            }));
        }

        private void ClearLog()
        {
            Invoke(new Action(() => _txtLog.Clear()));
        }

        private void SetProgress(int pct, int cur, int total)
        {
            Invoke(new Action(() =>
            {
                _progressBar.Value = Math.Max(0, Math.Min(100, pct));
                _lblProgress.Text = total > 0
                    ? cur + "/" + total
                    : pct + "%";
            }));
        }

        private void Warn(string msg)
        {
            MessageBox.Show(msg, "알림", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        // ── UI 팩토리 ─────────────────────────────────────────────────
        private static Label MakeLabel(string text, int x, int y)
        {
            return new Label { Text = text, Left = x, Top = y + 3, AutoSize = true };
        }

        private static TextBox MakeTextBox(int x, int y, int width)
        {
            return new TextBox { Left = x, Top = y, Width = width };
        }

        private static Button MakeButton(string text, int x, int y, int width)
        {
            return new Button { Text = text, Left = x, Top = y, Width = width, Height = 24 };
        }

        private void FormTilePack_Load(object sender, EventArgs e)
        {

        }
    }
}