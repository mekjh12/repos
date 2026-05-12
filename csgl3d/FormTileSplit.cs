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
        // ── 1025×1025 타일 슬라이스 상수 ──
        // 1025 = 41 × 25  → 프레임당 1슬라이스 로딩 시 25프레임에 타일 1장 완성
        private const int HighResTileSize = 1025;   // 고해상도 타일 크기 (경계 공유)
        private const int SliceHeight = 41;     // 슬라이스 높이 (행 수)
        private const int SliceCount = 25;     // 슬라이스 개수 (1025 / 41)

        // 저해상도 타일 상수
        private const int LowResTileSize = 129;    // 저해상도 타일 크기 (경계 공유)

        private CancellationTokenSource _cts;

        public FormTileSplit()
        {
            InitializeComponent();
        }

        private void FormTileSplit_Load(object sender, EventArgs e)
        {
            AddLog("타일 → 슬라이스 변환기 준비 완료");
            AddLog($"고해상도: {HighResTileSize}×{HighResTileSize} → {SliceHeight}행 × {SliceCount}슬라이스");
            AddLog($"저해상도: {LowResTileSize}×{LowResTileSize} → 분할 없음");
        }

        // ── 폴더 선택 ──
        private void btnBrowseInput_Click(object sender, EventArgs e)
        {
            if (folderBrowserDialog.ShowDialog() == DialogResult.OK)
            {
                txtInputDir.Text = folderBrowserDialog.SelectedPath;
                btnScan_Click(sender, e);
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
                .Where(f => !Path.GetFileName(f).Contains("_s"))   // _s0_, _s1_ ... 슬라이스 제외
                .OrderBy(f => f)
                .ToArray();

            lstFiles.Items.Clear();
            foreach (var f in files)
                lstFiles.Items.Add(Path.GetFileName(f));

            int expectedSlices = files.Count(f => IsHighRes(f, suffix)) * SliceCount;
            lblFileCount.Text = $"파일: {files.Length}개  (슬라이스 예상: {expectedSlices}개)";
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
                .Where(f => !Path.GetFileName(f).Contains("_s"))
                .OrderBy(f => f)
                .ToArray();

            int channelCount = GetChannelCount(suffix);
            bool skipExisting = chkSkipExisting.Checked;
            bool deleteOrig = chkDeleteOriginal.Checked;

            SetUIBusy(true);
            _cts = new CancellationTokenSource();

            int total = files.Length, done = 0;

            await Task.Run(() =>
            {
                foreach (var filePath in files)
                {
                    if (_cts.Token.IsCancellationRequested) break;

                    string fileName = Path.GetFileNameWithoutExtension(filePath);
                    string baseName = fileName.Replace(suffix.TrimStart('_'), "").TrimEnd('_');

                    try
                    {
                        SplitTile(filePath, dir, baseName, suffix,
                                  channelCount, skipExisting, deleteOrig);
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

        // ── 타일 분할 핵심 로직 ──────────────────────────────────────────────
        // 고해상도(1025×1025): 수평 슬라이스 25개 (1025×41) 로 분할
        // 저해상도(129×129)  : 분할 없음 (그대로 사용)
        // ────────────────────────────────────────────────────────────────────
        private void SplitTile(
            string filePath, string outDir, string baseName, string suffix,
            int channelCount, bool skipExisting, bool deleteOrig)
        {
            byte[] fullData = File.ReadAllBytes(filePath);
            int bytesPerPixel = channelCount;

            // ── 파일 크기로 고/저해상도 판별 ──
            int expectedHigh = HighResTileSize * HighResTileSize * bytesPerPixel; // 1025*1025*3
            int expectedLow = LowResTileSize * LowResTileSize * bytesPerPixel; // 129*129*3

            if (fullData.Length == expectedLow)
            {
                // 저해상도 → 분할 없음
                AddLog($"[저해상도 건너뜀] {baseName} ({LowResTileSize}×{LowResTileSize})");
                return;
            }

            if (fullData.Length != expectedHigh)
            {
                AddLog($"[경고] 크기 불일치: {Path.GetFileName(filePath)}" +
                       $" ({fullData.Length} bytes)" +
                       $" 예상: {expectedHigh} (고해상도) 또는 {expectedLow} (저해상도)");
                return;
            }

            // ── 고해상도 → 슬라이스 분할 ──
            // skipExisting: 모든 슬라이스가 이미 존재하면 건너뜀
            if (skipExisting)
            {
                bool allExist = true;
                for (int s = 0; s < SliceCount && allExist; s++)
                    if (!File.Exists(BuildSlicePath(outDir, baseName, s, suffix)))
                        allExist = false;

                if (allExist)
                {
                    AddLog($"[건너뜀] {baseName} (슬라이스 {SliceCount}개 이미 존재)");
                    return;
                }
            }

            // 슬라이스 행폭: 1025픽셀 × 채널 수
            int rowBytes = HighResTileSize * bytesPerPixel;  // 1025 * 3 = 3075
            int sliceBytes = SliceHeight * rowBytes;            // 41 * 3075 = 126,075

            for (int s = 0; s < SliceCount; s++)
            {
                string outPath = BuildSlicePath(outDir, baseName, s, suffix);
                if (skipExisting && File.Exists(outPath)) continue;

                byte[] slice = new byte[sliceBytes];

                // 슬라이스 s: 행 s*41 ~ s*41+40 (41행)
                int srcOffset = s * SliceHeight * rowBytes;
                Array.Copy(fullData, srcOffset, slice, 0, sliceBytes);

                File.WriteAllBytes(outPath, slice);
            }

            AddLog($"[완료] {baseName} → 슬라이스 {SliceCount}개" +
                   $" (각 {HighResTileSize}×{SliceHeight}, {sliceBytes:N0} bytes)");

            if (deleteOrig)
            {
                File.Delete(filePath);
                AddLog($"[삭제] {Path.GetFileName(filePath)}");
            }
        }

        // ── 경로 빌더 ──
        // 슬라이스 파일명: tile_3_5_s00_rgb3u8_elev.raw ~ tile_3_5_s24_rgb3u8_elev.raw
        private string BuildSlicePath(string dir, string baseName, int sliceIdx, string suffix)
            => Path.Combine(dir, $"{baseName}_s{sliceIdx:D2}{suffix}.raw");

        // ── 취소 ──
        private void btnCancel_Click(object sender, EventArgs e)
        {
            _cts?.Cancel();
            AddLog("취소 요청...");
        }

        // ── 유틸 ──
        private bool IsHighRes(string filePath, string suffix)
        {
            int channelCount = GetChannelCount(suffix);
            int bytesPerPixel = channelCount;
            long fileSize = new FileInfo(filePath).Length;
            return fileSize == (long)HighResTileSize * HighResTileSize * bytesPerPixel;
        }

        private int GetChannelCount(string suffix)
            => suffix.Contains("feature") ? 1 : 3;

        private void SetUIBusy(bool busy)
        {
            btnConvert.Enabled = !busy;
            btnCancel.Enabled = busy;
            btnBrowseInput.Enabled = !busy;
            btnScan.Enabled = !busy;
            cmbSuffix.Enabled = !busy;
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

        private void FormTileSplit_Load_1(object sender, EventArgs e) { }
    }
}