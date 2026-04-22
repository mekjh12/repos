using OpenGL;
using System;

namespace Terrain
{
    /// <summary>
    /// [스텐실 버퍼 시각화 프로세스 요약]
    ///
    /// 1. 데이터 추출  : G-Buffer의 스텐실 버퍼를 읽기 모드로 바인딩
    /// 2. CPU 복사    : Gl.ReadPixels를 통해 GPU -> RAM으로 스텐실 인덱스 추출
    /// 3. 색상 매핑    : 정수값(0, 1, 2...)을 시각적인 RGBA 색상으로 변환
    /// 4. GPU 업로드  : 변환된 데이터를 전용 텍스처(_debugTexId)에 전송
    /// 5. 최종 출력    : Depth/Stencil 테스트 없이 화면 최상단에 Quad 렌더링
    ///
    /// [스텐실 값별 매핑 정보]
    /// | 값 | 의미            | 시각화 색상 | 비고             |
    /// |----|-----------------|------------|------------------|
    /// | 0  | 원거리 메시 구역  | 파랑 (Blue) | 기본 배경 지형   |
    /// | 1  | 저해상도 타일    | 초록 (Green)| 중간 단계 LOD    |
    /// | 2  | 고해상도 타일    | 흰색 (White)| 최상위 상세 지형 |
    /// | ETC| 정의되지 않음    | 회색 (Grey) | 오류/예외 구역   |
    /// 
    /// ---------------------------------------------------------------------------
    /// [함수 상세: Gl.ReadPixels]
    /// 역할: 현재 바인딩된 ReadFramebuffer(VRAM)의 특정 영역을 시스템 메모리(RAM)로 복사합니다.
    /// 
    /// 주요 파라미터 설명:
    /// 1. (0, 0, width, height): 읽어올 화면의 시작 좌표와 크기입니다.
    /// 2. PixelFormat.StencilIndex: 색상(RGBA)이 아닌 '스텐실 값'만 골라 읽도록 지정합니다.
    /// 3. PixelType.UnsignedByte: 데이터를 1바이트(0~255) 단위로 해석하여 가져옵니다.
    /// 4. (IntPtr)ptr: 복사된 데이터가 저장될 CPU 측 배열의 메모리 주소입니다.
    ///
    /// ※ 주의사항: 
    /// 데이터가 GPU에서 CPU로 역행하므로 '병목 현상(Bottleneck)'이 발생할 수 있습니다. 
    /// 실서비스보다는 렌더링 결과가 올바른지 확인하는 '디버깅 및 스크린샷' 용도로 주로 사용됩니다.
    /// ---------------------------------------------------------------------------
    /// </summary>    
    public class StencilDebugVisualizer
    {
        private uint _debugTexId;
        private uint _quadVao;
        private uint _quadVbo;
        private uint _shaderProgram;
        private byte[] _stencilData;
        private byte[] _rgba;
        private int _width;
        private int _height;

        public void Initialize(int width, int height)
        {
            _width = width;
            _height = height;

            _stencilData = new byte[width * height];
            _rgba = new byte[width * height * 4];

            // 텍스처 생성
            if (_debugTexId != 0)
            {
                Gl.DeleteTextures(_debugTexId);
            }
            else
            {
                _debugTexId = Gl.GenTexture();
            }

            Gl.BindTexture(TextureTarget.Texture2d, _debugTexId);
            Gl.TexImage2D(TextureTarget.Texture2d, 0,
                InternalFormat.Rgba, width, height, 0,
                OpenGL.PixelFormat.Rgba,
                PixelType.UnsignedByte, IntPtr.Zero);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
            Gl.TexParameter(TextureTarget.Texture2d,
                TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
            Gl.BindTexture(TextureTarget.Texture2d, 0);

            InitQuad();
            InitShader();
        }

        private void InitQuad()
        {
            float[] verts = {
                -1f, -1f,  0f, 0f,
                 1f, -1f,  1f, 0f,
                 1f,  1f,  1f, 1f,
                -1f, -1f,  0f, 0f,
                 1f,  1f,  1f, 1f,
                -1f,  1f,  0f, 1f,
            };

            _quadVao = Gl.GenVertexArray();
            _quadVbo = Gl.GenBuffer();

            Gl.BindVertexArray(_quadVao);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _quadVbo);
            Gl.BufferData(BufferTarget.ArrayBuffer,
                (uint)(verts.Length * sizeof(float)),
                verts, BufferUsage.StaticDraw);

            Gl.EnableVertexAttribArray(0);
            Gl.VertexAttribPointer(0, 2, VertexAttribType.Float, false,
                4 * sizeof(float), IntPtr.Zero);

            Gl.EnableVertexAttribArray(1);
            Gl.VertexAttribPointer(1, 2, VertexAttribType.Float, false,
                4 * sizeof(float), (IntPtr)(2 * sizeof(float)));

            Gl.BindVertexArray(0);
        }

