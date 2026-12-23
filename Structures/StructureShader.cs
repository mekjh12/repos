using OpenGL;
using System;
using System.Text;

namespace Structures
{
    /// <summary>
    /// # 구조물 셰이더 (StructureShader)
    /// 꼭짓점 색 또는 재질 텍스처를 G-버퍼에 기록한다. 조명은 지연 패스가 한다
    ///
    /// - 꼭짓점: 위치(0), 색(1), 법선(2), 접선(3), 재질(4: 번호, 텍스처를 미는 거리 가로, 세로)
    /// - 재질 번호가 0 이상이면 텍스처 배열의 색과 법선을 쓴다 (꼭짓점 색을 곱한다). 음수이면 꼭짓점 색만 쓴다
    /// - `tint` 의 a 만큼 색을 `tint` 쪽으로 섞는다 (미리보기, 기초)
    ///
    /// ## 텍스처 좌표
    /// 꼭짓점에 UV 를 두지 않고 미터 단위 위치에서 구한다. 한 변 `TEXTURE_SIZE` 미터마다 반복된다
    /// - 가로 = 접선 방향, 세로 = 위에서 아래로. 가로는 조각의 가운데, 세로는 `LoadTextureSpace` 가 정한 높이가 기준이다
    /// - 늘여 그리는 기초도 미터로 바꾼 뒤에 구하므로 무늬의 크기가 같다
    /// - 재질의 뒤 두 값(m)만큼 민다. 휜 지붕의 기와 줄을 잇는 데 쓴다
    ///
    /// ---
    /// > G-버퍼 기록 규약은 `Physics.Rendering.ColorShader` 와 같다 (inc_gbuffer.glsl 에서 필요한 부분만 복사)
    /// TODO: 시차 (색 배열의 A 에 높이가 들어 있다)
    /// </summary>
    public sealed class StructureShader : IDisposable
    {
        // 주의: GLSL 문자열 안에는 한글을 쓰지 않는다.
        private const string VERTEX = @"#version 330 core
layout(location = 0) in vec3 position;
layout(location = 1) in vec3 color;
layout(location = 2) in vec3 normal;
layout(location = 3) in vec3 tangent;
layout(location = 4) in vec3 material;
uniform mat4 viewProj;
uniform mat4 model;
uniform vec4 textureSpace;
uniform float layerOverride;
out vec3 worldPos;
out vec3 vertColor;
out vec3 vertNormal;
out vec3 vertTangent;
out vec2 uv;
out float viewZ;
flat out float vertLayer;

const float TEXTURE_SIZE = 2.4;

void main()
{
    vec3 meters = position * textureSpace.xyz + vec3(0.0, 0.0, textureSpace.w);
    uv = (vec2(dot(meters, tangent), -dot(meters, cross(normal, tangent))) + material.yz) / TEXTURE_SIZE;
    vertLayer = layerOverride >= 0.0 ? layerOverride : material.x;
    vertNormal = mat3(model) * normal;
    vertTangent = mat3(model) * tangent;

    vec4 w = model * vec4(position, 1.0);
    worldPos = w.xyz;
    vertColor = color;
    gl_Position = viewProj * w;
    viewZ = gl_Position.w;
}";   // 정점 셰이더

