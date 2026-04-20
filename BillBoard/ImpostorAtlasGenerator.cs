using Common;
using Common.Abstractions;
using Geometry;
using Model3d;
using OpenGL;
using Renderer;
using Shader;
using System;
using System.Collections.Generic;
using System.Drawing;
using ZetaExt;

namespace BillBoard
{
    /// <summary>
    /// 3D 모델의 임포스터 아틀라스를 생성하는 클래스.
    /// 임포스터는 3D 모델을 다양한 각도에서 2D 이미지로 렌더링한 것으로,
    /// 원거리에서 3D 모델 대신 사용하여 렌더링 성능을 향상시킬 수 있다.
    /// <code>
    /// ━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━
    /// 📖 읽기 가이드
    /// ━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━
    /// 
    /// [진입점]
    ///   GenerateAtlas()
    /// 
    /// [초기화 흐름]
    ///   GenerateAtlas()
    ///   ├─► InitializeRenderTarget()  : _atlasRenderTarget 생성
    ///   ├─► CalculateModelBounds()    : 모델 경계 계산
    ///   ├─► CalculateViewMatrices()   : _viewDataList 채움 (각도별 뷰 생성)
    ///   └─► RenderAtlas()             : 실제 렌더링 수행
    /// 
    /// [핵심 멤버 변수]
    ///   _viewDataList        : 렌더링할 각도 정보 (HorizontalAngles × VerticalAngles 개)
    ///   _atlasRenderTarget   : 최종 아틀라스가 저장되는 렌더 타겟 (GPU)
    ///   _unifiedModelRenderer: 3D 모델 렌더링 담당
    /// 
    /// [데이터 흐름]
    ///   모델 AABB → 카메라 거리 계산 → 각 각도별 뷰 매트릭스 생성
    ///   → 격자 형태로 렌더링 → GPU 텍스처 (_atlasRenderTarget)
    /// 
    /// [결과 추출]
    ///   GetImpostorTexture()      : 컬러 아틀라스를 Bitmap으로 변환
    ///   GetImpostorDepthTexture() : 깊이 아틀라스를 Bitmap으로 변환
    /// 
    /// [동작 원리]
    ///   • 모델을 중심에 두고 구 형태로 카메라를 배치
    ///   • 각 카메라 위치에서 직교 투영으로 렌더링
    ///   • 결과를 아틀라스의 각 셀(IndividualSize)에 저장
    ///   • 최종 아틀라스는 HorizontalAngles × VerticalAngles 크기의 격자
    /// 
    /// [사용 예시]
    ///   var generator = new ImpostorAtlasGenerator();
    ///   uint textureHandle = generator.GenerateAtlas(shader, settings, model, camera);
    ///   // textureHandle을 사용하여 원거리 렌더링
    /// 
    /// ━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━
    /// </code>
    /// </summary>
    public class ImpostorAtlasGenerator: IDisposable
    {
        /// <summary>
        /// 각 뷰의 렌더링에 필요한 정보를 저장하는 내부 클래스
        /// </summary>
        private class ViewData
        {
            public Matrix4x4f ViewMatrix;   // 해당 각도에서의 뷰 행렬
            public Vertex2f AtlasOffset;    // 아틀라스 내에서의 UV 오프셋
            public float HorizontalAngle;   // 수평 각도 (도 단위)
            public float VerticalAngle;     // 수직 각도 (도 단위)
        }

        private List<ViewData> _viewDataList;           // 렌더링할 뷰 데이터 리스트
        private RenderTarget2D _atlasRenderTarget;      // 렌더링 결과를 저장할 렌더 타겟
        UnifiedModelRenderer _unifiedModelRenderer;     // 통합 모델 렌더러

        /// <summary>
        /// 임포스터 아틀라스 생성기 초기화
        /// </summary>
        /// <param name="settings">생성 설정</param>
        public ImpostorAtlasGenerator()
        {
            _viewDataList = new List<ViewData>();
        }

        /// <summary>
        /// 렌더 타겟 초기화
        /// 아틀라스 텍스처를 저장할 OpenGL 렌더 타겟을 생성한다.
        /// </summary>
        private void InitializeRenderTarget(ImpostorSettings settings)
        {
            _atlasRenderTarget = new RenderTarget2D(
                (int)settings.AtlasSize,
                (int)settings.AtlasSize,
                false,
                SurfaceFormat.Color,
                DepthFormat.Depth24,
                3  // ✅ Color + Normal + Depth attachments
            );
        }

