using OpenGL;
using System;
using System.Text;

namespace Physics.Rendering
{
    public class ColorShader : IDisposable
    {
        const string VERTEX = @"#version 330 core
layout(location = 0) in vec3 position;
uniform mat4 viewProj;
uniform mat4 model;
out vec3 worldPos;
void main()
{
    vec4 w = model * vec4(position, 1.0);
    worldPos = w.xyz;
    gl_Position = viewProj * w;
}";

        // 면의 법선을 화면 미분으로 구해 간단한 음영을 준다.
        const string FRAGMENT = @"#version 330 core
in vec3 worldPos;
uniform vec3 color;
out vec4 fragColor;
void main()
{
    vec3 n = normalize(cross(dFdx(worldPos), dFdy(worldPos)));
    float light = 0.4 + 0.6 * abs(dot(n, normalize(vec3(0.4, 0.3, 0.85))));
    fragColor = vec4(color * light, 1.0);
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

        public void Bind() => Gl.UseProgram(_program);

        public void Unbind() => Gl.UseProgram(0);

        public void LoadViewProj(Matrix4x4f m) => Gl.UniformMatrix4f(_viewProj, 1, false, m);

        public void LoadModel(Matrix4x4f m) => Gl.UniformMatrix4f(_model, 1, false, m);

        public void LoadColor(Vertex3f c) => Gl.Uniform3(_color, c.x, c.y, c.z);

        public void Dispose() => Gl.DeleteProgram(_program);
    }
}