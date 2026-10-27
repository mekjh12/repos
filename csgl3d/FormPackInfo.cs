using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Terrain.Packer;
using Terrain.Streamer;

namespace csgl3d
{
    public class FormPackInfo : Form
    {
        private ListView _listIndex;
        private TextBox _txtHeader;
        private PictureBox _picMap;
        private SplitContainer _splitMain;
        private SplitContainer _splitLeft;

        public FormPackInfo(string packPath)
        {
            Text = "Pack Info — " + Path.GetFileName(packPath);
            Size = new Size(960, 800);
            MinimumSize = new Size(700, 450);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;

            BuildUI();
            LoadPackInfo(packPath);
        }

        private void BuildUI()
        {
            _splitMain = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
            };
            Controls.Add(_splitMain);
            this.Load += OnFormLoad;

            _splitLeft = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
            };
            _splitMain.Panel1.Controls.Add(_splitLeft);

            _txtHeader = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Color.FromArgb(30, 30, 30),
                ForeColor = Color.FromArgb(200, 220, 255),
                Font = new Font("Consolas", 9.5f),
                BorderStyle = BorderStyle.None,
            };
            _splitLeft.Panel1.Controls.Add(_txtHeader);

            _listIndex = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                Font = new Font("Consolas", 9f),
                BackColor = Color.FromArgb(24, 24, 24),
                ForeColor = Color.FromArgb(220, 220, 220),
            };
            _listIndex.Columns.Add("#", 40);
            _listIndex.Columns.Add("gx", 70);
            _listIndex.Columns.Add("gy", 70);
            _listIndex.Columns.Add("Offset", 120);
            _listIndex.Columns.Add("End", 120);
            _splitLeft.Panel2.Controls.Add(_listIndex);

            var panelMap = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(20, 20, 20),
            };
            _splitMain.Panel2.Controls.Add(panelMap);

            var lblTitle = new Label
            {
                Text = "Tile Distribution",
                Dock = DockStyle.Top,
                Height = 22,
                ForeColor = Color.FromArgb(170, 200, 255),
                Font = new Font("Consolas", 9f, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleCenter,
                BackColor = Color.FromArgb(30, 30, 45),
            };
            panelMap.Controls.Add(lblTitle);

            _picMap = new PictureBox
            {
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(20, 20, 20),
                SizeMode = PictureBoxSizeMode.Zoom,
            };
            panelMap.Controls.Add(_picMap);
        }

        private void OnFormLoad(object sender, EventArgs e)
        {
            // MinSize 먼저, 그 다음 SplitterDistance
            _splitMain.Panel1MinSize = 200;
            _splitMain.Panel2MinSize = 180;

            int w = _splitMain.Width;
            int dist = Math.Max(_splitMain.Panel1MinSize,
                        Math.Min(w - _splitMain.Panel2MinSize, w - 260));
            _splitMain.SplitterDistance = dist;

            _splitLeft.Panel1MinSize = 80;
            _splitLeft.Panel2MinSize = 80;

            int h = _splitLeft.Height;
            int dist2 = Math.Max(_splitLeft.Panel1MinSize,
                         Math.Min(h - _splitLeft.Panel2MinSize, 300));
            _splitLeft.SplitterDistance = dist2;
        }

        private struct TileEntry
        {
            public int Gx, Gy;
            public long Offset;
            public TileEntry(int gx, int gy, long offset) { Gx = gx; Gy = gy; Offset = offset; }
        }

        private void LoadPackInfo(string packPath)
        {
            if (!File.Exists(packPath))
            {
                _txtHeader.Text = "파일이 존재하지 않습니다:\n" + packPath;
                return;
            }

            try
            {
                long fileSize = new FileInfo(packPath).Length;

                uint version;
                int tileBytes, maxTiles, tileCount;
                var entries = new List<TileEntry>();

                using (var fs = new FileStream(packPath,
                    FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var br = new BinaryReader(fs, Encoding.ASCII))
                {
                    string magic = Encoding.ASCII.GetString(br.ReadBytes(8));
                    version = br.ReadUInt32();
                    tileBytes = (int)br.ReadUInt32();
                    maxTiles = (int)br.ReadUInt32();
                    tileCount = (int)br.ReadUInt32();
                    br.ReadInt64();

                    for (int i = 0; i < maxTiles; i++)
                    {
                        int gx = br.ReadInt32();
                        int gy = br.ReadInt32();
                        long offset = br.ReadInt64();
                        if (gx != TilePackHeader.UNUSED_SENTINEL)
                            entries.Add(new TileEntry(gx, gy, offset));
                    }

                    var sb = new StringBuilder();
                    sb.AppendLine("[ 파일 정보 ]");
                    sb.AppendLine("  경로       : " + packPath);
                    sb.AppendLine("  파일 크기  : " + FormatBytes(fileSize));
                    sb.AppendLine();
                    sb.AppendLine("[ 헤더 ]");
                    sb.AppendLine("  Magic      : " + magic.TrimEnd('\0'));
                    sb.AppendLine("  Version    : " + version);
                    sb.AppendLine("  TileBytes  : " + tileBytes.ToString("N0") + " bytes  (" + FormatBytes(tileBytes) + ")");
                    sb.AppendLine("  MaxTiles   : " + maxTiles);
                    sb.AppendLine("  TileCount  : " + tileCount + "  (실제 인덱스: " + entries.Count + ")");
                    sb.AppendLine();
                    sb.AppendLine("[ 데이터 블록 ]");
                    long dataStart = TilePackHeader.DataBlockOffset(maxTiles);
                    long dataSize = (long)entries.Count * tileBytes;
                    sb.AppendLine("  시작 오프셋: 0x" + dataStart.ToString("X8") + "  (" + dataStart + ")");
                    sb.AppendLine("  데이터 크기: " + FormatBytes(dataSize));
                    sb.AppendLine("  슬롯 사용률: " + entries.Count + " / " + maxTiles
                        + "  (" + (entries.Count * 100.0 / Math.Max(maxTiles, 1)).ToString("F1") + "%)");

                    _txtHeader.Text = sb.ToString();
                }

                _listIndex.BeginUpdate();
                _listIndex.Items.Clear();
                entries.Sort((a, b) =>
                {
                    int c = a.Gx.CompareTo(b.Gx);
                    return c != 0 ? c : a.Gy.CompareTo(b.Gy);
                });

                for (int i = 0; i < entries.Count; i++)
                {
                    var e = entries[i];
                    long end = e.Offset + tileBytes;
                    var item = new ListViewItem((i + 1).ToString());
                    item.SubItems.Add(e.Gx.ToString());
                    item.SubItems.Add(e.Gy.ToString());
                    item.SubItems.Add("0x" + e.Offset.ToString("X8"));
                    item.SubItems.Add("0x" + end.ToString("X8"));
                    _listIndex.Items.Add(item);
                }
                _listIndex.EndUpdate();

                _picMap.Image = BuildMapBitmap(entries);
            }
            catch (Exception ex)
            {
                _txtHeader.Text = "[오류] " + ex.Message;
            }
        }

        private static Bitmap BuildMapBitmap(List<TileEntry> entries)
        {
            const int BMP_SIZE = 512;
            const int MARGIN = 32;

            int drawW = BMP_SIZE - MARGIN * 2;
            int drawH = BMP_SIZE - MARGIN * 2;

            var bmp = new Bitmap(BMP_SIZE, BMP_SIZE);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                g.Clear(Color.FromArgb(18, 18, 24));

                if (entries.Count == 0)
                {
                    using (var f = new Font("Consolas", 10f))
                    using (var b = new SolidBrush(Color.FromArgb(120, 120, 140)))
                        g.DrawString("(타일 없음)", f, b, BMP_SIZE / 2f - 38, BMP_SIZE / 2f - 8);
                    return bmp;
                }

                int minGx = int.MaxValue, maxGx = int.MinValue;
                int minGy = int.MaxValue, maxGy = int.MinValue;
                foreach (var e in entries)
                {
                    if (e.Gx < minGx) minGx = e.Gx;
                    if (e.Gx > maxGx) maxGx = e.Gx;
                    if (e.Gy < minGy) minGy = e.Gy;
                    if (e.Gy > maxGy) maxGy = e.Gy;
                }
                if (minGx > 0) minGx = 0;
                if (maxGx < 0) maxGx = 0;
                if (minGy > 0) minGy = 0;
                if (maxGy < 0) maxGy = 0;

                int spanX = maxGx - minGx + 1;
                int spanY = maxGy - minGy + 1;

                float cellW = Math.Max(3f, (float)drawW / spanX);
                float cellH = Math.Max(3f, (float)drawH / spanY);
                float totalW = cellW * spanX;
                float totalH = cellH * spanY;
                float ox = MARGIN + (drawW - totalW) / 2f;
                float oy = MARGIN + (drawH - totalH) / 2f;

                var tileSet = new HashSet<long>();
                foreach (var e in entries)
                    tileSet.Add(((long)(e.Gx - minGx) << 20) | (long)(e.Gy - minGy));

                // 빈 셀
                using (var b = new SolidBrush(Color.FromArgb(35, 40, 52)))
                {
                    for (int xi = 0; xi < spanX; xi++)
                        for (int yi = 0; yi < spanY; yi++)
                            if (!tileSet.Contains(((long)xi << 20) | (long)yi))
                                g.FillRectangle(b, ox + xi * cellW + 0.5f, oy + yi * cellH + 0.5f, cellW - 1f, cellH - 1f);
                }

                // 격자선
                using (var pen = new Pen(Color.FromArgb(42, 48, 65), 0.5f))
                {
                    for (int xi = 0; xi <= spanX; xi++)
                        g.DrawLine(pen, ox + xi * cellW, oy, ox + xi * cellW, oy + totalH);
                    for (int yi = 0; yi <= spanY; yi++)
                        g.DrawLine(pen, ox, oy + yi * cellH, ox + totalW, oy + yi * cellH);
                }

                // 타일 채우기
                using (var b = new SolidBrush(Color.FromArgb(72, 148, 255)))
                    foreach (var e in entries)
                        g.FillRectangle(b,
                            ox + (e.Gx - minGx) * cellW + 0.5f,
                            oy + (e.Gy - minGy) * cellH + 0.5f,
                            cellW - 1f, cellH - 1f);

                // 축선
                using (var pen = new Pen(Color.FromArgb(90, 95, 120), 1f))
                {
                    float x0 = ox + (-minGx) * cellW;
                    float y0 = oy + (-minGy) * cellH;
                    g.DrawLine(pen, x0, oy - 4, x0, oy + totalH + 4);
                    g.DrawLine(pen, ox - 4, y0, ox + totalW + 4, y0);
                }

                // (0,0) 원점 원
                {
                    float cx = ox + (-minGx) * cellW + cellW / 2f;
                    float cy = oy + (-minGy) * cellH + cellH / 2f;
                    float r = Math.Min(cellW, cellH) * 0.38f + 2f;
                    using (var pen = new Pen(Color.FromArgb(255, 210, 50), 1.5f))
                        g.DrawEllipse(pen, cx - r, cy - r, r * 2, r * 2);
                }

                // 축 레이블
                using (var fnt = new Font("Consolas", 7f))
                using (var brsh = new SolidBrush(Color.FromArgb(130, 155, 195)))
                using (var sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    int stepX = Math.Max(1, spanX / 6);
                    int stepY = Math.Max(1, spanY / 6);

                    for (int xi = 0; xi < spanX; xi += stepX)
                    {
                        float lx = ox + xi * cellW + cellW / 2f;
                        g.DrawString((minGx + xi).ToString(), fnt, brsh,
                            new RectangleF(lx - 14, 4, 28, MARGIN - 6), sf);
                    }
                    sf.Alignment = StringAlignment.Far;
                    for (int yi = 0; yi < spanY; yi += stepY)
                    {
                        float ly = oy + yi * cellH + cellH / 2f;
                        g.DrawString((minGy + yi).ToString(), fnt, brsh,
                            new RectangleF(2, ly - 8, MARGIN - 4, 16), sf);
                    }
                }

                // 범례 (우하단)
                using (var fnt = new Font("Consolas", 7.5f))
                using (var brsh = new SolidBrush(Color.FromArgb(155, 175, 210)))
                {
                    int lx = BMP_SIZE - 78;
                    int ly = BMP_SIZE - 60;

                    using (var b = new SolidBrush(Color.FromArgb(72, 148, 255)))
                        g.FillRectangle(b, lx, ly, 10, 10);
                    g.DrawString("tile", fnt, brsh, lx + 13, ly - 1);

                    using (var b = new SolidBrush(Color.FromArgb(35, 40, 52)))
                        g.FillRectangle(b, lx, ly + 14, 10, 10);
                    using (var p = new Pen(Color.FromArgb(55, 62, 80)))
                        g.DrawRectangle(p, lx, ly + 14, 10, 10);
                    g.DrawString("empty", fnt, brsh, lx + 13, ly + 13);

                    using (var p = new Pen(Color.FromArgb(255, 210, 50), 1.5f))
                        g.DrawEllipse(p, lx, ly + 29, 10, 10);
                    g.DrawString("(0,0)", fnt, brsh, lx + 13, ly + 28);
                }

                // 하단 정보
                using (var fnt = new Font("Consolas", 8f))
                using (var brsh = new SolidBrush(Color.FromArgb(110, 135, 175)))
                using (var sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    string txt = string.Format("{0} tiles  [{1}~{2}, {3}~{4}]",
                        entries.Count, minGx, maxGx, minGy, maxGy);
                    g.DrawString(txt, fnt, brsh,
                        new RectangleF(0, BMP_SIZE - MARGIN + 2, BMP_SIZE, MARGIN - 4), sf);
                }
            }

            return bmp;
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes >= 1024 * 1024)
                return (bytes / (1024.0 * 1024.0)).ToString("F2") + " MB  (" + bytes.ToString("N0") + " bytes)";
            if (bytes >= 1024)
                return (bytes / 1024.0).ToString("F1") + " KB  (" + bytes.ToString("N0") + " bytes)";
            return bytes.ToString("N0") + " bytes";
        }

        private void InitializeComponent()
        {
            this.SuspendLayout();
            // 
            // FormPackInfo
            // 
            this.ClientSize = new System.Drawing.Size(284, 261);
            this.Name = "FormPackInfo";
            this.Load += new System.EventHandler(this.FormPackInfo_Load);
            this.ResumeLayout(false);

        }

        private void FormPackInfo_Load(object sender, EventArgs e)
        {

        }
    }
}