        /// <summary>
        /// 아틀라스 생성 메인 함수
        /// 3D 모델들을 다양한 각도에서 렌더링하여 임포스터 아틀라스를 생성한다.
        /// </summary>
        /// <param name="shader">렌더링에 사용할 쉐이더</param>
        /// <param name="texturedModels">임포스터를 생성할 3D 모델들의 배열</param>
        /// <returns>생성된 임포스터 아틀라스의 텍스처 핸들</returns>
        public uint GenerateAtlas(UnlitShader shader, ImpostorSettings settings, string modelname, UnifiedTexturedModel unifiedTexturedModel, Camera camera)
        {
            Console.WriteLine($"[DEBUG] Original Model AABB:");
            Console.WriteLine($"  Min: {unifiedTexturedModel.AABB.Min}");
            Console.WriteLine($"  Max: {unifiedTexturedModel.AABB.Max}");
            Console.WriteLine($"  Center: {unifiedTexturedModel.AABB.Center}");
            Console.WriteLine($"  Size: {unifiedTexturedModel.AABB.Size}");

            // 통합 모델 렌더러 생성
            _unifiedModelRenderer = new UnifiedModelRenderer(unifiedTexturedModel, shader);

            // 버퍼를 준비한다.
            InitializeRenderTarget(settings);

            // 모델의 바운딩박스를 계산한다.
            BoundingInfo bounds = CalculateModelBounds(settings, unifiedTexturedModel.AABB);

            /*
            // ✅ bounds 값을 settings에 복사 (struct이므로 여기서 복사해야 함!)
            settings.BoundingSphereRadius = bounds.HorizontalRadius;
            settings.ActualHeight = bounds.Height;
            settings.PivotOffset = new Vertex3f(
                bounds.AdjustedAABB.Center.x,
                bounds.AdjustedAABB.Center.y,
                bounds.ZOffset
            );
            *
            */

            // yaw, pitch에 따른 뷰행렬리스트를 만든다.
            CalculateViewMatrices(settings, bounds);

            // 렌더링한다.
            RenderAtlas(settings, shader, unifiedTexturedModel, bounds, camera);

            // 메타데이터 저장 (새로 추가!)
           // SaveMetadata(settings, modelname, @"C:\Users\mekjh\OneDrive\바탕 화면\" + modelname + ".json");

            // 디버깅(지울것)
            GetImpostorTexture(settings, drawBorders: true).Save(@"C:\Users\mekjh\OneDrive\바탕 화면\" + modelname + ".png");
            GetImpostorNormalTexture(settings, drawBorders: true).Save(@"C:\Users\mekjh\OneDrive\바탕 화면\" + modelname + "_normal.png");  // ✅ 추가
            GetImpostorDepthTexture(settings, drawBorders: true).Save(@"C:\Users\mekjh\OneDrive\바탕 화면\" + modelname + "_depth.png");

            return _atlasRenderTarget.TextureHandle;
        }

        /// <summary>
        /// 모델의 바운딩 정보를 계산하고 ImpostorSettings에 결과를 저장한다.
        /// </summary>
        /// <param name="settings">임포스터 설정 (결과가 여기에 저장됨)</param>
        /// <param name="modelAABB">모델의 원본 AABB</param>
        /// <returns>계산된 바운딩 정보</returns>
        private BoundingInfo CalculateModelBounds(ImpostorSettings settings, AABB3f modelAABB)
        {
            var result = new BoundingInfo();

            // 패딩 적용
            float paddingFactor = 1f + settings.PaddingFactor;

            /*
            if (settings.UseBottomPivot)
            {
                // ━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━
                // 하단 피벗 모드 (나무, 기둥 등 바닥에 붙은 오브젝트)
                // ━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━

                // 1. 원본 Z 오프셋 저장 (렌더링 시 복원용)
                result.ZOffset = modelAABB.Min.z;

                // 2. Z축을 0 기준으로 이동
                float adjustedMinZ = 0;
                float adjustedMaxZ = modelAABB.Max.z - modelAABB.Min.z;

                // 3. XY 평면의 크기 계산 (패딩 적용)
                float width = modelAABB.Size.x * paddingFactor;
                float depth = modelAABB.Size.y * paddingFactor;
                float height = adjustedMaxZ * paddingFactor;

                // 4. 수평 Bounding Sphere 반경 계산 (XY 평면의 원)
                // 대각선 길이의 절반 = sqrt((width/2)² + (depth/2)²)
                result.HorizontalRadius = MathF.Sqrt(
                    (width * width + depth * depth) / 4f
                );

                // 5. 높이 저장
                result.Height = height;

                // 6. 조정된 AABB 생성 (중심은 XY 평면 중심, Z는 0부터 시작)
                Vertex3f center = new Vertex3f(
                    modelAABB.Center.x,
                    modelAABB.Center.y,
                    height * 0.5f  // Z 중심은 높이의 절반
                );

                Vertex3f min = new Vertex3f(
                    center.x - width * 0.5f,
                    center.y - depth * 0.5f,
                    0  // ✅ Z 최소값은 0
                );

                Vertex3f max = new Vertex3f(
                    center.x + width * 0.5f,
                    center.y + depth * 0.5f,
                    height  // ✅ Z 최대값은 height
                );

                result.AdjustedAABB = new AABB3f(min, max);

                // 디버그 출력
                Console.WriteLine($"[Bottom Pivot Mode]");
                Console.WriteLine($"  Original AABB: {modelAABB}");
                Console.WriteLine($"  Z Offset: {result.ZOffset:F3}");
                Console.WriteLine($"  Horizontal Radius: {result.HorizontalRadius:F3}");
                Console.WriteLine($"  Height: {result.Height:F3}");
                Console.WriteLine($"  Adjusted AABB: {result.AdjustedAABB}");
            }
            else
            {
                // ━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━
                // 중심 피벗 모드 (기본, 공중 오브젝트)
                // ━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━

                result.ZOffset = 0;

                // 패딩 적용된 크기 계산
                Vertex3f center = modelAABB.Center;
                Vertex3f extents = modelAABB.Size * (paddingFactor * 0.5f);

                result.AdjustedAABB = new AABB3f(
                    center - extents,
                    center + extents
                );

                // 중심 피벗에서는 일반 반경 사용
                result.HorizontalRadius = result.AdjustedAABB.Radius;
                result.Height = result.AdjustedAABB.Size.z;

                // 디버그 출력
                Console.WriteLine($"[Center Pivot Mode]");
                Console.WriteLine($"  Original AABB: {modelAABB}");
                Console.WriteLine($"  Radius: {result.HorizontalRadius:F3}");
                Console.WriteLine($"  Height: {result.Height:F3}");
                Console.WriteLine($"  Adjusted AABB: {result.AdjustedAABB}");
            }
            */

            return result;
        }


        private void CalculateViewMatrices(ImpostorSettings settings, BoundingInfo bounds)
        {
            _viewDataList.Clear();

            // ✅ LookAt Point를 항상 원점으로 고정!
            Vertex3f lookAtPoint = Vertex3f.Zero;  // (0, 0, 0)

            // 카메라 거리 계산
            float cameraDistance; float maxDimension = Math.Max(bounds.HorizontalRadius, bounds.Height);
            cameraDistance = maxDimension * 2.5f;

            Console.WriteLine($"[View Matrices Calculation]");
            Console.WriteLine($"  Look At Point: {lookAtPoint}");  // ✅ 항상 (0,0,0)
            Console.WriteLine($"  Camera Distance: {cameraDistance:F2}");
            Console.WriteLine($"  Horizontal Angles: {settings.HorizontalAngles}");
            Console.WriteLine($"  Vertical Angles: {settings.VerticalAngles}");

            for (int h = 0; h < settings.HorizontalAngles; h++)
            {
                float horizontalAngle = (h * 360f) / settings.HorizontalAngles;

                for (int v = 0; v < settings.VerticalAngles; v++)
                {
                    float verticalAngle = MathF.Lerp(
                        settings.VerticalAngleMin,
                        settings.VerticalAngleMax,
                        v / (float)(settings.VerticalAngles - 1)
                    );

                    ViewData viewData = new ViewData
                    {
                        HorizontalAngle = horizontalAngle,
                        VerticalAngle = verticalAngle
                    };

                    float theta = horizontalAngle.ToRadian();
                    float phi = (90 - verticalAngle).ToRadian();

                    // ✅ 카메라 위치는 원점 기준
                    Vertex3f cameraPosition = new Vertex3f(
                        lookAtPoint.x + cameraDistance * MathF.Sin(phi) * MathF.Cos(theta),
                        lookAtPoint.y + cameraDistance * MathF.Sin(phi) * MathF.Sin(theta),
                        lookAtPoint.z + cameraDistance * MathF.Cos(phi)
                    );

                    viewData.ViewMatrix = Matrix4x4f.LookAt(
                        cameraPosition,
                        lookAtPoint,  // ✅ 항상 (0,0,0)
                        Vertex3f.UnitZ
                    );

                    viewData.AtlasOffset = new Vertex2f(
                        h * settings.IndividualSize / (float)settings.AtlasSize,
                        v * settings.IndividualSize / (float)settings.AtlasSize
                    );

                    _viewDataList.Add(viewData);
                }
            }

            Console.WriteLine($"  Generated {_viewDataList.Count} view matrices");
        }

        /*
        private void RenderEntityAtlas(ImpostorSettings settings, UnlitShader shader, List<Entity> entities,
            AABB chunkBounds, Camera camera)
        {
            // 직교 투영 행렬 설정 - 모델의 실제 크기 유지
            Vertex3f size = chunkBounds.Size;
            float orthoSize = chunkBounds.SphereRadius;

            Matrix4x4f proj = Matrix4x4f.Ortho(
                -orthoSize, orthoSize,
                -orthoSize, orthoSize,
                0.1f, orthoSize * 5.0f
            );

            // 렌더 타겟 설정
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _atlasRenderTarget.FrameBuffer);
            Gl.ClearColor(0, 0, 0, 0);  // 투명으로 초기화
            Gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);

            Gl.Enable(EnableCap.DepthTest);
            Gl.Enable(EnableCap.Blend);
            shader.Bind();

            // 각 뷰포인트에서 모델 렌더링
            foreach (ViewData viewData in _viewDataList)
            {
                // 아틀라스 내 해당 뷰의 렌더링 영역 설정
                Gl.Viewport(
                    (int)(settings.AtlasSize * viewData.AtlasOffset.x),
                    (int)(settings.AtlasSize * viewData.AtlasOffset.y),
                    settings.IndividualSize,
                    settings.IndividualSize
                );

                Matrix4x4f vp = proj * viewData.ViewMatrix;

                foreach (Entity entity in entities)
                {
                    if (entity.IsDrawOneSide == false)
                    {
                        Gl.Disable(EnableCap.CullFace);
                    }
                    else
                    {
                        Gl.Enable(EnableCap.CullFace);
                        Gl.CullFace(CullFaceMode.Back);
                    }

                    shader.LoadMVPMatrix(vp * entity.ModelMatrix);

                    // 모델을 그린다.
                    foreach (BaseModel3d rawModel in entity.Models.ToArray())
                    {
                        if (entity.IsTextured)
                        {
                            TexturedModel modelTextured = rawModel as TexturedModel;
                            if (modelTextured.Texture != null)
                            {
                                if (modelTextured.Texture.TextureType.HasFlag(Common.Abstractions.Texture.TextureMapType.Diffuse))
                                {
                                    shader.LoadModelTexture( TextureUnit.Texture0, modelTextured.Texture.DiffuseMapID);
                                }
                                Gl.TexParameteri(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, Gl.REPEAT);
                                Gl.TexParameteri(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, Gl.REPEAT);
                            }
                        }
                        Gl.BindVertexArray(rawModel.VAO);
                        Gl.EnableVertexAttribArray(0);
                        Gl.EnableVertexAttribArray(1);
                        Gl.DrawArrays(PrimitiveType.Triangles, 0, rawModel.VertexCount);
                        Gl.DisableVertexAttribArray(1);
                        Gl.DisableVertexAttribArray(0);
                        Gl.BindVertexArray(0);
                    }
                }
            }
            shader.Unbind();
        }
        */

        private void RenderAtlas(ImpostorSettings settings, UnlitShader shader,
    UnifiedTexturedModel texturedModels, BoundingInfo bounds, Camera camera)
        {
            Matrix4x4f proj;
            float nearPlane = 0.1f;
            float farPlane;

            // ✅ 1. 수평/수직 크기 계산 (여유 포함)
            float horizontalSize = bounds.HorizontalRadius * 1.5f;  // 50% 여유
            float verticalSize = bounds.Height * 1.3f;               // 30% 여유

            farPlane = Math.Max(horizontalSize, verticalSize) * 5.0f;

            // ✅ 2. 투영 공간 크기 결정 (더 큰 쪽 사용)
            float orthoSize = Math.Max(horizontalSize, verticalSize * 0.6f);

            // ✅ 3. 화면 중앙 기준 투영! (Center Pivot처럼)
            proj = Matrix4x4f.Ortho(
                -orthoSize, orthoSize,
                -orthoSize, orthoSize,  // ✅ 중앙 기준!
                nearPlane, farPlane
            );

            Console.WriteLine($"[Render Atlas - Bottom Pivot]");
            Console.WriteLine($"  Horizontal Radius: {bounds.HorizontalRadius:F2}m × 1.5 = {horizontalSize:F2}m");
            Console.WriteLine($"  Vertical Height: {bounds.Height:F2}m × 1.3 = {verticalSize:F2}m");
            Console.WriteLine($"  Ortho Size: {orthoSize:F2}m (max of H and V×0.6)");
            Console.WriteLine($"  Projection: [-{orthoSize:F2}, +{orthoSize:F2}] × [-{orthoSize:F2}, +{orthoSize:F2}]");
            Console.WriteLine($"  Near/Far: [{nearPlane:F2}, {farPlane:F2}]");

            // ✅ 모델 변환 (기존 코드 유지)
            Matrix4x4f modelTransform;

            modelTransform = Matrix4x4f.Translated(
                                -bounds.AdjustedAABB.Center.x,
                                -bounds.AdjustedAABB.Center.y,
                                -bounds.ZOffset
                            );

            Console.WriteLine($"  Model Transform: Translation({-bounds.AdjustedAABB.Center.x:F2}, {-bounds.AdjustedAABB.Center.y:F2}, {-bounds.ZOffset:F2})");
            // 렌더 타겟 설정 (기존 코드)
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _atlasRenderTarget.FrameBuffer);

            int[] drawBuffers = new int[]
            {
        (int)FramebufferAttachment.ColorAttachment0,
        (int)FramebufferAttachment.ColorAttachment1,
        (int)FramebufferAttachment.ColorAttachment2
            };
            Gl.DrawBuffers(drawBuffers);

            float[] clearColor = new float[] { 0, 0, 0, 0 };
            float[] clearNormal = new float[] { 0.5f, 0.5f, 1.0f, 1.0f };
            float[] clearDepth = new float[] { 0, 0, 0, 1 };

            Gl.ClearBuffer(OpenGL.Buffer.Color, 0, clearColor);
            Gl.ClearBuffer(OpenGL.Buffer.Color, 1, clearNormal);
            Gl.ClearBuffer(OpenGL.Buffer.Color, 2, clearDepth);
            Gl.ClearBuffer(OpenGL.Buffer.Depth, 0, new float[] { 1.0f });

            Gl.Enable(EnableCap.DepthTest);
            Gl.Disable(EnableCap.Blend);

            shader.Bind();

            // 각 뷰포인트에서 모델 렌더링
            int frameCount = 0;
            foreach (ViewData viewData in _viewDataList)
            {
                Gl.Viewport(
                    (int)(settings.AtlasSize * viewData.AtlasOffset.x),
                    (int)(settings.AtlasSize * viewData.AtlasOffset.y),
                    settings.IndividualSize,
                    settings.IndividualSize
                );

                Matrix4x4f mvp = proj * viewData.ViewMatrix * modelTransform;

                _unifiedModelRenderer.Render(mvp, viewData.ViewMatrix);

                frameCount++;
            }

            shader.Unbind();

            Console.WriteLine($"  Rendered {frameCount} frames to atlas");
        }

        /// <summary>
        /// 생성된 임포스터 노멀 아틀라스를 Bitmap 형태로 반환한다.
        /// </summary>
        /// <param name="settings">임포스터 설정</param>
        /// <param name="drawBorders">테두리 그리기 여부</param>
        /// <returns>임포스터 노멀 아틀라스 Bitmap</returns>
        public Bitmap GetImpostorNormalTexture(ImpostorSettings settings, bool drawBorders = false)
        {
            IntPtr pixelsPtr = IntPtr.Zero;

            try
            {
                // 텍스처 메모리 할당
                int size = settings.AtlasSize * settings.AtlasSize * 4;
                pixelsPtr = System.Runtime.InteropServices.Marshal.AllocHGlobal(size);

                // 현재 바인딩된 프레임버퍼 저장
                Gl.GetInteger(GetPName.ReadFramebufferBinding, out uint previousFramebuffer);

                // 렌더 타겟 프레임버퍼 바인딩
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _atlasRenderTarget.FrameBuffer);

                // ✅ ColorAttachment1(Normal)에서 읽기
                Gl.ReadBuffer(ReadBufferMode.ColorAttachment1);

                // 픽셀 데이터 읽기
                Gl.ReadPixels(
                    0, 0,
                    settings.AtlasSize,
                    settings.AtlasSize,
                    PixelFormat.Rgba,
                    PixelType.UnsignedByte,
                    pixelsPtr
                );

                // 이전 프레임버퍼로 복구
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, previousFramebuffer);

                // 픽셀 데이터를 관리되는 배열로 복사
                byte[] pixels = new byte[size];
                System.Runtime.InteropServices.Marshal.Copy(pixelsPtr, pixels, 0, size);

                // Bitmap 생성
                Bitmap bitmap = new Bitmap((int)settings.AtlasSize, settings.AtlasSize,
                    System.Drawing.Imaging.PixelFormat.Format32bppArgb);

                // Bitmap 데이터를 직접 조작하기 위해 락
                var bitmapData = bitmap.LockBits(
                    new Rectangle(0, 0, bitmap.Width, bitmap.Height),
                    System.Drawing.Imaging.ImageLockMode.WriteOnly,
                    System.Drawing.Imaging.PixelFormat.Format32bppArgb);

                try
                {
                    unsafe
                    {
                        byte* bitmapPtr = (byte*)bitmapData.Scan0;
                        int stride = bitmapData.Stride;

                        for (int y = 0; y < settings.AtlasSize; y++)
                        {
                            for (int x = 0; x < settings.AtlasSize; x++)
                            {
                                // OpenGL 데이터는 아래에서 위로 저장
                                int srcIndex = (((settings.AtlasSize - 1 - y) * settings.AtlasSize) + x) * 4;
                                int dstIndex = (y * stride) + (x * 4);

                                // RGBA를 BGRA로 변환
                                bitmapPtr[dstIndex + 0] = pixels[srcIndex + 2]; // B
                                bitmapPtr[dstIndex + 1] = pixels[srcIndex + 1]; // G
                                bitmapPtr[dstIndex + 2] = pixels[srcIndex + 0]; // R
                                bitmapPtr[dstIndex + 3] = pixels[srcIndex + 3]; // A
                            }
                        }
                    }
                }
                finally
                {
                    bitmap.UnlockBits(bitmapData);
                }

                // 테두리 그리기
                if (drawBorders)
                {
                    using (Graphics g = Graphics.FromImage(bitmap))
                    {
                        g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceOver;
                        using (Pen pen = new Pen(Color.FromArgb(255, Color.Lime), 2))
                        {
                            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

                            int horizontalCells = settings.AtlasSize / settings.IndividualSize;
                            int verticalCells = settings.AtlasSize / settings.IndividualSize;

                            for (int v = 0; v < verticalCells; v++)
                            {
                                for (int h = 0; h < horizontalCells; h++)
                                {
                                    int x = h * settings.IndividualSize;
                                    int y = v * settings.IndividualSize;

                                    g.DrawRectangle(pen,
                                        x + 1, y + 1,
                                        settings.IndividualSize - 3,
                                        settings.IndividualSize - 3);
                                }
                            }
                        }
                    }
                }

                return bitmap;
            }
            finally
            {
                if (pixelsPtr != IntPtr.Zero)
                {
                    System.Runtime.InteropServices.Marshal.FreeHGlobal(pixelsPtr);
                }
            }
        }

