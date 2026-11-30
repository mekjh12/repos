using Common;
using OpenGL;
using System;
using System.Xml.Linq;

namespace Shader
{
    /// <summary>
    /// 캐스케이드 섀도맵(깊이 Texture2DArray)을 화면에 보여 주는 디버그 셰이더.
    /// G-버퍼 4분할 보기처럼 4개 레이어를 2×2 로 나눠 그리거나, 한 레이어만 전체 화면으로 그린다.
    ///
    ///  - 분할 보기 : 왼쪽 위 = 캐스케이드 0, 오른쪽 위 = 1, 왼쪽 아래 = 2, 오른쪽 아래 = 3
    ///    (칸마다 캐스케이드 색 테두리: 빨강 / 초록 / 파랑 / 노랑 — 디퍼드 B 키 1번 모드와 같은 색)
    ///  - 깊이 값은 광원 공간 깊이를 [0,1] 로 정규화한 값 그대로 회색조로 보인다.
    ///    아무것도 안 그려진 텍셀(1.0)은 어두운 청회색으로 구분해 보인다.
    ///  - 존재하지 않는 레이어(캐스케이드 수보다 큰 번호)는 짙은 회색.
    ///
    /// 파일 : Shader/DeferredShader/shadow_debug.frag (풀스크린 쿼드는 dummy.vert + post.gs.glsl 재사용)
    /// 사용 : Draw(shadowMap.Texture, shadowMap.Layers, width, height, singleLayer: -1)
    /// </summary>
    public class ShadowMapDebugShader : ShaderProgramBase
    {
        const string VERTEX_FILE = @"\Shader\DeferredShader\dummy.vert";
        const string GEOMETRY_FILE = @"\Shader\DeferredShader\post.gs.glsl";
        const string FRAGMENT_FILE = @"\Shader\DeferredShader\shadow_debug.frag";

        // GL_NONE / GL_COMPARE_REF_TO_TEXTURE (OpenGL.Net 에는 deprecated 이름만 있어 값으로 쓴다)
        private const int COMPARE_NONE = 0;
        private const int COMPARE_REF_TO_TEXTURE = 0x884E;

        private int loc_gShadowArray;
        private int loc_uLayerCount;
        private int loc_uSingleLayer;

        private uint _vao;

        public ShadowMapDebugShader(string projectPath) : base()
        {
            _name = this.GetType().Name;
            VertFileName = projectPath + VERTEX_FILE;
            GeomFileName = projectPath + GEOMETRY_FILE;
            FragFileName = projectPath + FRAGMENT_FILE;
            InitCompileShader();
            _vao = Gl.GenVertexArray();
        }

        protected override void GetAllUniformLocations()
        {
            loc_gShadowArray = GetUniformLocation("gShadowArray");
            loc_uLayerCount = GetUniformLocation("uLayerCount");
            loc_uSingleLayer = GetUniformLocation("uSingleLayer");
        }

        protected override void BindAttributes() { }

        /// <summary>
        /// 섀도맵을 화면(기본 프레임버퍼)에 그린다.
        /// </summary>
        /// <param name="shadowMapArray">깊이 Texture2DArray (비교 모드가 켜져 있어도 된다 — 그리는 동안만 끈다)</param>
        /// <param name="layerCount">유효한 캐스케이드 수</param>
        /// <param name="singleLayer">-1 이면 2×2 분할, 0 이상이면 그 레이어 전체 화면</param>
        public void Draw(uint shadowMapArray, int layerCount, int width, int height, int singleLayer)
        {
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            Gl.Viewport(0, 0, width, height);
            Gl.Disable(EnableCap.DepthTest);
            Gl.Disable(EnableCap.CullFace);
            Gl.Disable(EnableCap.Blend);
            Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);

            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2dArray, shadowMapArray);

            // 일반 sampler2DArray 로 읽으려면 비교 모드를 꺼야 한다 (끄지 않으면 결과가 정의되지 않는다)
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureCompareMode, COMPARE_NONE);
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);

            Bind();
            LoadUniform1i(loc_gShadowArray, 0);
            LoadUniform1i(loc_uLayerCount, layerCount);
            LoadUniform1i(loc_uSingleLayer, singleLayer);

            Gl.BindVertexArray(_vao);
            Gl.DrawArrays(PrimitiveType.Points, 0, 1);
            Gl.BindVertexArray(0);
            Unbind();

            // 샘플링용 상태로 되돌린다
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureCompareMode, COMPARE_REF_TO_TEXTURE);
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            Gl.BindTexture(TextureTarget.Texture2dArray, 0);
        }

        public override void Dispose()
        {
            if (_vao != 0)
            {
                Gl.DeleteVertexArrays(_vao);
                _vao = 0;
            }
            base.Dispose();
        }
    }
}