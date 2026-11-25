using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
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
        // ── 파일 형식 ─────────────────────────────────────────────────
        //   Raw     : 고정 길이 raw → v1 팩
        //   MetaTxt : _meta.txt → 13바이트 → v1 팩
        //   RawVar  : 가변 길이 raw → v2 팩 (TileBytes 무시, 최대 크기 자동)
        private enum TileFileType { Raw, MetaTxt, RawVar }
        private const string FILE_TYPE_RAWVAR_LABEL = "RawVar (가변 길이)";

        // ── 메타 데이터 구조 (13바이트) ───────────────────────────────
        //   [0]      version      : uint8
        //   [1..4]   minHeight    : float (LE)
        //   [5..8]   maxHeight    : float (LE)
        //   [9..12]  heightOffset : float (LE)
        private const int META_TILE_BYTES = 13;

        private struct MetaData
        {
            public int Version;
            public float MinHeight;
            public float MaxHeight;
            public float HeightOffset;
        }

        // ── MaxTiles 프리셋 ───────────────────────────────────────────
        private static readonly int[] MaxTilePresets = { 256, 512, 1024, 10000 };

        // ── 팩 프로파일 ──────────────────────────────────────────────
        private class PackProfile
        {
            public string TileName { get; set; }
            public string Suffix { get; set; }
            public string PackFile { get; set; }
            public int TileBytes { get; set; }
            public int MaxTiles { get; set; }
            public TileFileType FileType { get; set; }

            public PackProfile()
            {
                TileName = "";
                Suffix = "";
                PackFile = "";
                TileBytes = 50700;
                MaxTiles = TilePackHeader.DEFAULT_MAX_TILES;
                FileType = TileFileType.Raw;
            }

            public override string ToString()
            {
                string label = string.IsNullOrWhiteSpace(Suffix)
                    ? TileName
                    : TileName + " / " + Suffix;
                string tag = FileType == TileFileType.MetaTxt ? "[meta] "
                           : FileType == TileFileType.RawVar ? "[var] "
                           : "";
                return tag + label + "  →  " + PackFile;
            }
        }

        // ── 설정 파일 ────────────────────────────────────────────────
        private static readonly string CfgPath = Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "TilePackBuilder.cfg");

        public FormTilePack()
        {
            InitializeComponent();
            EnsureFileTypeItems();
            LoadSettings();
            this.Load += delegate (object ls, EventArgs le) { RefreshPackFileList(); };
        }

        /// <summary>
        /// 디자이너 콤보에 Raw / MetaTxt 만 있으면 RawVar 항목을 덧붙인다.
        /// (콤보 인덱스 = TileFileType 값)
        /// </summary>
        private void EnsureFileTypeItems()
        {
            if (_cboFileType.Items.Count == 0) _cboFileType.Items.Add("Raw");
            if (_cboFileType.Items.Count == 1) _cboFileType.Items.Add("MetaTxt");
            if (_cboFileType.Items.Count == 2) _cboFileType.Items.Add(FILE_TYPE_RAWVAR_LABEL);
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

        // ── 이벤트 ───────────────────────────────────────────────────

        private void OnBrowseInput(object s, EventArgs e) { BrowseFolder(_txtInputFolder); }
        private void OnBrowseOutput(object s, EventArgs e) { BrowseFolder(_txtOutputFolder); }

        private void OnBtnFromListClick(object s, EventArgs e)
        {
            string name = _listPackFiles.SelectedItem as string;
            if (name == null) { Warn("목록에서 .pack 파일을 선택하세요."); return; }
            _txtUnpackFile.Text = Path.Combine(_txtOutputFolder.Text.Trim(), name);
        }

        private void OnOutputFolderChanged(object s, EventArgs e) { RefreshPackFileList(); }

        private void OnMaxTilesChanged(object s, EventArgs e)
        {
            bool isCustom = _cboMaxTiles.SelectedItem as string == "기타";
            _txtMaxTilesCustom.Visible = isCustom;
            if (isCustom) _txtMaxTilesCustom.Focus();
        }

        private void OnPackFileSelected(object s, EventArgs e)
        {
            string name = _listPackFiles.SelectedItem as string;
            if (name == null) return;

            // 파일 크기 정보 제거
            name = name.Split('(')[0].Trim();
            string folder = _txtOutputFolder.Text.Trim();
            string packPath = Path.Combine(folder, name);
            string subDir = Path.Combine(folder,
                                  Path.GetFileNameWithoutExtension(name));

            _txtUnpackFile.Text = packPath;
            _txtUnpackOutputFolder.Text = subDir;
        }

        private void OnFileTypeChanged(object s, EventArgs e)
        {
            if (_cboFileType.SelectedIndex == (int)TileFileType.MetaTxt)
            {
                _txtTileBytes.Text = META_TILE_BYTES.ToString();
                _txtTileBytes.Enabled = false;
            }
            else if (_cboFileType.SelectedIndex == (int)TileFileType.RawVar)
            {
                // 가변 길이: 최대 크기는 빌드 시 자동 계산
                _txtTileBytes.Text = "0";
                _txtTileBytes.Enabled = false;
            }
            else
            {
                _txtTileBytes.Enabled = true;
            }
        }

        private void RefreshPackFileList()
        {
            _listPackFiles.Items.Clear();
            string folder = _txtOutputFolder.Text.Trim();
            if (!Directory.Exists(folder)) return;
            var files = Directory.GetFiles(folder, "*.pack");
            Array.Sort(files);
            foreach (string f in files)
            {
                FileInfo info = new FileInfo(f);

                double fileSize = info.Length / (1024.0 * 1024.0);

                _listPackFiles.Items.Add(
                    $"{Path.GetFileName(f)} ({fileSize:F2} MB)"
                );
            }
        }

        private void OnPackFileDoubleClick(object s, EventArgs e)
        {
            string name = _listPackFiles.SelectedItem as string;
            if (name == null) return;

            // 파일 크기 정보 제거
            name = name.Split('(')[0].Trim();

            string packPath = Path.Combine(_txtOutputFolder.Text.Trim(), name);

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

        private bool TryGetMaxTiles(out int value)
        {
            value = 0;
            string selected = _cboMaxTiles.SelectedItem as string;
            if (selected == "기타")
                return int.TryParse(_txtMaxTilesCustom.Text.Trim(), out value) && value > 0;
            return int.TryParse(selected, out value);
        }

        private void OnAddProfile(object s, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_txtTileName.Text)) { Warn("TileName 을 입력하세요."); return; }
            if (string.IsNullOrWhiteSpace(_txtPackFile.Text)) { Warn("PackFile 을 입력하세요."); return; }
            var fileType = (TileFileType)Math.Max(0, _cboFileType.SelectedIndex);
            int tb, mt;
            if (fileType == TileFileType.RawVar)
                tb = 0;   // 가변 길이: 빌드 시 자동
            else if (!int.TryParse(_txtTileBytes.Text, out tb) || tb <= 0)
            { Warn("TileBytes 가 유효하지 않습니다."); return; }
            if (!TryGetMaxTiles(out mt)) { Warn("MaxTiles 가 유효하지 않습니다."); return; }

            var p = new PackProfile
            {
                TileName = _txtTileName.Text.Trim(),
                Suffix = _txtSuffix.Text.Trim(),
                PackFile = _txtPackFile.Text.Trim(),
                TileBytes = tb,
                MaxTiles = mt,
                FileType = fileType,
            };
            _listProfiles.Items.Add(p);
        }

        private void OnProfileDoubleClick(object s, EventArgs e)
        {
            var p = _listProfiles.SelectedItem as PackProfile;
            if (p == null) return;
            string packPath = Path.Combine(_txtOutputFolder.Text.Trim(), p.PackFile);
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
            _cboFileType.SelectedIndex = (int)p.FileType;

            bool found = false;
            for (int i = 0; i < MaxTilePresets.Length; i++)
            {
                if (MaxTilePresets[i] == p.MaxTiles)
                {
                    _cboMaxTiles.SelectedIndex = i;
                    found = true;
                    break;
                }
            }
            if (!found)
            {
                _cboMaxTiles.SelectedIndex = _cboMaxTiles.Items.Count - 1;
                _txtMaxTilesCustom.Text = p.MaxTiles.ToString();
                _txtMaxTilesCustom.Visible = true;
            }
        }

        private async void OnBuildAll(object s, EventArgs e)
        {
            if (_listProfiles.Items.Count == 0) { Warn("프로파일을 추가하세요."); return; }

            string inputFolder = _txtInputFolder.Text.Trim();
            string outputFolder = _txtOutputFolder.Text.Trim();

            if (!Directory.Exists(inputFolder)) { Warn("입력 폴더가 존재하지 않습니다."); return; }
            if (string.IsNullOrWhiteSpace(outputFolder)) { Warn("출력 폴더를 입력하세요."); return; }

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
                string ext = pp.FileType == TileFileType.MetaTxt ? ".txt" : ".raw";
                string patStr = string.IsNullOrWhiteSpace(pp.Suffix)
                    ? string.Format(@"^{0}_(-?\d+)_(-?\d+)\{1}$", Regex.Escape(pp.TileName), ext)
                    : string.Format(@"^{0}_(-?\d+)_(-?\d+)_{1}\{2}$",
                        Regex.Escape(pp.TileName), Regex.Escape(pp.Suffix), ext);
                var rx = new Regex(patStr, RegexOptions.IgnoreCase);
                int fileCount = 0;
                foreach (string f in Directory.GetFiles(inputFolder, "*" + ext))
                    if (rx.IsMatch(Path.GetFileName(f))) fileCount++;

                string outPath = Path.Combine(outputFolder, pp.PackFile);
                sb.AppendLine(string.Format("  [{0}] {1}  ({2}개 {3} → {4})",
                    i + 1, pp.PackFile, fileCount, ext, outPath));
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

                        string effectiveInput = inputFolder;
                        string tempDir = null;

                        if (p.FileType == TileFileType.MetaTxt)
                        {
                            tempDir = ConvertMetaTxtToTempRaw(inputFolder, p.TileName, p.Suffix);
                            effectiveInput = tempDir;
                            AppendLog(string.Format("  .txt → 임시 .raw 변환 완료: {0}", tempDir));
                        }

                        try
                        {
                            var writer = new TilePackWriter(
                                effectiveInput, outPath,
                                p.TileName, p.Suffix,
                                p.TileBytes, p.MaxTiles,
                                variableLength: p.FileType == TileFileType.RawVar);

                            writer.OnLog += delegate (string msg) { AppendLog("  " + msg); };
                            writer.OnProgress += delegate (int cur, int total)
                            {
                                int pct = (int)((capturedPi * 100 + cur * 100.0 / total) / profiles.Count);
                                SetProgress(pct, cur, total);
                            };

                            writer.Build();

                            // 빌드 성공 후 원본 파일 삭제
                            string srcExt = p.FileType == TileFileType.MetaTxt ? ".txt" : ".raw";
                            var srcFiles = CollectSourceFiles(inputFolder, p.TileName, p.Suffix, srcExt);
                            int deleted = 0;
                            foreach (string srcFile in srcFiles)
                            {
                                try
                                {
                                    File.Delete(srcFile);
                                    deleted++;
                                }
                                catch (Exception delEx)
                                {
                                    AppendLog($"  [삭제 실패] {Path.GetFileName(srcFile)}: {delEx.Message}");
                                }
                            }
                            AppendLog($"  원본 파일 {deleted}/{srcFiles.Count}개 삭제 완료");
                        }
                        finally
                        {
                            if (tempDir != null && Directory.Exists(tempDir))
                            {
                                try { Directory.Delete(tempDir, true); }
                                catch { }
                            }
                        }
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

        private void OnBrowseUnpackFile(object s, EventArgs e)
        {
            using (var dlg = new OpenFileDialog
            {
                Filter = "Pack 파일 (*.pack)|*.pack",
                Title = "언팩할 .pack 파일 선택",
                Multiselect = false,
            })
            {
                if (!string.IsNullOrWhiteSpace(_txtUnpackFile.Text))
                    dlg.InitialDirectory = Path.GetDirectoryName(_txtUnpackFile.Text);

                if (dlg.ShowDialog() == DialogResult.OK)
                    _txtUnpackFile.Text = dlg.FileName;
            }
        }

        private void OnBrowseUnpackOutput(object s, EventArgs e)
        {
            BrowseFolder(_txtUnpackOutputFolder);
        }

        private async void OnUnpack(object s, EventArgs e)
        {
            string packPath = _txtUnpackFile.Text.Trim();
            string outputFolder = _txtUnpackOutputFolder.Text.Trim();

            if (!File.Exists(packPath)) { Warn("Pack 파일이 존재하지 않습니다."); return; }
            if (string.IsNullOrWhiteSpace(outputFolder)) { Warn("출력 폴더를 입력하세요."); return; }

            Directory.CreateDirectory(outputFolder);

            SetBusy(true);
            ClearLog();
            AppendLog($"언팩 시작: {Path.GetFileName(packPath)}");

            try
            {
                await Task.Run(() => UnpackSinglePack(packPath, outputFolder));
                AppendLog("=== 언팩 완료 ===");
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

        private void UnpackSinglePack(string packPath, string outputFolder)
        {
            using (var reader = new TilePackReader(packPath))
            {
                bool isVar = reader.IsVariableLength;
                bool isMeta = !isVar && reader.TileBytes == META_TILE_BYTES;
                string ext = isMeta ? ".txt" : ".raw";
                int written = 0;

                AppendLog($"  v{reader.Version}  TileBytes={reader.TileBytes}{(isVar ? " (최대)" : "")}" +
                          $"  →  {(isMeta ? "MetaTxt" : isVar ? "RawVar" : "Raw")} 복원");
                if (reader.InvalidEntryCount > 0)
                    AppendLog($"  [경고] 무효 인덱스 {reader.InvalidEntryCount}개 제외됨");

                string baseName = Path.GetFileNameWithoutExtension(packPath);
                byte[] buf = new byte[reader.TileBytes];

                foreach (var (tx, ty) in reader.GetAllTileKeys())
                {
                    if (!reader.TryRead(tx, ty, buf, out int length))
                    {
                        AppendLog($"  [skip] ({tx},{ty}) 읽기 실패");
                        continue;
                    }

                    string fileName = $"{baseName}_{tx}_{ty}{ext}";
                    string outPath = Path.Combine(outputFolder, fileName);

                    if (isMeta)
                    {
                        File.WriteAllText(outPath, MetaBytesToTxt(buf),
                            System.Text.Encoding.UTF8);
                    }
                    else
                    {
                        // 실제 길이만큼만 기록 (v2 는 타일마다 다름)
                        using (var fs = new FileStream(outPath, FileMode.Create, FileAccess.Write))
                            fs.Write(buf, 0, length);
                    }

                    written++;
                }

                AppendLog($"  {written}개 파일 추출 완료 → {outputFolder}");
            }
        }

        /// <summary>
        /// 13바이트 메타 바이너리 → 원본 key=value 텍스트 복원
        /// layout: ver(u8,1) | minH(f32,4) | maxH(f32,4) | offset(f32,4)
        /// </summary>
        private static string MetaBytesToTxt(byte[] buf)
        {
            int version = buf[0];
            float minHeight = BitConverter.ToSingle(buf, 1);
            float maxHeight = BitConverter.ToSingle(buf, 5);
            float heightOffset = BitConverter.ToSingle(buf, 9);

            return
                $"version={version}\r\n" +
                $"minHeight={minHeight:F4}\r\n" +
                $"maxHeight={maxHeight:F4}\r\n" +
                $"heightOffset={heightOffset:F4}\r\n";
        }

        // ── MetaTxt 헬퍼 ─────────────────────────────────────────────

        /// <summary>
        /// 입력 폴더의 _meta.txt 파일들을 파싱해 13바이트 .raw 바이너리로
        /// 임시 폴더에 저장한 뒤 그 경로를 반환합니다.
        /// 바이트 레이아웃: version(u8,1) | minHeight(f32,4) | maxHeight(f32,4) | heightOffset(f32,4)
        /// </summary>
        private string ConvertMetaTxtToTempRaw(string inputFolder, string tileName, string suffix)
        {
            string tempDir = Path.Combine(
                Path.GetTempPath(),
                "TilePackMeta_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tempDir);

            string patStr = string.IsNullOrWhiteSpace(suffix)
                ? string.Format(@"^{0}_(-?\d+)_(-?\d+)\.txt$", Regex.Escape(tileName))
                : string.Format(@"^{0}_(-?\d+)_(-?\d+)_{1}\.txt$",
                    Regex.Escape(tileName), Regex.Escape(suffix));
            var rx = new Regex(patStr, RegexOptions.IgnoreCase);

            foreach (string txtFile in Directory.GetFiles(inputFolder, "*.txt"))
            {
                if (!rx.IsMatch(Path.GetFileName(txtFile))) continue;

                MetaData meta = ParseMetaTxt(txtFile);

                byte[] data = new byte[META_TILE_BYTES];
                data[0] = (byte)(meta.Version & 0xFF);
                Buffer.BlockCopy(BitConverter.GetBytes(meta.MinHeight), 0, data, 1, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(meta.MaxHeight), 0, data, 5, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(meta.HeightOffset), 0, data, 9, 4);

                string rawName = Path.GetFileNameWithoutExtension(txtFile) + ".raw";
                File.WriteAllBytes(Path.Combine(tempDir, rawName), data);
            }

            return tempDir;
        }

        /// <summary>key=value 형식의 메타 텍스트 파일을 파싱합니다.</summary>
        private static MetaData ParseMetaTxt(string path)
        {
            var meta = new MetaData { Version = 1 };
            foreach (string line in File.ReadAllLines(path))
            {
                int eq = line.IndexOf('=');
                if (eq < 0) continue;
                string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                string val = line.Substring(eq + 1).Trim();
                switch (key)
                {
                    case "version":
                        int.TryParse(val, out meta.Version);
                        break;
                    case "minheight":
                        float.TryParse(val, NumberStyles.Float,
                            CultureInfo.InvariantCulture, out meta.MinHeight);
                        break;
                    case "maxheight":
                        float.TryParse(val, NumberStyles.Float,
                            CultureInfo.InvariantCulture, out meta.MaxHeight);
                        break;
                    case "heightoffset":
                        float.TryParse(val, NumberStyles.Float,
                            CultureInfo.InvariantCulture, out meta.HeightOffset);
                        break;
                }
            }
            return meta;
        }

        // ── 헬퍼 ─────────────────────────────────────────────────────

        /// <summary>
        /// 입력 폴더에서 tileName / suffix 패턴에 맞는 원본 파일 목록을 반환합니다.
        /// </summary>
        private static List<string> CollectSourceFiles(
            string folder, string tileName, string suffix, string ext)
        {
            string patStr = string.IsNullOrWhiteSpace(suffix)
                ? string.Format(@"^{0}_(-?\d+)_(-?\d+)\{1}$", Regex.Escape(tileName), ext)
                : string.Format(@"^{0}_(-?\d+)_(-?\d+)_{1}\{2}$",
                    Regex.Escape(tileName), Regex.Escape(suffix), ext);
            var rx = new Regex(patStr, RegexOptions.IgnoreCase);

            var result = new List<string>();
            foreach (string f in Directory.GetFiles(folder, "*" + ext))
                if (rx.IsMatch(Path.GetFileName(f)))
                    result.Add(f);
            return result;
        }

        private void BrowseFolder(TextBox target)
        {
            using (var dlg = new FolderBrowserDialog())
            {
                if (!string.IsNullOrWhiteSpace(target.Text) && Directory.Exists(target.Text))
                    dlg.SelectedPath = target.Text;
                if (dlg.ShowDialog() == DialogResult.OK)
                {
                    target.Text = dlg.SelectedPath;
                    _txtOutputFolder.Text = dlg.SelectedPath;
                }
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
                _lblProgress.Text = total > 0 ? cur + "/" + total : pct + "%";
            }));
        }

        private void Warn(string msg)
        {
            MessageBox.Show(msg, "알림", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void button1_Click(object sender, EventArgs e)
        {
            _txtTileName.Text = "mid";
            _txtSuffix.Text = "elev_low";
            _txtTileBytes.Text = "4356";
            _cboMaxTiles.SelectedIndex = 2;
            _cboFileType.SelectedIndex = 0;
            OnAddProfile(sender, e);
        }

        private void button2_Click(object sender, EventArgs e)
        {
            _txtTileName.Text = "mid";
            _txtSuffix.Text = "normal_low";
            _txtTileBytes.Text = "4356";
            _cboMaxTiles.Text = "1024";
            _cboFileType.SelectedIndex = 0;
            OnAddProfile(sender, e);
        }

        private void button3_Click(object sender, EventArgs e)
        {
            _txtTileName.Text = "mid";
            _txtSuffix.Text = "curvature_low";
            _txtTileBytes.Text = "256";
            _cboMaxTiles.Text = "1024";
            _cboFileType.SelectedIndex = 0;
            OnAddProfile(sender, e);
        }

        private void FormTilePack_Load(object sender, EventArgs e)
        {

        }

        private void button4_Click(object sender, EventArgs e)
        {
            _txtTileName.Text = "mid";
            _txtSuffix.Text = "elev";
            _txtTileBytes.Text = "264196";
            _cboMaxTiles.Text = "1024";
            _cboFileType.SelectedIndex = 0;
            OnAddProfile(sender, e);
        }

        private void button5_Click(object sender, EventArgs e)
        {
            _txtTileName.Text = "mid";
            _txtSuffix.Text = "normal";
            _txtTileBytes.Text = "264196";
            _cboMaxTiles.Text = "1024";
            _cboFileType.SelectedIndex = 0;
            OnAddProfile(sender, e);
        }

        private void button6_Click(object sender, EventArgs e)
        {
            _txtTileName.Text = "mid";
            _txtSuffix.Text = "meta";
            _cboMaxTiles.Text = "1024";
            _cboFileType.SelectedIndex = 1;
            OnAddProfile(sender, e);
        }

        private void button8_Click(object sender, EventArgs e)
        {
            _txtTileName.Text = "near";
            _txtSuffix.Text = "meta";
            _cboMaxTiles.Text = "10000";
            _cboFileType.SelectedIndex = 1;
            OnAddProfile(sender, e);
        }

        private void button9_Click(object sender, EventArgs e)
        {
            _txtTileName.Text = "mid";
            _txtSuffix.Text = "feature";
            _txtTileBytes.Text = "2105352";
            _cboMaxTiles.Text = "1024";
            _cboFileType.SelectedIndex = 0;
            OnAddProfile(sender, e);
        }

        private void button7_Click(object sender, EventArgs e)
        {
            _txtTileName.Text = "near";
            _txtSuffix.Text = "elev";
            _txtTileBytes.Text = "264196";
            _cboMaxTiles.Text = "10000";
            _cboFileType.SelectedIndex = 0;
            OnAddProfile(sender, e);
        }

        private void button10_Click(object sender, EventArgs e)
        {
            _txtTileName.Text = "near";
            _txtSuffix.Text = "normal";
            _txtTileBytes.Text = "264196";
            _cboMaxTiles.Text = "10000";
            _cboFileType.SelectedIndex = 0;
            OnAddProfile(sender, e);
        }

        private void button11_Click(object sender, EventArgs e)
        {
            _txtTileName.Text = "near";
            _txtSuffix.Text = "curvature";
            _txtTileBytes.Text = "256";
            _cboMaxTiles.Text = "10000";
            _cboFileType.SelectedIndex = 0;
            OnAddProfile(sender, e);
        }

        private void button12_Click(object sender, EventArgs e)
        {
            _txtTileName.Text = "near";
            _txtSuffix.Text = "feature";
            _txtTileBytes.Text = "66049";
            _cboMaxTiles.Text = "10000";
            _cboFileType.SelectedIndex = 0;
            OnAddProfile(sender, e);
        }

        /// <summary>
        /// near / trees 가변 길이 프리셋.
        /// 디자이너에 버튼을 하나 추가하고 Click 이벤트를 이 메서드에 연결할 것.
        /// </summary>
        private void buttonTrees_Click(object sender, EventArgs e)
        {
            _txtTileName.Text = "near";
            _txtSuffix.Text = "trees";
            _cboMaxTiles.Text = "10000";
            _cboFileType.SelectedIndex = (int)TileFileType.RawVar;
            OnAddProfile(sender, e);
        }

        private void _btnAllRemove_Click(object sender, EventArgs e)
        {
            _listProfiles.Items.Clear();
        }


        private void OnRemoveProfile(object s, EventArgs e)
        {
            if (_listProfiles.SelectedIndex >= 0)
                _listProfiles.Items.RemoveAt(_listProfiles.SelectedIndex);
        }

        private void button13_Click(object sender, EventArgs e)
        {
            _txtTileName.Text = "near";
            _txtSuffix.Text = "ｔｒｅｅｓ";
            _cboMaxTiles.Text = "10000";
            _cboFileType.SelectedIndex = 1;
            OnAddProfile(sender, e);
        }
    }
}