        /// <summary>
        /// 생성된 임포스터 아틀라스를 Bitmap 형태로 반환한다.
        /// 옵션에 따라 각 뷰의 경계에 테두리를 그릴 수 있다.
        /// </summary>
        /// <param name="drawBorders">테두리 그리기 여부</param>
        /// <returns>임포스터 아틀라스 Bitmap</returns>
        public Bitmap GetImpostorTexture(ImpostorSettings settings, bool drawBorders = false)
        {
            // 픽셀 데이터를 저장할 포인터
            IntPtr pixelsPtr = IntPtr.Zero;

            try
            {
                // 텍스처 메모리 할당
                int size = settings.AtlasSize * settings.AtlasSize * 4;
                pixelsPtr = System.Runtime.InteropServices.Marshal.AllocHGlobal(size);

                // 현재 바인딩된 프레임버퍼 저장
                Gl.GetInteger(GetPName.ReadFramebufferBinding, out uint previousFramebuffer);

                // 렌더 타겟 프레임버퍼 바인딩
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _atlasRenderTarget.FrameBuffer);

                // 픽셀 데이터 읽기
                Gl.ReadPixels(
                    0, 0,                          // x, y 좌표
                    settings.AtlasSize,           // 너비
                    settings.AtlasSize,           // 높이
                    PixelFormat.Rgba,             // 픽셀 포맷
                    PixelType.UnsignedByte,       // 데이터 타입
                    pixelsPtr                     // 저장할 메모리 위치
                );

                // 이전 프레임버퍼로 복구
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, previousFramebuffer);

