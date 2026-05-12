using Common;
using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace csgl3d
{
    public partial class FormRaw16Viewer : Form
    {
        private Raw16HeightmapViewer2 _viewer;
        private PictureBox _pictureBox;

        private Label _infoLabel;
        private Label _heightLabel;
        private Label _statsLabel;
        private ComboBox _colorModeCombo;
        private CheckBox _autoContrastCheck;

        private Point _lastMousePos;

        public FormRaw16Viewer(string filename)
        {
            InitializeWindow();
            _viewer = new Raw16HeightmapViewer2();

            if (!string.IsNullOrEmpty(filename) && File.Exists(filename))
                LoadFile(filename);
        }

        private void InitializeWindow()
        {
            Text = "RAW Viewer (elev / normal)";
            Width = 960;
            Height = 960;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(30, 30, 30);

            // ── 메인 레이아웃 ──────────────────────────────────
            TableLayoutPanel mainLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2
            };
            mainLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 100)); // 컨트롤 패널
            mainLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));  // 이미지

            // ── 컨트롤 패널 ───────────────────────────────────
            Panel controlPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.FromArgb(40, 40, 40)
            };

            // [행 1] 파일 로드 / 컬러모드 / 옵션 ─────────────
            Button loadButton = new Button
            {
                Text = "Load RAW File",
                Location = new Point(10, 10),
                Size = new Size(120, 30),
                BackColor = Color.FromArgb(70, 130, 180),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            loadButton.Click += OnLoadClick;

            Label colorLabel = new Label
            {
                Text = "Color:",
                Location = new Point(140, 14),
                Size = new Size(42, 22),
                ForeColor = Color.White
            };

            _colorModeCombo = new ComboBox
            {
                Location = new Point(183, 11),
                Size = new Size(110, 25),
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            _colorModeCombo.Items.AddRange(new object[] { "Grayscale", "Terrain", "Rainbow", "Heatmap" });
            _colorModeCombo.SelectedIndex = 2; // Rainbow
            _colorModeCombo.SelectedIndexChanged += OnColorModeChanged;

            _autoContrastCheck = new CheckBox
            {
                Text = "Auto Contrast",
                Location = new Point(303, 12),
                Size = new Size(115, 22),
                ForeColor = Color.White
            };
            _autoContrastCheck.CheckedChanged += OnAutoContrastChanged;

            Button refreshButton = new Button
            {
                Text = "Refresh",
                Location = new Point(426, 10),
                Size = new Size(70, 30),
                BackColor = Color.FromArgb(60, 60, 60),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            refreshButton.Click += (s, e) => RefreshImage();

            Button infoButton = new Button
            {
                Text = "Info",
                Location = new Point(504, 10),
                Size = new Size(60, 30),
                BackColor = Color.FromArgb(60, 60, 60),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            infoButton.Click += (s, e) => _viewer?.PrintInfo();

            // [행 2] 상태 라벨 ────────────────────────────────
            _infoLabel = new Label
            {
                Location = new Point(10, 52),
                Size = new Size(680, 18),
                ForeColor = Color.LightGray,
                Text = "파일을 로드하세요  (지원: tile_X_Y_rgb3u8_elev.raw / tile_X_Y_rgb3u8_normal.raw)"
            };

            _heightLabel = new Label
            {
                Location = new Point(10, 74),
                Size = new Size(680, 18),
                ForeColor = Color.Lime,
                Text = ""
            };

            _statsLabel = new Label
            {
                Location = new Point(700, 52),
                Size = new Size(250, 40),
                ForeColor = Color.Cyan,
                Text = ""
            };

            controlPanel.Controls.AddRange(new Control[]
            {
                loadButton, colorLabel, _colorModeCombo, _autoContrastCheck,
                refreshButton, infoButton,
                _infoLabel, _heightLabel, _statsLabel
            });

            // ── PictureBox ─────────────────────────────────
            _pictureBox = new PictureBox
            {
                Dock = DockStyle.Fill,
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = Color.Black
            };
            _pictureBox.MouseMove += OnMouseMove;
            _pictureBox.Paint += OnPictureBoxPaint;

            mainLayout.Controls.Add(controlPanel, 0, 0);
            mainLayout.Controls.Add(_pictureBox, 0, 1);
            Controls.Add(mainLayout);

            // 키 / 드래그 앤 드롭
            KeyPreview = true;
            KeyDown += OnKeyDown;
            AllowDrop = true;
            DragEnter += OnDragEnter;
            DragDrop += OnDragDrop;
        }

        // ─────────────────────────────────────────────────────────
        // 이벤트 핸들러
        // ─────────────────────────────────────────────────────────

        private void OnLoadClick(object sender, EventArgs e)
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "RAW 파일 열기 (tile_X_Y_rgb3u8_elev.raw / tile_X_Y_rgb3u8_normal.raw)";
                dialog.Filter = "RAW Files (*.raw)|*.raw|All Files (*.*)|*.*";

                if (dialog.ShowDialog() == DialogResult.OK)
                    LoadFile(dialog.FileName);
            }
        }

        private void LoadFile(string filePath)
        {
            if (!_viewer.LoadRaw16File(filePath))
            {
                _infoLabel.Text = $"로드 실패: {Path.GetFileName(filePath)}  " +
                                  "(파일명 형식 또는 크기 불일치)";
                return;
            }

            // ── UI 갱신 ───────────────────────────────────
            string formatTag = _viewer.IsElev ? "[elev]" : "[normal]";
            _infoLabel.Text = $"{formatTag}  {Path.GetFileName(filePath)}" +
                              $"  ({_viewer.Width}×{_viewer.Width})" +
                              $"  tile({_viewer.TileX}, {_viewer.TileY})";

            if (_viewer.IsElev)
            {
                _statsLabel.Text = $"{_viewer.MapboxMinElev:F1}m ~ {_viewer.MapboxMaxElev:F1}m";
                _colorModeCombo.Enabled = true;
                _autoContrastCheck.Enabled = false; // 이미 로드 시 정규화 완료
            }
            else // Normal
            {
                _statsLabel.Text = "NormalMap RGB8";
                _colorModeCombo.Enabled = false; // 노말맵은 컬러맵 의미 없음
                _autoContrastCheck.Enabled = false;
            }

            RefreshImage();

            // elev 로드 직후 Rainbow 자동 적용
            if (_viewer.IsElev)
            {
                Timer timer = new Timer { Interval = 400, Enabled = true };
                timer.Tick += (o, ee) =>
                {
                    _colorModeCombo.SelectedIndex = 2; // Rainbow
                    RefreshImage();
                    timer.Enabled = false;
                };
            }
        }

        private void RefreshImage()
        {
            if (!_viewer.IsLoaded) return;

            Cursor = Cursors.WaitCursor;

            _pictureBox.Image?.Dispose();
            _pictureBox.Image = null;
            _pictureBox.Image = _viewer.CreateResizedBitmap(_pictureBox.Width, _pictureBox.Height);

            Cursor = Cursors.Default;
        }

        private void OnColorModeChanged(object sender, EventArgs e)
        {
            _viewer.SetColorMode((Raw16HeightmapViewer2.ColorMode)_colorModeCombo.SelectedIndex);
            RefreshImage();
        }

        private void OnAutoContrastChanged(object sender, EventArgs e)
        {
            _viewer.ToggleAutoContrast();
            RefreshImage();
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (!_viewer.IsLoaded) return;

            _lastMousePos = e.Location;

            // PictureBox → 원본 좌표 변환
            float scaleX = (float)_viewer.Width / _pictureBox.Width;
            float scaleY = (float)_viewer.Width / _pictureBox.Height;
            int x = (int)(e.X * scaleX);
            int y = (int)(e.Y * scaleY);

            if (_viewer.IsNormalMap)
            {
                Color? c = _viewer.GetRgbAt(x, y);
                if (c.HasValue)
                    _heightLabel.Text = $"Pos: ({x}, {y})  |  R:{c.Value.R}  G:{c.Value.G}  B:{c.Value.B}";
            }
            else // Elev
            {
                float? elev = _viewer.GetElevationAt(x, y);
                Color? c = _viewer.GetRgbAt(x, y);
                if (elev.HasValue && c.HasValue)
                    _heightLabel.Text = $"Pos: ({x}, {y})  |  Elev: {elev.Value:F1}m" +
                                        $"  |  RGB: ({c.Value.R}, {c.Value.G}, {c.Value.B})";
            }

            _pictureBox.Invalidate();
        }

        private void OnPictureBoxPaint(object sender, PaintEventArgs e)
        {
            if (_viewer.IsLoaded && _pictureBox.ClientRectangle.Contains(_lastMousePos))
            {
                using (Pen pen = new Pen(Color.Red, 1))
                {
                    e.Graphics.DrawLine(pen, _lastMousePos.X, 0, _lastMousePos.X, _pictureBox.Height);
                    e.Graphics.DrawLine(pen, 0, _lastMousePos.Y, _pictureBox.Width, _lastMousePos.Y);
                }
            }
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.KeyCode)
            {
                case Keys.R: RefreshImage(); break;
                case Keys.I: _viewer?.PrintInfo(); break;
                case Keys.D1: _colorModeCombo.SelectedIndex = 0; break;
                case Keys.D2: _colorModeCombo.SelectedIndex = 1; break;
                case Keys.D3: _colorModeCombo.SelectedIndex = 2; break;
                case Keys.D4: _colorModeCombo.SelectedIndex = 3; break;
                case Keys.Escape: Close(); break;
            }
        }

        private void OnDragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
                e.Effect = DragDropEffects.Copy;
        }

        private void OnDragDrop(object sender, DragEventArgs e)
        {
            string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (files.Length > 0) LoadFile(files[0]);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            _pictureBox.Image?.Dispose();
        }

        private void FormRaw16Viewer_Load(object sender, EventArgs e) { }

        private void FormRaw16Viewer_Load_1(object sender, EventArgs e)
        {

        }
    }
}