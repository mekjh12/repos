using System;
using System.Drawing;
using System.Windows.Forms;

namespace csgl3d
{
    /// <summary>
    /// 지형 셰이더의 smoothstep(edge0, edge1, slope) 두 값을 실시간 조절하는 다이얼로그.
    /// </summary>
    public class FormSlopeBlend : Form
    {
        // ─── 공개 속성 (셰이더에 전달할 값) ──────────────────────
        public float Edge0 { get; private set; } = 0.50f;
        public float Edge1 { get; private set; } = 0.70f;

        // ─── 값 변경 이벤트 ───────────────────────────────────────
        public event EventHandler ValuesChanged;

        // ─── 컨트롤 ───────────────────────────────────────────────
        private TrackBar _tbEdge0;
        private TrackBar _tbEdge1;
        private Label _lblEdge0Value;
        private Label _lblEdge1Value;
        private Panel _previewPanel;   // smoothstep 커브 미리보기

        public FormSlopeBlend()
        {
            Text = "Slope Blend  —  smoothstep(edge0, edge1, slope)";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            ShowInTaskbar = true;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(30, 200);
            ClientSize = new Size(380, 260);
            BackColor = Color.FromArgb(30, 30, 30);
            ForeColor = Color.FromArgb(220, 220, 220);
            Font = new Font("Segoe UI", 9.5f);

            FormClosing += (s, e) => { e.Cancel = true; Hide(); };

            BuildUI();
        }

        // ─── UI 구성 ──────────────────────────────────────────────
        private void BuildUI()
        {
            int leftX = 16;
            int labelW = 58;
            int trackX = leftX + labelW + 4;
            int trackW = 230;
            int valX = trackX + trackW + 6;

            // ── Edge0 ──
            var lblE0 = MakeLabel("edge0", leftX, 24);

            _tbEdge0 = new TrackBar
            {
                Location = new Point(trackX, 18),
                Size = new Size(trackW, 36),
                Minimum = 0,
                Maximum = 100,
                Value = (int)(Edge0 * 100),
                TickStyle = TickStyle.None,
                BackColor = BackColor,
            };

            _lblEdge0Value = MakeValueLabel(Edge0.ToString("F2"), valX, 24);

            _tbEdge0.ValueChanged += (s, e) =>
            {
                float v = _tbEdge0.Value / 100f;

                // edge0은 edge1보다 클 수 없다
                if (v > Edge1)
                {
                    _tbEdge0.Value = (int)(Edge1 * 100);
                    return;
                }

                Edge0 = v;
                _lblEdge0Value.Text = v.ToString("F2");
                RefreshPreview();
                ValuesChanged?.Invoke(this, EventArgs.Empty);
            };

            // ── Edge1 ──
            var lblE1 = MakeLabel("edge1", leftX, 80);

            _tbEdge1 = new TrackBar
            {
                Location = new Point(trackX, 74),
                Size = new Size(trackW, 36),
                Minimum = 0,
                Maximum = 100,
                Value = (int)(Edge1 * 100),
                TickStyle = TickStyle.None,
                BackColor = BackColor,
            };

            _lblEdge1Value = MakeValueLabel(Edge1.ToString("F2"), valX, 80);

            _tbEdge1.ValueChanged += (s, e) =>
            {
                float v = _tbEdge1.Value / 100f;

                // edge1은 edge0보다 작을 수 없다
                if (v < Edge0)
                {
                    _tbEdge1.Value = (int)(Edge0 * 100);
                    return;
                }

                Edge1 = v;
                _lblEdge1Value.Text = v.ToString("F2");
                RefreshPreview();
                ValuesChanged?.Invoke(this, EventArgs.Empty);
            };

            // ── 힌트 ──
            var hint = new Label
            {
                Text = "slope:  0 = 평지  ·  1 = 수직 절벽       바위 텍스처 시작(edge0) → 완전 전환(edge1)",
                Location = new Point(leftX, 112),
                Size = new Size(350, 32),
                ForeColor = Color.FromArgb(130, 150, 180),
                Font = new Font("Segoe UI", 8f),
            };

            // ── smoothstep 커브 미리보기 패널 ──
            _previewPanel = new Panel
            {
                Location = new Point(leftX, 148),
                Size = new Size(348, 88),
                BorderStyle = BorderStyle.None,
                BackColor = Color.FromArgb(20, 20, 20),
            };
            _previewPanel.Paint += PreviewPanel_Paint;

            // ── 리셋 버튼 ──
            var btnReset = new Button
            {
                Text = "기본값 (0.50 / 0.70)",
                Location = new Point(leftX, 244),  // 패널 하단에 여유 없으니 패널 안에 못 넣음
                Size = new Size(160, 26),
                BackColor = Color.FromArgb(55, 55, 55),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
            };
            btnReset.FlatAppearance.BorderColor = Color.FromArgb(90, 90, 90);
            btnReset.Click += (s, e) =>
            {
                _tbEdge0.Value = 50;
                _tbEdge1.Value = 70;
            };

            // ── 컨트롤 추가 ──
            Controls.AddRange(new Control[]
            {
                lblE0, _tbEdge0, _lblEdge0Value,
                lblE1, _tbEdge1, _lblEdge1Value,
                hint,
                _previewPanel,
                btnReset,
            });

            // ClientSize 높이 조정 (버튼까지)
            ClientSize = new Size(380, 278);
        }