                // 픽셀 데이터를 관리되는 배열로 복사
                byte[] pixels = new byte[size];
                System.Runtime.InteropServices.Marshal.Copy(pixelsPtr, pixels, 0, size);

                // Bitmap 생성
                Bitmap bitmap = new Bitmap((int)settings.AtlasSize, settings.AtlasSize, System.Drawing.Imaging.PixelFormat.Format32bppArgb);

                // Bitmap 데이터를 직접 조작하기 위해 락
                var bitmapData = bitmap.LockBits(
                    new Rectangle(0, 0, bitmap.Width, bitmap.Height),
                    System.Drawing.Imaging.ImageLockMode.WriteOnly,
                    System.Drawing.Imaging.PixelFormat.Format32bppArgb);

                try
                {
                    unsafe
                    {
                        byte* bitmapPtr = (byte*)bitmapData.Scan0;
                        int stride = bitmapData.Stride;

                        for (int y = 0; y < settings.AtlasSize; y++)
                        {
                            for (int x = 0; x < settings.AtlasSize; x++)
                            {
                                // OpenGL 데이터는 아래에서 위로 저장되어 있으므로 y좌표를 뒤집어서 읽음
                                int srcIndex = (((settings.AtlasSize - 1 - y) * settings.AtlasSize) + x) * 4;
                                int dstIndex = (y * stride) + (x * 4);

                                // RGBA를 BGRA로 변환 (GDI+의 Format32bppArgb는 BGRA 형식임)
                                bitmapPtr[dstIndex + 0] = pixels[srcIndex + 2]; // B
                                bitmapPtr[dstIndex + 1] = pixels[srcIndex + 1]; // G
                                bitmapPtr[dstIndex + 2] = pixels[srcIndex + 0]; // R
                                bitmapPtr[dstIndex + 3] = pixels[srcIndex + 3]; // A
                            }
                        }
                    }
                }
                finally
                {
                    // 비트맵 언락
                    bitmap.UnlockBits(bitmapData);
                }

