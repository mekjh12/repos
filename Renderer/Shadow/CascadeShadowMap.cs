using OpenGL;
using System;

namespace Renderer
{
    /// <summary>
    /// 캐스케이드 섀도맵: 깊이 Texture2DArray (레이어 = 캐스케이드) + 레이어별 FBO.
    /// 만들자마자 전 레이어를 1.0 으로 지우므로 깊이 패스가 없어도 그림자는 "없음"으로 보인다.
    /// GL 컨텍스트가 현재인 스레드에서 만들고 해제한다.
    /// </summary>
    // 저장하는 깊이: 광원 공간 z 를 [0, 1] 로 정규화한 값 = (z - LightZMin) / ZRange
    //
    // 샘플러 설정 (하드웨어 비교, sampler2DArrayShadow 용)
    //  - 비교 함수 LEQUAL : 기준값 ≤ 저장 깊이 이면 1 (빛을 받음)
    //  - 선형 필터        : 한 번 샘플로 2×2 PCF
    //  - CLAMP_TO_BORDER, 테두리 = 1.0 : 맵 밖은 항상 빛을 받는 것으로 본다
    //
    // 메모리 = 해상도² × 레이어 × 4B  (DepthComponent32f)
    //
    // 작업 레이어 (선택): 디퍼드가 읽지 않는 별도 Texture2DArray.
    // 정적 나무 캐시·동적 묶음 레이어처럼 최종 섀도맵으로 합치기 전의 중간 깊이를 담는다.
    // 비교 모드 없이 Nearest 로 읽는다 (texelFetch).
    public sealed class CascadeShadowMap : IDisposable
    {
        // GL_COMPARE_REF_TO_TEXTURE
        // OpenGL.Net 에는 deprecated 이름(COMPARE_R_TO_TEXTURE)만 있어 직접 정의한다.
        private const int COMPARE_REF_TO_TEXTURE = 0x884E;

        // 작업 레이어 깊이 형식.
        // DepthComponent16 으로 바꾸면 메모리가 절반이 된다 (정밀도 = 범위 / 2¹⁶, 1km 범위에서 약 1.6cm).
        private const InternalFormat WORK_FORMAT = InternalFormat.DepthComponent32f;

        private uint[] _framebuffers;
        private uint[] _workFramebuffers;

        /// <summary>섀도맵 GL_TEXTURE_2D_ARRAY 핸들.</summary>
        public uint Texture { get; private set; }

        /// <summary>한 변의 텍셀 수.</summary>
        public int Resolution { get; }

        /// <summary>레이어(캐스케이드) 수.</summary>
        public int Layers { get; }

        /// <summary>작업용 깊이 Texture2DArray 핸들 (작업 레이어가 없으면 0).</summary>
        public uint WorkTexture { get; private set; }

        /// <summary>작업 레이어 수 (0 = 없음).</summary>
        public int WorkLayers { get; }