        // ─── 헬퍼 ─────────────────────────────────────────────────
        private Label MakeLabel(string text, int x, int y) => new Label
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(58, 22),
            ForeColor = Color.FromArgb(160, 200, 255),
            Font = new Font("Consolas", 9.5f, FontStyle.Bold),
            TextAlign = ContentAlignment.MiddleLeft,
        };

        private Label MakeValueLabel(string text, int x, int y) => new Label
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(46, 22),
            ForeColor = Color.FromArgb(255, 200, 80),
            Font = new Font("Consolas", 9.5f),
            TextAlign = ContentAlignment.MiddleRight,
        };

        // ─── smoothstep 커브 미리보기 ────────────────────────────
        private void RefreshPreview() => _previewPanel.Invalidate();

        private void PreviewPanel_Paint(object sender, PaintEventArgs e)
        {
            var g = e.Graphics;
            var rc = _previewPanel.ClientRectangle;
            int pad = 10;
            int w = rc.Width - pad * 2;
            int h = rc.Height - pad * 2;

            g.Clear(Color.FromArgb(20, 20, 20));

            // 격자
            using (var gridPen = new Pen(Color.FromArgb(45, 45, 45)))
            {
                for (int i = 1; i < 4; i++)
                {
                    int gx = pad + w * i / 4;
                    int gy = pad + h * i / 4;
                    g.DrawLine(gridPen, gx, pad, gx, pad + h);
                    g.DrawLine(gridPen, pad, gy, pad + w, gy);
                }
            }

            // edge0 / edge1 수직선
            int xE0 = pad + (int)(Edge0 * w);
            int xE1 = pad + (int)(Edge1 * w);

            using (var edgePen0 = new Pen(Color.FromArgb(80, 140, 255), 1) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash })
            {
                g.DrawLine(edgePen0, xE0, pad, xE0, pad + h);
            }

            using (var edgePen1 = new Pen(Color.FromArgb(255, 140, 60), 1) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash })
            {
                g.DrawLine(edgePen1, xE1, pad, xE1, pad + h);
            }

            // edge0 / edge1 레이블
            using (var smallFont = new Font("Consolas", 7.5f))
            {
                g.DrawString(string.Format("e0={0:F2}", Edge0), smallFont, Brushes.CornflowerBlue, xE0 + 2, pad);
                g.DrawString(string.Format("e1={0:F2}", Edge1), smallFont, Brushes.Orange, xE1 + 2, pad);
            }

            // smoothstep 커브
            const int steps = 200;
            var points = new PointF[steps];
            for (int i = 0; i < steps; i++)
            {
                float slope = i / (float)(steps - 1);
                float val = Smoothstep(Edge0, Edge1, slope);
                points[i] = new PointF(
                    pad + slope * w,
                    pad + h - val * h);
            }

            using (var curvePen = new Pen(Color.FromArgb(100, 220, 120), 2f))
            {
                g.DrawLines(curvePen, points);
            }

            // 축 레이블
            using (var axisFont = new Font("Segoe UI", 7.5f))
            {
                g.DrawString("slope ->", axisFont, Brushes.Gray, pad, pad + h + 1);
                g.DrawString("0", axisFont, Brushes.Gray, pad - 4, pad + h - 12);
                g.DrawString("1", axisFont, Brushes.Gray, pad + w - 6, pad + h - 12);
                g.DrawString("slopeBlend ^", axisFont, Brushes.Gray, pad, pad - 2);
            }
        }

        /// <summary>GLSL smoothstep와 동일한 C# 구현</summary>
        private static float Smoothstep(float edge0, float edge1, float x)
        {
            if (edge0 >= edge1) return x <= edge0 ? 0f : 1f;
            float t = Math.Max(0f, Math.Min(1f, (x - edge0) / (edge1 - edge0)));
            return t * t * (3f - 2f * t);
        }

        private void InitializeComponent()
        {
            this.SuspendLayout();
            // 
            // FormSlopeBlend
            // 
            this.ClientSize = new System.Drawing.Size(431, 442);
            this.Name = "FormSlopeBlend";
            this.Load += new System.EventHandler(this.FormSlopeBlend_Load);
            this.ResumeLayout(false);

        }

        private void FormSlopeBlend_Load(object sender, EventArgs e)
        {

        }
    }
}