                // 현재 시각 표시
                using (Graphics g = Graphics.FromImage(bitmap))
                {
                    g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceOver;
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;

                    // 현재 시각 문자열 생성
                    string timeText = DateTime.Now.ToString("HH:mm:ss");

                    // 폰트 설정
                    using (Font font = new Font("Arial", 20, FontStyle.Regular))
                    using (Brush brush = new SolidBrush(Color.Red))
                    {
                        // 문자열 중앙 정렬을 위한 포맷 설정
                        StringFormat stringFormat = new StringFormat();
                        stringFormat.Alignment = StringAlignment.Center;
                        stringFormat.LineAlignment = StringAlignment.Far;

                        // 하단 중앙에 텍스트 그리기
                        RectangleF textRect = new RectangleF(0, 0, bitmap.Width, bitmap.Height - 10);
                        g.DrawString(timeText, font, brush, textRect, stringFormat);
                    }
                }

                // 테두리 그리기
                if (drawBorders)
                {
                    using (Graphics g = Graphics.FromImage(bitmap))
                    {
                        // 합성 모드를 SourceOver로 설정하여 기존 내용 위에 그리기
                        g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceOver;

                        using (Pen pen = new Pen(Color.FromArgb(255, Color.Red))) // 완전 불투명한 빨간색
                        {
                            // 선 품질 설정
                            pen.Width = 2;
                            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

                            // 전체 영역을 IndividualSize로 나누어 모든 그리드에 테두리 그리기
                            int horizontalCells = settings.AtlasSize / settings.IndividualSize;
                            int verticalCells = settings.AtlasSize / settings.IndividualSize;

                            for (int v = 0; v < verticalCells; v++)
                            {
                                for (int h = 0; h < horizontalCells; h++)
                                {
                                    int x = h * settings.IndividualSize;
                                    int y = v * settings.IndividualSize;

                                    // 테두리 그리기 (1픽셀 안쪽으로)
                                    g.DrawRectangle(pen,
                                        x + 1, y + 1,
                                        settings.IndividualSize - 3,  // 양쪽 1픽셀씩 줄임
                                        settings.IndividualSize - 3); // 양쪽 1픽셀씩 줄임
                                }
                            }
                        }
                    }
                }

