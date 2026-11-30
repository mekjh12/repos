using Common;
using OpenGL;
using System;

namespace Shader
{
    /// <summary>
    /// 섀도맵 합치기 셰이더. 작업 레이어(정적 1장 + 동적 묶음 N장)의 깊이를 min 으로 합쳐
    /// 지금 바인딩된 FBO(최종 캐스케이드 레이어)에 쓴다.
    ///
    /// 파일 : Shader/DeferredShader/shadow_combine.frag (풀스크린 쿼드는 dummy.vert + post.gs.glsl 재사용)
    /// 사용 : FBO 바인딩 + 뷰포트 + DepthTest 켬 + DepthMask 켬 + DepthFunc ALWAYS 인 상태에서
    ///        Draw(workTexture, staticLayer, groupFirstLayer, groupCount)
    /// </summary>
    public class ShadowCombineShader : ShaderProgramBase
    {
        const string VERTEX_FILE = @"\Shader\DeferredShader\dummy.vert";
        const string GEOMETRY_FILE = @"\Shader\DeferredShader\post.gs.glsl";
        const string FRAGMENT_FILE = @"\Shader\DeferredShader\shadow_combine.frag";

        private int loc_uWorkArray;
        private int loc_uStaticLayer;
        private int loc_uGroupFirst;
        private int loc_uGroupCount;

        private uint _vao;

        public ShadowCombineShader(string projectPath) : base()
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
            loc_uWorkArray = GetUniformLocation("uWorkArray");
            loc_uStaticLayer = GetUniformLocation("uStaticLayer");
            loc_uGroupFirst = GetUniformLocation("uGroupFirst");
            loc_uGroupCount = GetUniformLocation("uGroupCount");
        }

        protected override void BindAttributes() { }

        /// <summary>작업 레이어를 합쳐 현재 FBO 에 깊이로 쓴다.</summary>
        public void Draw(uint workTexture, int staticLayer, int groupFirstLayer, int groupCount)
        {
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2dArray, workTexture);

            Bind();
            LoadUniform1i(loc_uWorkArray, 0);
            LoadUniform1i(loc_uStaticLayer, staticLayer);
            LoadUniform1i(loc_uGroupFirst, groupFirstLayer);
            LoadUniform1i(loc_uGroupCount, groupCount);

            Gl.BindVertexArray(_vao);
            Gl.DrawArrays(PrimitiveType.Points, 0, 1);
            Gl.BindVertexArray(0);
            Unbind();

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