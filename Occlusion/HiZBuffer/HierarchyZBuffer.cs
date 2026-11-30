using Common;
using Common.Abstractions;
using OpenGL;
using Shader;
using System;
using System.Collections.Generic;
using System.IO;
using ZetaExt;

namespace Occlusion
{
    /// <summary>
    /// 계층적 Z-버퍼를 구현한 클래스입니다.
    /// 깊이 맵의 다양한 해상도 레벨을 관리하여 occlusion culling을 수행합니다.
    /// 참고문헌: Hierarchical-Z map based occlusion culling
    /// </summary>
    public class HierarchyZBuffer
    {
        // ===================================================================
        // 필드 변수
        // ===================================================================

        // OpenGL 리소스
        protected uint _fbo;                        // FBO
        protected uint[] _hzbTextures;              // 계층별 텍스처
        protected uint _depthTexture;               // 깊이 텍스처
        protected uint _colorTexture;               // 색상 텍스처
        private uint _hizMipChain;                  // 밉맵 체인용 텍스처

        // Z-버퍼 속성
        protected int _levels;                      // 계층 수
        protected int _width;                       // Z-Buffer 초기 너비
        protected int _height;                      // Z-Buffer 초기 높이
        protected List<float[]> _zbuffer;           // CPU 측 Z-버퍼 배열

        // 셰이더
        protected HzmMipmapShader _mipmapShader;            // 밉맵쉐이더

        // 프레임마다 new 하지 않도록 재사용하는 상수 배열 (GC 할당 방지)
        private static readonly float[] CLEAR_VALUE = { 10.0f, 10.0f, 10.0f, 10.0f };
        private static readonly int[] DRAW_BUFFERS = { Gl.COLOR_ATTACHMENT0 };

        // 임시 변수
        private AABB3f _trans;                      // AABB 변환용 임시 변수
        private Vertex3f[] _cornersInViewSpace = new Vertex3f[8];

        // ===================================================================
        // 속성
        // ===================================================================
        public uint Framebuffer => _fbo;
        public uint DepthTexture => _depthTexture;
        public uint MipChain => _hizMipChain;
        public uint[] HiZTexture => _hzbTextures;
        public int Levels => _levels;
        public int Width => _width;
        public int Height => _height;
        public List<float[]> Zbuffer => _zbuffer;


        // ===================================================================
        // 생성자 및 초기화
        // ===================================================================

        /// <summary>
        /// 계층적 Z-버퍼(Hierarchical Z-Buffer)를 초기화하는 클래스입니다.
        /// </summary>
        /// <remarks>
        /// 성능 최적화를 위해 120x67 해상도를 권장합니다.
        /// 여러 레벨의 깊이 텍스처를 생성하여 계층적 Z-버퍼 구조를 구축합니다.
        /// </remarks>
        /// <param name="width">Z-버퍼의 너비 (픽셀 단위)</param>
        /// <param name="height">Z-버퍼의 높이 (픽셀 단위)</param>
        /// <param name="projectPath">셰이더 파일이 위치한 프로젝트의 루트 경로</param>
        public HierarchyZBuffer(int width, int height, string projectPath)
        {
            Console.WriteLine($"HiZBuffer 생성: {width}x{height}");

            // 기본 속성 초기화
            _width = width;
            _height = height;

            _levels = (int)Math.Floor(Math.Log(Math.Max(width, height), 2));
            _hzbTextures = new uint[_levels];

            // 버퍼 생성
            CreateFramebufferAndTextures();

            // 셰이더 초기화
            if (_mipmapShader == null) _mipmapShader = new HzmMipmapShader(projectPath);
        }

