using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace csgl3d
{
    public partial class FormTileSplit : Form
    {
        private CancellationTokenSource _cts;

        public FormTileSplit()
        {
            InitializeComponent();
        }

        private void FormTileSplit_Load(object sender, EventArgs e)
        {
            AddLog("타일 → 서브타일 변환기 준비 완료");
        }

        // ── 폴더 선택 ──
        private void btnBrowseInput_Click(object sender, EventArgs e)
        {
            if (folderBrowserDialog.ShowDialog() == DialogResult.OK)
            {
                txtInputDir.Text = folderBrowserDialog.SelectedPath;
                btnScan_Click(sender, e);  // 선택 즉시 스캔
            }
        }

        // ── 파일 스캔 ──
        private void btnScan_Click(object sender, EventArgs e)
        {
            string dir = txtInputDir.Text;
            string suffix = cmbSuffix.Text;

            if (!Directory.Exists(dir))
            {
                MessageBox.Show("폴더를 먼저 선택하세요.");
                return;
            }

            // 서브타일 파일(_0x0_ 포함)은 제외, 원본만 표시
            var files = Directory.GetFiles(dir, $"*{suffix}.raw")
                .Where(f => !Path.GetFileName(f).Contains("_0x"))
                .OrderBy(f => f)
                .ToArray();

            lstFiles.Items.Clear();
            foreach (var f in files)
                lstFiles.Items.Add(Path.GetFileName(f));

            lblFileCount.Text = $"파일: {files.Length}개  " +
                                $"(서브타일 예상: {files.Length * GetChunksPerTile() * GetChunksPerTile()}개)";

            AddLog($"스캔 완료: {files.Length}개 타일 발견");
        }

        // ── 변환 시작 ──
        private async void btnConvert_Click(object sender, EventArgs e)
        {
            string dir = txtInputDir.Text;
            string suffix = cmbSuffix.Text;

            if (!Directory.Exists(dir)) { MessageBox.Show("폴더를 선택하세요."); return; }
            if (lstFiles.Items.Count == 0) { MessageBox.Show("스캔을 먼저 실행하세요."); return; }

            var files = Directory.GetFiles(dir, $"*{suffix}.raw")
                .Where(f => !Path.GetFileName(f).Contains("_0x"))
                .OrderBy(f => f)
                .ToArray();

            int subTileSize = GetSubTileSize();
            int chunksPerTile = GetChunksPerTile();
            int channelCount = GetChannelCount(suffix);
            bool skipExisting = chkSkipExisting.Checked;
            bool deleteOrig = chkDeleteOriginal.Checked;

            SetUIBusy(true);
            _cts = new CancellationTokenSource();

            int total = files.Length;
            int done = 0;

            await Task.Run(() =>
            {
                foreach (var filePath in files)
                {
                    if (_cts.Token.IsCancellationRequested) break;

                    string fileName = Path.GetFileNameWithoutExtension(filePath);
                    // tile_3_5_rgb3u8_elev → tile_3_5
                    string baseName = fileName.Replace(suffix.TrimStart('_'), "").TrimEnd('_');

                    try
                    {
                        SplitTile(filePath, dir, baseName, suffix,
                                  subTileSize, chunksPerTile, channelCount,
                                  skipExisting, deleteOrig);
                    }
                    catch (Exception ex)
                    {
                        AddLog($"[오류] {Path.GetFileName(filePath)}: {ex.Message}");
                    }

                    done++;
                    int pct = done * 100 / total;

                    Invoke((Action)(() =>
                    {
                        progressBar.Value = pct;
                        lblProgress.Text = $"{done}/{total}  ({pct}%)  {Path.GetFileName(filePath)}";
                        lstFiles.SelectedIndex = Math.Min(done - 1, lstFiles.Items.Count - 1);
                    }));
                }
            }, _cts.Token);

            SetUIBusy(false);
            AddLog(_cts.IsCancellationRequested ? "취소됨" : $"완료: {done}개 타일 처리");
            progressBar.Value = 100;
        }

        // ── 타일 분할 핵심 로직 ──
        private void SplitTile(
            string filePath, string outDir, string baseName, string suffix,
            int subTileSize, int chunksPerTile, int channelCount,
            bool skipExisting, bool deleteOrig)
        {
            int tileSize = 1024;
            int bytesPerPixel = channelCount; // 1채널=1byte, 3채널=3byte
            int rowBytes = tileSize * bytesPerPixel;
            int chunkBytes = subTileSize * subTileSize * bytesPerPixel;

            // 이미 분할 완료 여부 체크
            if (skipExisting)
            {
                bool allExist = true;
                for (int cy = 0; cy < chunksPerTile && allExist; cy++)
                    for (int cx = 0; cx < chunksPerTile && allExist; cx++)
                    {
                        string p = BuildChunkPath(outDir, baseName, cx, cy, suffix);
                        if (!File.Exists(p)) allExist = false;
                    }

                if (allExist)
                {
                    AddLog($"[건너뜀] {baseName}");
                    return;
                }
            }

            byte[] fullData = File.ReadAllBytes(filePath);
            int expectedSize = tileSize * tileSize * bytesPerPixel;
            if (fullData.Length != expectedSize)
            {
                AddLog($"[경고] 크기 불일치: {Path.GetFileName(filePath)} " +
                       $"({fullData.Length} != {expectedSize})");
                return;
            }

            for (int cy = 0; cy < chunksPerTile; cy++)
            {
                for (int cx = 0; cx < chunksPerTile; cx++)
                {
                    string outPath = BuildChunkPath(outDir, baseName, cx, cy, suffix);
                    if (skipExisting && File.Exists(outPath)) continue;

                    byte[] chunk = new byte[chunkBytes];

                    // 행 단위로 복사 (cx, cy 오프셋 반영)
                    for (int row = 0; row < subTileSize; row++)
                    {
                        int srcRow = cy * subTileSize + row;
                        int srcOffset = srcRow * rowBytes + cx * subTileSize * bytesPerPixel;
                        int dstOffset = row * subTileSize * bytesPerPixel;
                        Array.Copy(fullData, srcOffset, chunk, dstOffset, subTileSize * bytesPerPixel);
                    }

                    File.WriteAllBytes(outPath, chunk);
                }
            }

            AddLog($"[완료] {baseName} → {chunksPerTile * chunksPerTile}개 서브타일");

            if (deleteOrig)
            {
                File.Delete(filePath);
                AddLog($"[삭제] {Path.GetFileName(filePath)}");
            }
        }

        private string BuildChunkPath(string dir, string baseName, int cx, int cy, string suffix)
            => Path.Combine(dir, $"{baseName}_{cx}x{cy}{suffix}.raw");

        // ── 취소 ──
        private void btnCancel_Click(object sender, EventArgs e)
        {
            _cts?.Cancel();
            AddLog("취소 요청...");
        }

        // ── 유틸 ──
        private int GetSubTileSize()
        {
            switch (cmbSubTileSize.SelectedIndex)
            {
                case 0: return 512;
                case 1: return 256;
                default: return 128;
            }
        }

        private int GetChunksPerTile() => 1024 / GetSubTileSize();
        private int GetChannelCount(string suffix) => suffix.Contains("feature") ? 1 : 3;

        private void SetUIBusy(bool busy)
        {
            btnConvert.Enabled = !busy;
            btnCancel.Enabled = busy;
            btnBrowseInput.Enabled = !busy;
            btnScan.Enabled = !busy;
            cmbSuffix.Enabled = !busy;
            cmbSubTileSize.Enabled = !busy;
        }

        private void AddLog(string msg)
        {
            if (lstLog.InvokeRequired)
                lstLog.Invoke((Action)(() => AddLog(msg)));
            else
            {
                lstLog.Items.Add($"[{DateTime.Now:HH:mm:ss}] {msg}");
                lstLog.TopIndex = lstLog.Items.Count - 1;
            }
        }

    }
}