        public CascadeShadowMap(int resolution, int layers, int workLayers = 0)
        {
            if (resolution < 1) throw new ArgumentOutOfRangeException(nameof(resolution));
            if (layers < 1) throw new ArgumentOutOfRangeException(nameof(layers));
            if (workLayers < 0) throw new ArgumentOutOfRangeException(nameof(workLayers));

            Resolution = resolution;
            Layers = layers;
            WorkLayers = workLayers;

            Texture = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2dArray, Texture);
            Gl.TexImage3D(TextureTarget.Texture2dArray, 0, InternalFormat.DepthComponent32f,
                resolution, resolution, layers, 0,
                PixelFormat.DepthComponent, PixelType.Float, IntPtr.Zero);

            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToBorder);
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToBorder);
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureBorderColor, new float[] { 1f, 1f, 1f, 1f });
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureCompareMode, COMPARE_REF_TO_TEXTURE);
            Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureCompareFunc, (int)DepthFunction.Lequal);
            Gl.BindTexture(TextureTarget.Texture2dArray, 0);

            _framebuffers = CreateLayerFramebuffers(Texture, layers, "섀도맵");

            if (workLayers > 0)
            {
                WorkTexture = Gl.GenTexture();
                Gl.BindTexture(TextureTarget.Texture2dArray, WorkTexture);
                Gl.TexImage3D(TextureTarget.Texture2dArray, 0, WORK_FORMAT,
                    resolution, resolution, workLayers, 0,
                    PixelFormat.DepthComponent, PixelType.Float, IntPtr.Zero);

                // 밉맵이 없으므로 Nearest 여야 텍스처가 완전하다 (texelFetch 로 읽는다).
                Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
                Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
                Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
                Gl.TexParameter(TextureTarget.Texture2dArray, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
                Gl.BindTexture(TextureTarget.Texture2dArray, 0);

                _workFramebuffers = CreateLayerFramebuffers(WorkTexture, workLayers, "작업 레이어");
            }

            ClearAll();
        }

        // 레이어마다 깊이 전용 FBO 를 만든다. 실패하면 모두 해제하고 예외를 던진다.
        private uint[] CreateLayerFramebuffers(uint texture, int layers, string what)
        {
            var fbos = new uint[layers];
            for (int k = 0; k < layers; k++)
            {
                fbos[k] = Gl.GenFramebuffer();
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, fbos[k]);
                Gl.FramebufferTextureLayer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, texture, 0, k);
                Gl.DrawBuffer(DrawBufferMode.None);
                Gl.ReadBuffer((ReadBufferMode)Gl.NONE);   // 이 버전의 열거형에는 None 이 없어 상수를 캐스트한다

                FramebufferStatus status = Gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
                if (status != FramebufferStatus.FramebufferComplete)
                {
                    Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
                    if (what == "섀도맵") _framebuffers = fbos; else _workFramebuffers = fbos;
                    Dispose();
                    throw new InvalidOperationException($"{what} FBO(레이어 {k})가 완전하지 않습니다: {status}");
                }
            }
            return fbos;
        }

        /// <summary>모든 레이어(작업 레이어 포함)를 1.0 (그림자 없음)으로 지운다. 끝나면 기본 프레임버퍼(0)를 바인딩한다.</summary>
        public void ClearAll()
        {
            Gl.DepthMask(true);
            Gl.ClearDepth(1.0);
            for (int k = 0; k < Layers; k++)
            {
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _framebuffers[k]);
                Gl.Clear(ClearBufferMask.DepthBufferBit);
            }
            for (int k = 0; k < WorkLayers; k++)
            {
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _workFramebuffers[k]);
                Gl.Clear(ClearBufferMask.DepthBufferBit);
            }
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        }

        /// <summary>이 레이어에 그리도록 FBO 를 바인딩하고 뷰포트를 맞춘다. 끝난 뒤 복원은 호출자 몫이다.</summary>
        public void BindRenderTarget(int layer)
        {
            if ((uint)layer >= (uint)Layers) throw new ArgumentOutOfRangeException(nameof(layer));
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _framebuffers[layer]);
            Gl.Viewport(0, 0, Resolution, Resolution);
        }

        /// <summary>작업 레이어에 그리도록 FBO 를 바인딩하고 뷰포트를 맞춘다. 끝난 뒤 복원은 호출자 몫이다.</summary>
        public void BindWorkRenderTarget(int layer)
        {
            if ((uint)layer >= (uint)WorkLayers) throw new ArgumentOutOfRangeException(nameof(layer));
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _workFramebuffers[layer]);
            Gl.Viewport(0, 0, Resolution, Resolution);
        }

        public void Dispose()
        {
            if (_framebuffers != null)
            {
                foreach (uint fbo in _framebuffers)
                    if (fbo != 0) Gl.DeleteFramebuffers(fbo);
                _framebuffers = null;
            }
            if (_workFramebuffers != null)
            {
                foreach (uint fbo in _workFramebuffers)
                    if (fbo != 0) Gl.DeleteFramebuffers(fbo);
                _workFramebuffers = null;
            }
            if (Texture != 0)
            {
                Gl.DeleteTextures(Texture);
                Texture = 0;
            }
            if (WorkTexture != 0)
            {
                Gl.DeleteTextures(WorkTexture);
                WorkTexture = 0;
            }
        }
    }
}