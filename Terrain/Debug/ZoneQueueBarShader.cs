using Common;
using OpenGL;
using System;

namespace Terrain.Loader2
{
    /// <summary>
    /// ZoneStreamer ConcurrentQueue 현황을 막대그래프로 시각화하는 셰이더.
    /// ZoneStreamer 가 직접 소유하고 렌더링한다.
    /// </summary>
    public class ZoneQueueBarShader : ShaderProgramBase
    {
        const string VERTEX_FILE = @"\Terrain\Debug\queue_bar.vert";
        const string FRAGMENT_FILE = @"\Terrain\Debug\queue_bar.frag";

        // ── 색상 인덱스 ───────────────────────────────────────────
        private const int COLOR_REQUEST_HIGH = 1; // 주황
        private const int COLOR_UPLOAD_HIGH = 2; // 초록
        private const int COLOR_RETIRING = 3; // 빨강

        // ── 유니폼 로케이션 ───────────────────────────────────────
        private int loc_origin;
        private int loc_barSize;
        private int loc_barGap;
        private int loc_maxValue;
        private int[] loc_values = new int[3];
        private int[] loc_colors = new int[3];

        public ZoneQueueBarShader(string projectPath) : base()
        {
            _name = this.GetType().Name;
            VertFileName = projectPath + VERTEX_FILE;
            FragFileName = projectPath + FRAGMENT_FILE;
            InitCompileShader();
        }

        protected override void BindAttributes()
        {
            base.BindAttribute(0, "position");
            base.BindAttribute(1, "texCoord");
        }

        protected override void GetAllUniformLocations()
        {
            loc_origin = GetUniformLocation("uOrigin");
            loc_barSize = GetUniformLocation("uBarSize");
            loc_barGap = GetUniformLocation("uBarGap");
            loc_maxValue = GetUniformLocation("uMaxValue");

            for (int i = 0; i < 3; i++)
            {
                loc_values[i] = GetUniformLocation($"uValues[{i}]");
                loc_colors[i] = GetUniformLocation($"uColors[{i}]");
            }
        }

        public void Render(
            ZoneStreamer streamer,
            uint quadVao,
            float x, float y,
            float barW = 160f,
            float barH = 14f,
            float gap = 5f,
            int maxValue = 49)
        {
            Bind();

            Gl.Uniform2(loc_origin, x, y);
            Gl.Uniform2(loc_barSize, barW, barH);
            Gl.Uniform1(loc_barGap, gap);
            Gl.Uniform1(loc_maxValue, maxValue);

            Gl.Uniform1(loc_values[0], streamer.RetiringCount);
            Gl.Uniform1(loc_values[1], streamer.UploadQueueCount);
            Gl.Uniform1(loc_values[2], streamer.PendingLoadsCount);

            Gl.Uniform1(loc_colors[0], COLOR_RETIRING);     // 빨강  Retiring
            Gl.Uniform1(loc_colors[1], COLOR_REQUEST_HIGH); // 주황  UploadQueue
            Gl.Uniform1(loc_colors[2], COLOR_UPLOAD_HIGH);  // 초록  PendingLoads

            Gl.Disable(EnableCap.DepthTest);
            Gl.Enable(EnableCap.Blend);
            Gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

            Gl.BindVertexArray(quadVao);
            Gl.DrawElements(PrimitiveType.Triangles, 6, DrawElementsType.UnsignedInt, IntPtr.Zero);
            Gl.BindVertexArray(0);

            Gl.Disable(EnableCap.Blend);
            Gl.Enable(EnableCap.DepthTest);

            Unbind();
        }
    }
}