        private void InitShader()
        {
            string vert = @"
#version 450 core
layout(location = 0) in vec2 position;
layout(location = 1) in vec2 uv;
out vec2 vUv;
void main() {
    vUv = uv;
    gl_Position = vec4(position, 0.0, 1.0);
}";

            string frag = @"
#version 450 core
in vec2 vUv;
out vec4 fragColor;
uniform sampler2D uTex;
void main() {
    float v = texture(uTex, vUv).r;
    if (v > 0.6)
        fragColor = vec4(1.0, 1.0, 1.0, 1.0);
    else if (v > 0.3)
        fragColor = vec4(0.4, 0.9, 0.4, 1.0);
    else
        fragColor = vec4(0.1, 0.4, 0.9, 1.0);
}";

            uint vs = Gl.CreateShader(ShaderType.VertexShader);
            Gl.ShaderSource(vs, new string[] { vert });
            Gl.CompileShader(vs);

            uint fs = Gl.CreateShader(ShaderType.FragmentShader);
            Gl.ShaderSource(fs, new string[] { frag });
            Gl.CompileShader(fs);

            _shaderProgram = Gl.CreateProgram();
            Gl.AttachShader(_shaderProgram, vs);
            Gl.AttachShader(_shaderProgram, fs);
            Gl.LinkProgram(_shaderProgram);

            Gl.DeleteShader(vs);
            Gl.DeleteShader(fs);
        }

        public void Visualize(uint gBufferFboId)
        {
            // G-Buffer FBO에서 스텐실 읽기
            Gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, gBufferFboId);

            unsafe
            {
                fixed (byte* ptr = _stencilData)
                {
                    Gl.ReadPixels(0, 0, _width, _height,
                        OpenGL.PixelFormat.StencilIndex,
                        PixelType.UnsignedByte, (IntPtr)ptr);
                }
            }

            Gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, 0);

            // 스텐실 값 → RGBA 변환
            for (int i = 0; i < _width * _height; i++)
            {
                int idx = i * 4;
                switch (_stencilData[i])
                {
                    case 0: // 원거리 메시 구역 → 파랑
                        _rgba[idx] = 30;
                        _rgba[idx + 1] = 100;
                        _rgba[idx + 2] = 220;
                        _rgba[idx + 3] = 255;
                        break;
                    case 1: // 저해상도 타일 → 초록
                        _rgba[idx] = 100;
                        _rgba[idx + 1] = 220;
                        _rgba[idx + 2] = 100;
                        _rgba[idx + 3] = 255;
                        break;
                    case 2: // 고해상도 타일 → 흰색
                        _rgba[idx] = 255;
                        _rgba[idx + 1] = 255;
                        _rgba[idx + 2] = 255;
                        _rgba[idx + 3] = 255;
                        break;
                    default:
                        _rgba[idx] = 50;
                        _rgba[idx + 1] = 50;
                        _rgba[idx + 2] = 50;
                        _rgba[idx + 3] = 255;
                        break;
                }
            }

            // 텍스처 업로드
            Gl.BindTexture(TextureTarget.Texture2d, _debugTexId);
            unsafe
            {
                fixed (byte* ptr = _rgba)
                {
                    Gl.TexSubImage2D(TextureTarget.Texture2d, 0,
                        0, 0, _width, _height,
                        OpenGL.PixelFormat.Rgba,
                        PixelType.UnsignedByte, (IntPtr)ptr);
                }
            }

            // 풀스크린 쿼드 렌더링
            Gl.Disable(EnableCap.DepthTest);
            Gl.Disable(EnableCap.StencilTest);

            Gl.UseProgram(_shaderProgram);
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, _debugTexId);
            Gl.Uniform1(Gl.GetUniformLocation(_shaderProgram, "uTex"), 0);

            Gl.BindVertexArray(_quadVao);
            Gl.DrawArrays(PrimitiveType.Triangles, 0, 6);
            Gl.BindVertexArray(0);

            Gl.Enable(EnableCap.DepthTest);
            Gl.Enable(EnableCap.StencilTest);
        }

        public void Dispose()
        {
            Gl.DeleteTextures(_debugTexId);
            Gl.DeleteBuffers(_quadVbo);
            Gl.DeleteVertexArrays(_quadVao);
            Gl.DeleteProgram(_shaderProgram);
        }
    }
}