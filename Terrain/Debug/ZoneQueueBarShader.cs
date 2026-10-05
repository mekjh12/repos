using Common;
using OpenGL;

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
        private const int COLOR_REQUEST_NORM = 2; // 노랑
        private const int COLOR_UPLOAD_HIGH = 3; // 초록
        private const int COLOR_UPLOAD_NORM = 4; // 연두

        // ── 유니폼 로케이션 ───────────────────────────────────────
        private int loc_origin;
        private int loc_barSize;
        private int loc_barGap;
        private int loc_maxValue;
        private int[] loc_values = new int[4];
        private int[] loc_colors = new int[4];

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

            for (int i = 0; i < 4; i++)
            {
                loc_values[i] = GetUniformLocation($"uValues[{i}]");
                loc_colors[i] = GetUniformLocation($"uColors[{i}]");
            }
        }

        /// <summary>
        /// 큐 현황을 GPU 에 올리고 풀스크린 쿼드로 렌더링한다.
        /// </summary>
        public void Render(
            ZoneStreamer streamer,
            uint quadVao,
            float x, float y,
            float barW = 160f,
            float barH = 14f,
            float gap = 5f,
            int maxValue = 40)
        {
            Bind();

            Gl.Uniform2(loc_origin, x, y);
            Gl.Uniform2(loc_barSize, barW, barH);
            Gl.Uniform1(loc_barGap, gap);
            Gl.Uniform1(loc_maxValue, maxValue);

            // 값
            Gl.Uniform1(loc_values[0], streamer.RequestQueueHighCount);
            Gl.Uniform1(loc_values[1], streamer.RequestQueueNormalCount);
            Gl.Uniform1(loc_values[2], streamer.UploadQueueHighCount);
            Gl.Uniform1(loc_values[3], streamer.UploadQueueNormalCount);

            // 색상
            Gl.Uniform1(loc_colors[0], COLOR_REQUEST_HIGH);
            Gl.Uniform1(loc_colors[1], COLOR_REQUEST_NORM);
            Gl.Uniform1(loc_colors[2], COLOR_UPLOAD_HIGH);
            Gl.Uniform1(loc_colors[3], COLOR_UPLOAD_NORM);

            Gl.BindVertexArray(quadVao);
            Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);
            Gl.BindVertexArray(0);

            Unbind();
        }
    }
}