                return bitmap;
            }
            finally
            {
                // 할당된 메모리 해제
                if (pixelsPtr != IntPtr.Zero)
                {
                    System.Runtime.InteropServices.Marshal.FreeHGlobal(pixelsPtr);
                }
            }
        }

        public Bitmap GetImpostorDepthTexture(ImpostorSettings settings, bool drawBorders = false)
        {
            IntPtr pixelsPtr = IntPtr.Zero;

            try
            {
                // ✅ RGBA 포맷으로 읽기 (fragDepth는 R 채널에 저장됨)
                int size = settings.AtlasSize * settings.AtlasSize * 4;
                pixelsPtr = System.Runtime.InteropServices.Marshal.AllocHGlobal(size);

                Gl.GetInteger(GetPName.ReadFramebufferBinding, out uint previousFramebuffer);
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, _atlasRenderTarget.FrameBuffer);

                // ✅ ColorAttachment2(Depth)에서 읽기
                Gl.ReadBuffer(ReadBufferMode.ColorAttachment2);

                Gl.ReadPixels(
                    0, 0,
                    settings.AtlasSize,
                    settings.AtlasSize,
                    PixelFormat.Rgba,          // ✅ RGBA로 읽기
                    PixelType.UnsignedByte,    // ✅ byte로 읽기
                    pixelsPtr
                );

                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, previousFramebuffer);

                byte[] pixels = new byte[size];
                System.Runtime.InteropServices.Marshal.Copy(pixelsPtr, pixels, 0, size);

                Bitmap bitmap = new Bitmap((int)settings.AtlasSize, settings.AtlasSize,
                    System.Drawing.Imaging.PixelFormat.Format32bppArgb);

                var bitmapData = bitmap.LockBits(
                    new Rectangle(0, 0, bitmap.Width, bitmap.Height),
                    System.Drawing.Imaging.ImageLockMode.WriteOnly,
                    System.Drawing.Imaging.PixelFormat.Format32bppArgb);

                try
                {
                    unsafe
                    {
                        byte* bitmapPtr = (byte*)bitmapData.Scan0;
                        int stride = bitmapData.Stride;

                        for (int y = 0; y < settings.AtlasSize; y++)
                        {
                            for (int x = 0; x < settings.AtlasSize; x++)
                            {
                                int srcIndex = (((settings.AtlasSize - 1 - y) * settings.AtlasSize) + x) * 4;
                                int dstIndex = (y * stride) + (x * 4);

                                // ✅ R 채널만 사용 (fragDepth 값)
                                byte depthByte = pixels[srcIndex + 0];  // R 채널

                                // 그레이스케일로 변환
                                bitmapPtr[dstIndex + 0] = depthByte; // B
                                bitmapPtr[dstIndex + 1] = depthByte; // G
                                bitmapPtr[dstIndex + 2] = depthByte; // R
                                bitmapPtr[dstIndex + 3] = 255;       // A
                            }
                        }
                    }

                    // 테두리 그리기
                    if (drawBorders)
                    {
                        unsafe
                        {
                            byte* bitmapPtr = (byte*)bitmapData.Scan0;
                            int stride = bitmapData.Stride;

                            int horizontalCells = settings.AtlasSize / settings.IndividualSize;
                            int verticalCells = settings.AtlasSize / settings.IndividualSize;

                            for (int v = 0; v < verticalCells; v++)
                            {
                                for (int h = 0; h < horizontalCells; h++)
                                {
                                    int startx = h * settings.IndividualSize;
                                    int startY = v * settings.IndividualSize;
                                    int endx = startx + settings.IndividualSize - 1;
                                    int endY = startY + settings.IndividualSize - 1;

                                    // ✅ 파란색 테두리 (Color, Normal과 구분)
                                    for (int x = startx; x <= endx; x++)
                                    {
                                        for (int offset = 0; offset < 2; offset++)
                                        {
                                            int y1 = startY + offset;
                                            int y2 = endY - offset;

                                            int idx1 = (y1 * stride) + (x * 4);
                                            int idx2 = (y2 * stride) + (x * 4);

                                            bitmapPtr[idx1 + 0] = 255;  // B ✅
                                            bitmapPtr[idx1 + 1] = 0;    // G
                                            bitmapPtr[idx1 + 2] = 0;    // R
                                            bitmapPtr[idx1 + 3] = 255;  // A

                                            bitmapPtr[idx2 + 0] = 255;  // B ✅
                                            bitmapPtr[idx2 + 1] = 0;    // G
                                            bitmapPtr[idx2 + 2] = 0;    // R
                                            bitmapPtr[idx2 + 3] = 255;  // A
                                        }
                                    }

                                    for (int y = startY; y <= endY; y++)
                                    {
                                        for (int offset = 0; offset < 2; offset++)
                                        {
                                            int x1 = startx + offset;
                                            int x2 = endx - offset;

                                            int idx1 = (y * stride) + (x1 * 4);
                                            int idx2 = (y * stride) + (x2 * 4);

                                            bitmapPtr[idx1 + 0] = 255;  // B ✅
                                            bitmapPtr[idx1 + 1] = 0;    // G
                                            bitmapPtr[idx1 + 2] = 0;    // R
                                            bitmapPtr[idx1 + 3] = 255;  // A

                                            bitmapPtr[idx2 + 0] = 255;  // B ✅
                                            bitmapPtr[idx2 + 1] = 0;    // G
                                            bitmapPtr[idx2 + 2] = 0;    // R
                                            bitmapPtr[idx2 + 3] = 255;  // A
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
                finally
                {
                    bitmap.UnlockBits(bitmapData);
                }

                return bitmap;
            }
            finally
            {
                if (pixelsPtr != IntPtr.Zero)
                {
                    System.Runtime.InteropServices.Marshal.FreeHGlobal(pixelsPtr);
                }
            }
        }

        /// <summary>
        /// 리소스 해제
        /// </summary>
        public void Dispose()
        {
            _atlasRenderTarget?.Dispose();
        }
    }
}
