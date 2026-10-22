using Common;
using OpenGL;

namespace Terrain
{
    /// <summary>
    /// CellAABB 를 3D 박스(6면)로 시각화하는 디버그 셰이더.
    ///
    /// 색상 코드:
    ///   마젠타 : HiZ 텍스처 미바인딩
    ///   빨강   : layerIndex 범위 밖 (invalid)
    ///   파랑   : HiZ 컬링 대상 (렌더에서 안 그려지는 셀)
    ///   초록   : HiZ 통과
    ///   노랑   : HiZ 플래그 OFF
    /// </summary>
    public class TerrainCellShader : ShaderProgramBase, IRenderShader
    {
        private const string VERT = @"\Terrain\GpuShader\terrain_mid.vert";   // 기존 공유
        private const string TCS = @"\Terrain\GpuShader\terrain_cell.tcs";
        private const string TES = @"\Terrain\GpuShader\terrain_cell.tes";
        private const string GEOM = @"\Terrain\GpuShader\terrain_cell.geom";
        private const string FRAG = @"\Terrain\GpuShader\terrain_cell.frag";

        private int _locUseCellHiZCulling;
        private int _locMinTileX;
        private int _locMinTileY;
        private int _locViewProj;
        private int _locView;
        private int _locDepthRange;
        private int _locHiZMipCount;
        private int _locAlpha;
        private readonly int[] _locHiZMaps = new int[16];

        public TerrainCellShader(string projectPath) : base()
        {
            _name = GetType().Name;
            VertFileName = projectPath + VERT;
            TcsFileName = projectPath + TCS;
            TesFileName = projectPath + TES;
            GeomFileName = projectPath + GEOM;  // 지오메트리 셰이더 추가
            FragFileName = projectPath + FRAG;
            InitCompileShader();
        }

        protected override void BindAttributes()
            => BindAttribute(0, "aPos");

        protected override void GetAllUniformLocations()
        {
            _locUseCellHiZCulling = GetUniformLocation("uUseCellHiZCulling");
            _locMinTileX = GetUniformLocation("uMinTileX");
            _locMinTileY = GetUniformLocation("uMinTileY");
            _locViewProj = GetUniformLocation("uViewProj");
            _locView = GetUniformLocation("uView");
            _locDepthRange = GetUniformLocation("uDepthRange");
            _locHiZMipCount = GetUniformLocation("uHiZMipCount");
            _locAlpha = GetUniformLocation("uAlpha");

            for (int i = 0; i < 16; i++)
                _locHiZMaps[i] = GetUniformLocation($"uHiZMaps[{i}]");
        }

        public void LoadUseCellHiZCulling(bool use)
            => LoadUniform1i(_locUseCellHiZCulling, use ? 1 : 0);

        public void LoadMinTile(int minTileX, int minTileY)
        {
            LoadUniform1i(_locMinTileX, minTileX);
            LoadUniform1i(_locMinTileY, minTileY);
        }

        public void LoadViewProj(Matrix4x4f viewProj)
            => LoadUniformMatrix4(_locViewProj, viewProj);

        public void LoadView(Matrix4x4f view)
            => LoadUniformMatrix4(_locView, view);

        public void LoadDepthRange(float depthRange)
            => LoadUniform1f(_locDepthRange, depthRange);

        public void LoadHiZMipCount(int count)
            => LoadUniform1i(_locHiZMipCount, count);

        public void LoadHiZMaps(int baseUnit, int count)
        {
            for (int i = 0; i < count && i < 16; i++)
                if (_locHiZMaps[i] >= 0)
                    LoadUniform1i(_locHiZMaps[i], baseUnit + i);
        }

        /// <param name="alpha">박스 투명도 (0~1, 기본 0.4)</param>
        public void LoadAlpha(float alpha)
            => LoadUniform1f(_locAlpha, alpha);
    }
}