        public void ReBuild(int width, int height)
        {
            Console.WriteLine($"HiZBuffer 재설정: {width}x{height}");

            Dispose();          // 1. 기존 ID가 배열에 남아 있을 때 먼저 해제

            _width = width;     // 2. 그다음 새 크기 설정
            _height = height;
            _levels = (int)Math.Floor(Math.Log(Math.Max(width, height), 2));
            _hzbTextures = new uint[_levels];
            _zbuffer = null;    // 3. CPU 버퍼도 새 크기로 재생성되도록

            CreateFramebufferAndTextures();
        }

        /// <summary>
        /// 프레임버퍼와 관련 텍스처를 생성합니다.
        /// </summary>
        private void CreateFramebufferAndTextures()
        {
            // 기존 FBO가 존재하면 삭제
            if (_fbo > 0) Dispose();

            // 프레임버퍼 생성
            _fbo = Gl.GenFramebuffer();

            // 컬러 텍스처 초기화
            _colorTexture = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, _colorTexture);
            Gl.TexImage2D(TextureTarget.Texture2d, 0,
                InternalFormat.R16f,  // ✅ R32f → R16f
                _width, _height, 0,
                PixelFormat.Red, PixelType.Float,
                IntPtr.Zero);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, Gl.NEAREST);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, Gl.NEAREST);
            Gl.BindTexture(TextureTarget.Texture2d, 0);

            // 깊이 텍스처 초기화 - 원본 정밀도 보존을 위해 32f 유지
            _depthTexture = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, _depthTexture);
            Gl.TexImage2D(TextureTarget.Texture2d, 0, InternalFormat.DepthComponent32f,
                _width, _height, 0, PixelFormat.DepthComponent, PixelType.Float, IntPtr.Zero);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, Gl.CLAMP_TO_EDGE);
            float[] borderColor = { 1.0f, 1.0f, 1.0f, 1.0f };
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureBorderColor, borderColor);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, Gl.NEAREST);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, Gl.NEAREST);
            Gl.BindTexture(TextureTarget.Texture2d, 0);

            // 각 레벨별 HZB 텍스처 생성
            Console.WriteLine("-----------------[HZB Texture]------------------");
            for (int i = 0; i < _levels; i++)
            {
                _hzbTextures[i] = Gl.GenTexture();
                Gl.BindTexture(TextureTarget.Texture2d, _hzbTextures[i]);

                Gl.TexImage2D(TextureTarget.Texture2d, 0,
                    InternalFormat.R16f,  // ✅ R32f → R16f
                    _width >> i, _height >> i, 0,
                    PixelFormat.Red, PixelType.Float, IntPtr.Zero);
                Gl.TexParameteri(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, Gl.NEAREST);
                Gl.TexParameteri(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, Gl.NEAREST);

                // 생성 직후 검증
                int actualFormat = 0;
                int width = 0;
                int height = 0;
                Gl.GetTexLevelParameter(TextureTarget.Texture2d, 0, GetTextureParameter.TextureInternalFormat, out actualFormat);
                Gl.GetTexLevelParameter(TextureTarget.Texture2d, 0, GetTextureParameter.TextureWidth, out width);
                Gl.GetTexLevelParameter(TextureTarget.Texture2d, 0, GetTextureParameter.TextureHeight, out height);
                Console.WriteLine($"HZB Texture {i}: Format = 0x{actualFormat:x} (예상: 0x{(int)InternalFormat.R16f:x}) wxh={width}x{height}");  // ✅
            }
            Gl.BindTexture(TextureTarget.Texture2d, 0);

            // 밉 체인 텍스처
            _hizMipChain = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, _hizMipChain);
            Gl.TexStorage2D(TextureTarget.Texture2d, _levels, InternalFormat.R16f, _width, _height);  // ✅ R32f → R16f
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, Gl.NEAREST_MIPMAP_NEAREST);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, Gl.NEAREST);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, Gl.CLAMP_TO_EDGE);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, Gl.CLAMP_TO_EDGE);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            Console.WriteLine($"[HiZ] MipChain 텍스처 생성: {_width}x{_height} levels={_levels}");

            // 프레임버퍼에 텍스처 연결
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo);
            Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2d, _colorTexture, 0);
            Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, TextureTarget.Texture2d, _depthTexture, 0);

            // 드로우 버퍼는 FBO 별로 유지되는 상태이므로 생성할 때 한 번만 설정한다 (GBuffer 5개 MRT 상태와 분리)
            Gl.DrawBuffers(DRAW_BUFFERS);
            var fboStatus = Gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
            if (fboStatus != FramebufferStatus.FramebufferComplete)
                Console.WriteLine($"FBO 상태 오류: {fboStatus}");

            // CPU 측 Z-버퍼 배열 초기화
            if (_zbuffer == null)
            {
                _zbuffer = new List<float[]>();
                for (int i = 0; i < _levels; i++)
                {
                    int w = _width >> i;
                    int h = _height >> i;
                    float[] depthValues = new float[w * h];
                    _zbuffer.Add(depthValues);
                }
            }
        }

        // ===================================================================
        // 프레임버퍼 관리
        // ===================================================================

        /// <summary>
        /// 현재 프레임버퍼를 HierarchicalZBuffer의 FBO로 바인딩합니다.
        /// </summary>
        public void BindFramebuffer()
        {
            // DrawBuffers 설정과 FBO 상태 점검은 CreateFramebufferAndTextures() 에서 한 번만 한다.
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo);
        }

        /// <summary>
        /// HierarchicalZBuffer의 FBO에서 해제한다.
        /// </summary>
        public void UnbindFramebuffer()
        {
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        }

        /// <summary>
        /// OpenGL 뷰포트를 설정하고 렌더링 깊이 표면을 초기화합니다
        /// </summary>
        public void PrepareRenderSurface()
        {
            Gl.Viewport(0, 0, _width, _height);
            Gl.Enable(EnableCap.DepthTest);
            Gl.DepthMask(true);

            // HZB 각 레벨 텍스처 클리어
            for (int i = 0; i < _levels; i++)
            {
                Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer,
                    FramebufferAttachment.ColorAttachment0,
                    TextureTarget.Texture2d, _hzbTextures[i], 0);
                Gl.ClearBuffer(OpenGL.Buffer.Color, 0, CLEAR_VALUE);
            }

            // 컬러 텍스처 복원 후 클리어
            Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer,
                FramebufferAttachment.ColorAttachment0,
                TextureTarget.Texture2d, _colorTexture, 0);
            Gl.ClearBuffer(OpenGL.Buffer.Color, 0, CLEAR_VALUE);

            // 깊이 버퍼 클리어
            Gl.ClearDepth(10.0f);
            Gl.Clear(ClearBufferMask.DepthBufferBit);
        }

        /*
        /// <summary>
        /// 지형을 간단하게 그려 지평선 깊이맵을 생성합니다.
        /// 주의: 지형 렌더링시 오클루더로 나무와 같은 작은 오브젝트 사용은 권장하지 않습니다.
        /// 깜빡임 현상이 발생할 수 있습니다.
        /// </summary>
        /// <param name="heightScale">높이 스케일</param>
        /// <param name="terrianPatchEntity">지형 패치</param>
        [Obsolete("RenderTerrainDepth(TerrainDepthRenderData data) 메서드를 사용하세요.")]
        public void RenderTerrainDepth(float heightScale, Entity terrianPatchEntity)
        {
            if (terrianPatchEntity == null) return;
            if (terrianPatchEntity?.Model == null || terrianPatchEntity.Model.Length == 0)
                throw new ArgumentNullException(nameof(terrianPatchEntity));

            TerrainDepthShader shader = _terrainDepthShader;
            TexturedModel terrainModel = terrianPatchEntity.Model[0] as TexturedModel;

            shader.Bind();
            shader.LoadModelMatrix(terrianPatchEntity.ModelMatrix);
            shader.LoadHeightScale(heightScale);

            shader.SetInt("gHeightMap", 0);
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, terrainModel.Texture == null ? 0 : terrainModel.Texture.TextureID);

            try
            {
                Gl.BindVertexArray(terrainModel.VAO);
                Gl.EnableVertexAttribArray(POSITION_ATTRIB);
                Gl.EnableVertexAttribArray(TEXCOORD_ATTRIB);
                Gl.BindBuffer(BufferTarget.ElementArrayBuffer, terrainModel.IBO);
                Gl.PatchParameter(PatchParameterName.PatchVertices, PATCH_VERTICES);
                Gl.DrawElements(PrimitiveType.Patches, terrainModel.VertexCount, DrawElementsType.UnsignedInt, IntPtr.Zero);
            }
            finally
            {
                Gl.DisableVertexAttribArray(TEXCOORD_ATTRIB);
                Gl.DisableVertexAttribArray(POSITION_ATTRIB);
                Gl.BindVertexArray(0);
                shader.Unbind();
            }
        }
        */

        // ===================================================================
        // 계층적 Z-버퍼 생성
        // ===================================================================

        /// <summary>
        /// Fragment 셰이더를 사용하여 밉맵을 생성합니다.
        /// </summary>
        /// <param name="maxLevel">생성할 최대 레벨 (음수이면 최대 레벨)</param>
        public void GenerateMipmapsUsingFragment(int maxLevel = -1, bool isTransferToCpu = false, bool isBufferCaptured = false)
        {
            // maxLevel이 음수이면 최대 레벨로 설정
            if (maxLevel < 0) maxLevel = _levels - 1;

            BindFramebuffer();
            GenerateHierachyZBufferOnGPU(maxLevel);
            UnbindFramebuffer();

            // CPU 전송
            if (isTransferToCpu && _zbuffer != null)
            {
                TransferDepthDataToCPU(maxLevel);
            }

            // ✅ 디버그: 각 레벨 이미지 저장 (정상 작동 24-04-05) 
            if (isBufferCaptured)
            {
                DebugSaveAllLevels(maxLevel);
            }
        }


        public void GenerateMipmapsUsingFragmentExt(uint depthTextureExt, int maxLevel = -1, bool isTransferToCpu = false)
        {
            if (maxLevel < 0)
                maxLevel = _levels - 1;

            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo);

            // 최대 레벨까지 생성한다.
            if (maxLevel == -1) maxLevel = _levels - 1;

            _mipmapShader.Bind();
            for (int i = 0; i <= maxLevel; i++)
            {
                Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2d, _hzbTextures[i], 0);
                Gl.Viewport(0, 0, _width >> i, _height >> i);
                _mipmapShader.LoadDepthBuffer(TextureUnit.Texture0, i == 0 ? depthTextureExt : _hzbTextures[i - 1]);
                _mipmapShader.LoadLastMipSize(new Vertex2i(_width >> i, _height >> i));
                Gl.Disable(EnableCap.DepthTest);
                Gl.DrawArrays(PrimitiveType.Points, 0, 1);
                Gl.Enable(EnableCap.DepthTest);
            }
            _mipmapShader.Unbind();

            // 프레임버퍼 상태 복원
            Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
                TextureTarget.Texture2d, _colorTexture, 0);

            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);

            // CPU 전송
            if (_zbuffer != null)
            {
                if (isTransferToCpu)
                    TransferDepthDataToCPU(maxLevel);
            }
        }

        /// <summary>
        /// 밉맵쉐이더를 이용하여 GPU에서 계층적 깊이 맵을 생성합니다.
        /// <code>
        /// 처리 과정:
        /// 1. 밉맵 쉐이더 바인딩
        /// 2. 각 레벨별로 다음 작업 수행:
        ///    - 프레임버퍼에 현재 레벨의 텍스처 연결
        ///    - 뷰포트 크기 설정 (레벨에 따라 1/2씩 감소)
        ///    - 이전 레벨의 깊이 텍스처 로드 (0레벨은 기본 깊이 텍스처 사용)
        ///    - 현재 레벨의 크기 정보를 쉐이더에 전달
        ///    - 깊이 테스트 비활성화 후 렌더링
        /// 3. 프레임버퍼를 원래 상태로 복원
        /// </code>
        /// </summary>
        /// <param name="maxDepth">생성할 최대 레벨 깊이. 0부터 시작하여 maxDepth-1 레벨까지 생성됩니다.</param>
        protected void GenerateHierachyZBufferOnGPU(int maxDepth = -1)
        {
            // 최대 레벨까지 생성한다.
            if (maxDepth == -1) maxDepth = _levels - 1;

            // ← 추가: 깊이 텍스처를 Attachment에서 분리
            Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer,
                FramebufferAttachment.DepthAttachment,
                TextureTarget.Texture2d, 0, 0);  // detach

            _mipmapShader.Bind();
            for (int i = 0; i <= maxDepth; i++)
            {
                Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
                    TextureTarget.Texture2d, _hzbTextures[i], 0);
                Gl.Viewport(0, 0, _width >> i, _height >> i);
                _mipmapShader.LoadDepthBuffer(TextureUnit.Texture0, i == 0 ? _depthTexture : _hzbTextures[i - 1]);
                _mipmapShader.LoadLastMipSize(new Vertex2i(_width >> i, _height >> i));
                Gl.Disable(EnableCap.DepthTest);
                Gl.DrawArrays(PrimitiveType.Points, 0, 1);

                Gl.MemoryBarrier(MemoryBarrierMask.TextureFetchBarrierBit
                               | MemoryBarrierMask.ShaderImageAccessBarrierBit);

                // ── _hzbTextures[i] → _hizMipChain 레벨 i 복사 ──────────────────────────
                const int GL_TEXTURE_2D = 0x0DE1;
                Gl.CopyImageSubData(
                    _hzbTextures[i], (BufferTarget)GL_TEXTURE_2D, 0, 0, 0, 0,
                    _hizMipChain, (BufferTarget)GL_TEXTURE_2D, i, 0, 0, 0,
                    _width >> i, _height >> i, 1);
                // ─────────────────────────────────────────────────────────────────────────

                Gl.Enable(EnableCap.DepthTest);
            }
            _mipmapShader.Unbind();

            // 프레임버퍼 상태 복원
            Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer,
                FramebufferAttachment.ColorAttachment0,
                TextureTarget.Texture2d, _colorTexture, 0);
            Gl.FramebufferTexture2D(FramebufferTarget.Framebuffer,
                FramebufferAttachment.DepthAttachment,
                TextureTarget.Texture2d, _depthTexture, 0);  // 재연결
        }

        /// <summary>
        /// GPU에서 CPU로 모든 레벨의 깊이 맵 데이터를 읽어옵니다.
        /// </summary>
        /// <param name="maxDepth">생성할 최대 레벨 깊이. 0부터 시작하여 maxDepth-1 레벨까지 생성됩니다.</param>
        public void TransferDepthDataToCPU(int maxDepth = -1)
        {
            // 최대 레벨까지 생성한다.
            if (maxDepth == -1) maxDepth = _levels - 1;

            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo);

            // 계층별 텍스처 생성
            for (int i = 0; i <= maxDepth; i++)
            {
                // 현재 프레임 버퍼에서 깊이 데이터 읽기
                int w = _width >> i;
                int h = _height >> i;

                // GPU → CPU 읽기 전에 GPU 쓰기 완료 보장
                Gl.MemoryBarrier(MemoryBarrierMask.PixelBufferBarrierBit);

                // 텍스처에서 직접 읽기
                Gl.GetTextureImage(_hzbTextures[i], 0, PixelFormat.Red, PixelType.Float,
                    _zbuffer[i].Length * sizeof(float), _zbuffer[i]);
            }

            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        }

        public bool TestVisibility(Matrix4x4f vp, Matrix4x4f view, AABB3f aabb)
        {
            aabb.TransformViewSpace(vp, view, ref _trans, ref _cornersInViewSpace);
            return !TestOcclusion(_trans.Min.x, _trans.Min.y, _trans.Min.z, _trans.Max.x, _trans.Max.y, _trans.Max.z);
        }

        /// <summary>
        /// 선형 깊이 정규화 상수 (셰이더의 MAX_DEPTH와 반드시 동일)
        /// 커버 범위: 10km
        /// </summary>
        private const float MAX_DEPTH = 10_000.0f;  // ✅ 100000 → 10000

        private bool TestOcclusion(float minx, float miny, float minz,
                    float maxx, float maxy, float maxz)
        {
            const float NDC_TRANSFORM = 0.5f;
            const int EXTRA_PADDING = 1;

            // near plane 걸침 검사
            if (minz < 0 && maxz > 0) return false;  // visible

            // 카메라 뒤에 있으면 visible
            if (maxz <= 0) return false;

            // NDC Z → [0,1] 깊이값으로 변환 (가장 가까운 점 = minz)
            // minz는 이미 NDC 공간이므로 [0,1]로 변환
            float normalizedZ = minz * 0.5f + 0.5f;  // NDC[-1,1] → [0,1]

            // NDC XY [-1,1] → UV [0,1]
            minx = NDC_TRANSFORM * minx + NDC_TRANSFORM;
            miny = NDC_TRANSFORM * miny + NDC_TRANSFORM;
            maxx = NDC_TRANSFORM * maxx + NDC_TRANSFORM;
            maxy = NDC_TRANSFORM * maxy + NDC_TRANSFORM;

            if (minx >= maxx || miny >= maxy) return true;  // 퇴화 → occluded
            if (maxx < 0f || minx > 1f || maxy < 0f || miny > 1f) return true;  // 뷰포트 밖

            if (Zbuffer == null || Zbuffer.Count == 0) return false;  // 버퍼 없으면 visible

            // 픽셀 크기 계산 (searchLOD 결정용, level 0 기준)
            int sx = Math.Max(0, (int)(minx * _width) - EXTRA_PADDING);
            int sy = Math.Max(0, (int)(miny * _height) - EXTRA_PADDING);
            int ex = Math.Min(_width - 1, (int)(maxx * _width) + EXTRA_PADDING);
            int ey = Math.Min(_height - 1, (int)(maxy * _height) + EXTRA_PADDING);
            int searchLOD = ComputeLODLevel(ex - sx, ey - sy);
            searchLOD = searchLOD.Clamp(0, _levels - 1);

            // coarse(searchLOD) → fine(0) 순으로 검사
            for (int level = searchLOD; level >= 0; level--)
            {
                float[] depthBuffer = Zbuffer[level];
                int levelWidth = _width >> level;
                int levelHeight = _height >> level;

                int startX = Math.Max(0, (int)(minx * levelWidth) - EXTRA_PADDING);
                int startY = Math.Max(0, (int)(miny * levelHeight) - EXTRA_PADDING);
                int endX = Math.Min(levelWidth - 1, (int)(maxx * levelWidth) + EXTRA_PADDING);
                int endY = Math.Min(levelHeight - 1, (int)(maxy * levelHeight) + EXTRA_PADDING);

                bool allOccluded = true;
                for (int y = startY; y <= endY && allOccluded; y++)
                    for (int x = startX; x <= endX && allOccluded; x++)
                    {
                        // HZB값(occluder 깊이) < AABB 최근접점 깊이 → 이 픽셀은 가려짐
                        // HZB값 >= normalizedZ → 이 픽셀은 안 가려짐 → visible
                        if (normalizedZ <= depthBuffer[y * levelWidth + x])
                            allOccluded = false;
                    }

                if (allOccluded) return true;   // 완전히 가려짐
                                                // allOccluded=false여도 바로 return하지 않고 더 fine한 레벨 검사
            }

            return false;  // 최종적으로 가려지지 않음 → visible
        }

        /// <summary>
        /// 스크린 공간 크기를 기반으로 적절한 LOD 레벨을 계산합니다.
        /// LOD 레벨부터 시작해서 레벨 0까지 계층적으로 깊이값을 검사합니다
        /// 높은 LOD 레벨(coarse)에서 낮은 레벨(fine)로 검사함으로써 성능을 최적화합니다
        /// </summary>
        /// <param name="width">스크린 공간(0-1)에서의 가로 크기</param>
        /// <param name="height">스크린 공간(0-1)에서의 세로 크기</param>
        /// <returns>계산된 LOD 레벨</returns>
        private int ComputeLODLevel(int width, int height)
        {
            return (int)Math.Ceiling(MathF.Log2(Math.Max(width, height) * 0.5f)) - 1;
        }


        // ===================================================================
        // 유틸리티 메서드
        // ===================================================================

        /// <summary>
        /// 주어진 레벨의 텍스처 ID를 반환합니다.
        /// </summary>
        /// <param name="level">요청할 깊이 맵 레벨</param>
        /// <returns>해당 레벨의 텍스처 ID</returns>
        /// <exception cref="ArgumentOutOfRangeException">유효하지 않은 레벨이 입력된 경우</exception>
        public uint GetTexture(int level)
        {
            if (level < 0 || level >= Levels)
                throw new ArgumentOutOfRangeException("Invalid HZB level");
            return _hzbTextures[level];
        }

        public uint[] GetTextures()
        {
            if (_hzbTextures == null || _hzbTextures.Length == 0)
                throw new InvalidOperationException("HZB textures are not initialized.");
            return _hzbTextures;
        }


        // ===================================================================
        // 디버깅 및 시각화
        // ===================================================================

        /// <summary>
        /// 모든 HZB 레벨을 컬러맵 이미지로 저장합니다 (디버깅용).
        /// </summary>
        public void DebugSaveAllLevels(int maxLevel)
        {
            string debugDir = @"C:\Users\mekjh\OneDrive\바탕 화면\HZBDebug\";  // ← 원하는 경로로 변경
            if (!Directory.Exists(debugDir))
                Directory.CreateDirectory(debugDir);

            // GPU에서 각 레벨의 텍스처 데이터를 읽어와 컬러맵 이미지로 저장
            for (int level = 0; level <= maxLevel; level++)
            {
                string path = Path.Combine(debugDir, $"hzb_level_{level}.png");
                SaveTextureToImageWithColorMap(level, path);
            }

            // CPU 버퍼가 존재하면 디버그용으로 저장
            if (_zbuffer != null)
                HierarchyZBufferDebug.DebugSaveCpuBuffer(_zbuffer, _width, _height, debugDir, maxLevel);

            // CPU 버퍼도 같이 저장해서 GPU 읽기와 비교
        }

        /// <summary>
        /// 텍스처를 컬러맵 이미지로 저장합니다.
        /// </summary>
        /// <param name="level">저장할 밉맵 레벨</param>
        /// <param name="filepath">저장할 파일 경로</param>
        private void SaveTextureToImageWithColorMap(int level, string filepath)
        {
            if (!Directory.Exists(filepath))
                Directory.CreateDirectory(Path.GetDirectoryName(filepath));

            int levelWidth = _width >> level;
            int levelHeight = _height >> level;
            float[] data = new float[levelWidth * levelHeight];

            // GPU에서 데이터 읽기
            Gl.BindTexture(TextureTarget.Texture2d, _hzbTextures[level]);
            Gl.GetTexImage(TextureTarget.Texture2d, 0, PixelFormat.Red, PixelType.Float, data);
            Gl.BindTexture(TextureTarget.Texture2d, 0);

            // 최대값 찾기
            float maxVal = 0;
            for (int i = 0; i < data.Length; i++)
            {
                maxVal = Math.Max(maxVal, data[i]);
            }

            Console.WriteLine($"Level {level} 최대값: {maxVal}");

            using (var bitmap = new System.Drawing.Bitmap(levelWidth, levelHeight,
                   System.Drawing.Imaging.PixelFormat.Format24bppRgb))
            {
                for (int y = 0; y < levelHeight; y++)
                {
                    for (int x = 0; x < levelWidth; x++)
                    {
                        // ✅ Y축 반전: OpenGL은 아래에서 위로, Bitmap은 위에서 아래로
                        int flippedY = levelHeight - 1 - y;
                        float value = data[flippedY * levelWidth + x];
                        float normalized = maxVal > 0 ? value / maxVal : 0;

                        // Jet 컬러맵 (파랑 → 초록 → 빨강)
                        System.Drawing.Color color;
                        if (normalized < 0.25f)
                        {
                            float t = normalized * 4;
                            color = System.Drawing.Color.FromArgb(0, (int)(t * 255), 255);
                        }
                        else if (normalized < 0.5f)
                        {
                            float t = (normalized - 0.25f) * 4;
                            color = System.Drawing.Color.FromArgb(0, 255, (int)((1 - t) * 255));
                        }
                        else if (normalized < 0.75f)
                        {
                            float t = (normalized - 0.5f) * 4;
                            color = System.Drawing.Color.FromArgb((int)(t * 255), 255, 0);
                        }
                        else
                        {
                            float t = (normalized - 0.75f) * 4;
                            color = System.Drawing.Color.FromArgb(255, (int)((1 - t) * 255), 0);
                        }

                        bitmap.SetPixel(x, y, color);
                    }
                }

                bitmap.Save(filepath, System.Drawing.Imaging.ImageFormat.Png);
            }

            Console.WriteLine($"컬러맵 이미지 저장됨: {filepath}");
        }

        /// <summary>
        /// 깊이 버퍼를 화면에 렌더링합니다 (디버깅용).
        /// </summary>
        /// <param name="shader">깊이 시각화 셰이더</param>
        /// <param name="camera">카메라 정보</param>
        /// <param name="level">표시할 밉맵 레벨</param>
        public void RenderDepthBuffer(HzmDepthShader shader, Camera camera, int level)
        {
            // ✅ 바인딩 전 상태 초기화
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            shader.Bind();

            // ✅ 텍스처 바인딩 전 활성화
            Gl.ActiveTexture(TextureUnit.Texture0);
            Gl.BindTexture(TextureTarget.Texture2d, _hzbTextures[level]);
            shader.LoadDepthTexture(TextureUnit.Texture0, _hzbTextures[level]);

            Gl.Disable(EnableCap.DepthTest);
            Gl.DrawArrays(PrimitiveType.Points, 0, 1);
            Gl.Enable(EnableCap.DepthTest);

            // ✅ 언바인딩
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            shader.Unbind();
        }


        // ===================================================================
        // 리소스 해제
        // ===================================================================

        /// <summary>
        /// 메모리를 해제한다.
        /// </summary>
        public void Dispose()
        {
            if (_fbo != 0)
            {
                Gl.DeleteFramebuffers(_fbo);
                _fbo = 0;
            }

            if (_hzbTextures != null)
            {
                for (int i = 0; i < _hzbTextures.Length; i++)
                {
                    if (_hzbTextures[i] != 0)
                    {
                        Gl.DeleteTextures(_hzbTextures[i]);
                        _hzbTextures[i] = 0;
                    }
                }
            }

            if (_hizMipChain != 0) { Gl.DeleteTextures(_hizMipChain); _hizMipChain = 0; }
            if (_depthTexture != 0) { Gl.DeleteTextures(_depthTexture); _depthTexture = 0; }
            if (_colorTexture != 0) { Gl.DeleteTextures(_colorTexture); _colorTexture = 0; }
        }
    }
}