using OpenGL;
using System;
using System.Diagnostics;

namespace BillBoard
{
    /// <summary>
    /// 임포스터 굽기.
    ///
    ///   ① 물체 AABB → 바운딩 구 (중심, 반지름 × (1 + Padding))
    ///   ② 칸마다: 직교 카메라 (반지름에 딱 맞음) 로 RenderTarget2D(FrameSize × Supersample, MRT 2장)에 그림
    ///            → CPU로 읽어 알파 가중 평균으로 줄이며 아틀라스 칸에 기록
    ///   ③ 투명 픽셀 색 채우기 (칸 단위)
    ///
    /// GL 상태: 끝나면 기본 프레임버퍼(0)를 바인딩한다. 뷰포트·깊이·블렌드·컬링·폴리곤 모드는
    ///          굽기용으로 바뀐 채 남으므로 호출 측이 다음 렌더 전에 다시 설정할 것.
    /// </summary>
    public static class ImpostorBaker
    {
        /// <summary>카메라 거리 = 반지름 × 이 값 (직교 투영이라 화면 크기와는 무관).</summary>
        private const float CAMERA_DISTANCE_RATIO = 3f;

        private static readonly float[] CLEAR_ALBEDO = { 0f, 0f, 0f, 0f };
        private static readonly float[] CLEAR_NORMAL_DEPTH = { 0.5f, 0.5f, 0.5f, 1f };   // 법선 0, 깊이 = 가장 멂

        public static ImpostorData Bake(IImpostorBakeSource source, ImpostorSettings settings, string key = null)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            settings.Validate();

            var watch = Stopwatch.StartNew();

            // ── ① 바운딩 구 ─────────────────────────────────────────
            source.GetBounds(out Vertex3f min, out Vertex3f max);
            var center = new Vertex3f((min.x + max.x) * 0.5f, (min.y + max.y) * 0.5f, (min.z + max.z) * 0.5f);
            var extent = new Vertex3f(max.x - min.x, max.y - min.y, max.z - min.z);
            float radius = ImpostorLayout.Length(extent) * 0.5f * (1f + settings.Padding);
            if (!(radius > 1e-6f))
                throw new InvalidOperationException($"[Impostor] '{source.Name}' 의 크기가 0 입니다.");

            float camDist = radius * CAMERA_DISTANCE_RATIO;
            Matrix4x4f proj = Matrix4x4f.Ortho(-radius, radius, -radius, radius,
                camDist - radius * 1.01f, camDist + radius * 1.01f);

            // ── 결과 버퍼 ─────────────────────────────────────────────
            int width = settings.AtlasWidth, height = settings.AtlasHeight;
            var data = new ImpostorData
            {
                Key = key ?? source.Name,
                SourceName = source.Name,
                Settings = settings.Clone(),
                CenterX = center.x,
                CenterY = center.y,
                CenterZ = center.z,
                Radius = radius,
                Width = width,
                Height = height,
                Albedo = new byte[width * height * 4],
                NormalDepth = new byte[width * height * 4],
            };

            int bakeSize = settings.BakeSize;
            var srcAlbedo = new byte[bakeSize * bakeSize * 4];
            var srcNormalDepth = new byte[bakeSize * bakeSize * 4];

            // ── ② 칸마다 굽기 ─────────────────────────────────────────
            // 칸 하나 크기 FBO: [0] 기본색+알파, [1] 법선+깊이 (RGBA8) + 깊이 24비트
            using (var target = new RenderTarget2D(bakeSize, bakeSize, false,
                       SurfaceFormat.Color, DepthFormat.Depth24, colorAttachmentCount: 2))
            {
                Gl.Enable(EnableCap.DepthTest);
                Gl.DepthFunc(DepthFunction.Less);
                Gl.DepthMask(true);
                Gl.Disable(EnableCap.Blend);
                Gl.Disable(EnableCap.CullFace);
                Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);

                source.BeginBake();
                try
                {
                    for (int v = 0; v < settings.PitchCount; v++)
                    {
                        for (int h = 0; h < settings.YawCount; h++)
                        {
                            Vertex3f dir = ImpostorLayout.FrameDirection(settings, h, v);
                            var eye = new Vertex3f(center.x + dir.x * camDist,
                                                   center.y + dir.y * camDist,
                                                   center.z + dir.z * camDist);
                            Matrix4x4f view = Matrix4x4f.LookAt(eye, center, Vertex3f.UnitZ);

                            var bakeView = new ImpostorBakeView
                            {
                                View = view,
                                Projection = proj,
                                ViewProjection = proj * view,
                                Center = center,
                                Radius = radius,
                                Direction = dir,
                                CameraPosition = eye,
                                DepthNear = camDist - radius,
                                DepthRange = 2f * radius,
                                YawIndex = h,
                                PitchIndex = v,
                            };

                            target.Bind();
                            target.ClearColor(0, CLEAR_ALBEDO);
                            target.ClearColor(1, CLEAR_NORMAL_DEPTH);
                            target.ClearDepth();
                            source.DrawForBake(in bakeView);
                            target.ReadColor(0, srcAlbedo);
                            target.ReadColor(1, srcNormalDepth);

                            ImpostorLayout.FrameOrigin(settings, h, v, out int x0, out int y0);
                            ImpostorPixels.DownsampleInto(srcAlbedo, srcNormalDepth, bakeSize, settings.Supersample,
                                data.Albedo, data.NormalDepth, width, x0, y0);
                        }
                    }
                }
                finally
                {
                    source.EndBake();
                    RenderTarget2D.Unbind();
                }
            }

            // ── ③ 투명 픽셀 색 채우기 ─────────────────────────────────
            ImpostorPixels.Dilate(data.Albedo, data.NormalDepth, width, height, settings.FrameSize);

            Console.WriteLine($"[Impostor] 굽기 완료 '{data.Key}'  {settings}  R={radius:F2}  {watch.ElapsedMilliseconds} ms");
            return data;
        }
    }
}
