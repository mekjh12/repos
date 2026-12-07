using OpenGL;
using System;
using System.Text;

namespace Physics.Rendering
{
    /// <summary>
    /// 물리 디버그·강체용 색 셰이더. G-buffer 3개 출력(알베도 / 법선+셰이딩모델 / 선형 깊이)에 쓴다.
    /// 조명은 지연 패스가 하므로 여기서는 음영을 곱하지 않는다.
    /// </summary>
    public class ColorShader : IDisposable
    {
        const string VERTEX = @"#version 330 core
layout(location = 0) in vec3 position;
uniform mat4 viewProj;
uniform mat4 model;
out vec3 worldPos;
out float viewZ;
void main()
{
    vec4 w = model * vec4(position, 1.0);
    worldPos = w.xyz;
    gl_Position = viewProj * w;
    viewZ = gl_Position.w;
}";
        // G-buffer 기록 규약은 Shader/DeferredShader/inc_gbuffer.glsl 과 같아야 한다. (이 프로젝트는 include 를 못 써서 필요한 부분만 복사)
        //   location 0 : RGBA8   알베도
        //   location 1 : RGB10A2 RG = 팔면체 법선, B = 모델별 값(불투명은 0), A = 셰이딩 모델 / 3  (GM_OPAQUE = 1)
        //   location 2 : R32F    선형 깊이 = viewZ / 100000  (viewZ = gl_Position.w)
        // 면의 법선은 화면 미분으로 구한다. 선·점처럼 면이 없으면 위쪽 법선으로 대체한다.
        // 주의: GLSL 문자열 안에는 한글을 쓰지 않는다.
        const string FRAGMENT = @"#version 330 core
in vec3 worldPos;
in float viewZ;
uniform vec3 color;
layout(location = 0) out vec4 gAlbedo;
layout(location = 1) out vec4 gNormal;
layout(location = 2) out float gDepth;

const int GM_OPAQUE = 1;
const float GBUF_DEPTH_SCALE = 100000.0;

vec2 GBufOctEncode(vec3 n)
{
    n /= (abs(n.x) + abs(n.y) + abs(n.z));
    vec2 e = n.xy;
    if (n.z < 0.0)
        e = (1.0 - abs(e.yx)) * vec2(n.x >= 0.0 ? 1.0 : -1.0, n.y >= 0.0 ? 1.0 : -1.0);
    return e * 0.5 + 0.5;
}

vec4 GBufPackNormal(vec3 n, int model, float param)
{
    return vec4(GBufOctEncode(n), clamp(param, 0.0, 1.0), float(model) / 3.0);
}

void main()
{
    vec3 n = cross(dFdx(worldPos), dFdy(worldPos));
    float len = length(n);
    if (len > 0.000001)
        n = n / len;
    else
        n = vec3(0.0, 0.0, 1.0);

    gAlbedo = vec4(color, 1.0);
    gNormal = GBufPackNormal(n, GM_OPAQUE, 0.0);
    gDepth  = viewZ / GBUF_DEPTH_SCALE;
}";

        readonly uint _program;
        readonly int _viewProj;
        readonly int _model;
        readonly int _color;

        public ColorShader()
        {
            uint vs = Compile(ShaderType.VertexShader, VERTEX);
            uint fs = Compile(ShaderType.FragmentShader, FRAGMENT);

            _program = Gl.CreateProgram();
            Gl.AttachShader(_program, vs);
            Gl.AttachShader(_program, fs);
            Gl.LinkProgram(_program);
            Gl.DeleteShader(vs);
            Gl.DeleteShader(fs);

            Gl.GetProgram(_program, ProgramProperty.LinkStatus, out int ok);
            if (ok == 0) throw new InvalidOperationException("셰이더 링크 실패");

            _viewProj = Gl.GetUniformLocation(_program, "viewProj");
            _model = Gl.GetUniformLocation(_program, "model");
            _color = Gl.GetUniformLocation(_program, "color");
        }

        public void Bind() => Gl.UseProgram(_program);

        public void Unbind() => Gl.UseProgram(0);

        public void LoadViewProj(Matrix4x4f m) => Gl.UniformMatrix4f(_viewProj, 1, false, m);

        public void LoadModel(Matrix4x4f m) => Gl.UniformMatrix4f(_model, 1, false, m);

        public void LoadColor(Vertex3f c) => Gl.Uniform3(_color, c.x, c.y, c.z);

        public void Dispose() => Gl.DeleteProgram(_program);

        static uint Compile(ShaderType type, string source)
        {
            uint shader = Gl.CreateShader(type);
            Gl.ShaderSource(shader, new[] { source });
            Gl.CompileShader(shader);

            Gl.GetShader(shader, ShaderParameterName.CompileStatus, out int ok);
            if (ok == 0)
            {
                var log = new StringBuilder(1024);
                Gl.GetShaderInfoLog(shader, 1024, out _, log);
                throw new InvalidOperationException($"{type} 컴파일 실패: {log}");
            }
            return shader;
        }
    }
}