        private const string FRAGMENT = @"#version 330 core
in vec3 worldPos;
in vec3 vertColor;
in vec3 vertNormal;
in vec3 vertTangent;
in vec2 uv;
in float viewZ;
flat in float vertLayer;
uniform vec4 tint;
uniform sampler2DArray colorMaps;
uniform sampler2DArray normalMaps;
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

void main()
{
    vec3 n = cross(dFdx(worldPos), dFdy(worldPos));
    float len = length(n);
    n = len > 0.0000001 ? n / len : vec3(0.0, 0.0, 1.0);

    vec3 albedo = vertColor;
    vec3 coord = vec3(uv, max(vertLayer, 0.0));
    vec3 texColor = texture(colorMaps, coord).rgb;
    vec3 texNormal = texture(normalMaps, coord).xyz * 2.0 - 1.0;
    if (vertLayer >= 0.0)
    {
        vec3 face = normalize(vertNormal);
        vec3 right = normalize(vertTangent);
        float side = dot(face, n) < 0.0 ? -1.0 : 1.0;
        n = normalize(right * texNormal.x + cross(face, right) * texNormal.y + face * texNormal.z) * side;
        albedo *= texColor;
    }

    gAlbedo = vec4(mix(albedo, tint.rgb, tint.a), 1.0);
    gNormal = vec4(GBufOctEncode(n), 0.0, float(GM_OPAQUE) / 3.0);
    gDepth  = viewZ / GBUF_DEPTH_SCALE;
}";   // 프래그먼트 셰이더 (화면 미분 법선은 늘 카메라를 향한다. 텍스처가 없는 면은 그대로 쓰고, 있는 면은 뒷면인지 가리는 데 쓴다)

        private const float TEXTURE_SIZE = 2.4f;    // 텍스처 한 변의 실제 길이 (m). 셰이더의 TEXTURE_SIZE 와 같아야 한다
        private const int COLOR_UNIT = 0;   // 색 배열의 텍스처 유닛 (법선은 그다음 유닛)

        private readonly uint _program;     // 프로그램
        private readonly int _viewProj;     // viewProj 위치
        private readonly int _model;        // model 위치
        private readonly int _tint;         // tint 위치
        private readonly int _textureSpace; // textureSpace 위치
        private readonly int _layerOverride;    // layerOverride 위치

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        public StructureShader()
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
            if (ok == 0) throw new InvalidOperationException("구조물 셰이더 링크 실패");

            _viewProj = Gl.GetUniformLocation(_program, "viewProj");
            _model = Gl.GetUniformLocation(_program, "model");
            _tint = Gl.GetUniformLocation(_program, "tint");
            _textureSpace = Gl.GetUniformLocation(_program, "textureSpace");
            _layerOverride = Gl.GetUniformLocation(_program, "layerOverride");

            Gl.UseProgram(_program);
            Gl.Uniform1(Gl.GetUniformLocation(_program, "colorMaps"), COLOR_UNIT);
            Gl.Uniform1(Gl.GetUniformLocation(_program, "normalMaps"), COLOR_UNIT + 1);
            Gl.UseProgram(0);
        }

        public void Bind() => Gl.UseProgram(_program);

        public void Unbind() => Gl.UseProgram(0);

        public void LoadViewProj(Matrix4x4f m) => Gl.UniformMatrix4f(_viewProj, 1, false, m);

        public void LoadModel(Matrix4x4f m) => Gl.UniformMatrix4f(_model, 1, false, m);

        /// <summary>섞을 색과 비율. amount 가 0 이면 꼭짓점 색 그대로이다.</summary>
        public void LoadTint(Vertex3f color, float amount) => Gl.Uniform4(_tint, color.x, color.y, color.z, amount);

        /// <summary>재질 배열을 셰이더가 읽는 텍스처 유닛에 붙인다.</summary>
        public void BindTextures(StructureTextureArray textures) => textures.Bind(COLOR_UNIT);

        /// <summary>메시 좌표를 미터로 바꾸는 배율과, 텍스처의 세로 기준에서 메시 원점까지의 높이. 텍스처 좌표를 구하는 데 쓴다.</summary>
        public void LoadTextureSpace(float scaleX, float scaleY, float scaleZ, float height)
        {
            // 높은 산에서도 정밀도가 떨어지지 않게 반복 한 번 안의 값으로 줄인다. (무늬는 같다)
            Gl.Uniform4(_textureSpace, scaleX, scaleY, scaleZ, (float)Math.IEEERemainder(height, TEXTURE_SIZE));
        }

        /// <summary>꼭짓점의 재질 번호 대신 쓸 번호. 음수이면 꼭짓점의 번호를 그대로 쓴다.</summary>
        public void LoadLayerOverride(float layer) => Gl.Uniform1(_layerOverride, layer);

        public void Dispose() => Gl.DeleteProgram(_program);

        private static uint Compile(ShaderType type, string source)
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