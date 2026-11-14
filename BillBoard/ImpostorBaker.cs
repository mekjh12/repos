using OpenGL;
using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace BillBoard
{
    /// <summary>
    /// 임포스터 굽기.
    ///
    ///   ① 물체 AABB → 바운딩 구 (중심, 반지름 × (1 + Padding))
    ///   ② 칸마다: 직교 카메라 (반지름에 딱 맞음) 로 한 변 FrameSize × Supersample 버퍼에 그림
    ///            → 알파 가중 평균으로 줄이며 아틀라스 칸에 기록
    ///            · 소스가 IImpostorCpuBakeSource 이면 CPU 로 그린다 (기본). OpenGL 을 전혀 쓰지 않으므로
    ///              렌더러가 남긴 GL 상태·드라이버·프레임 중 어느 시점에 굽는지와 무관하다.
    ///            · 아니면 GPU: RenderTarget2D(MRT 2장)에 그리고 ReadPixels 로 읽는다.
    ///   ③ 투명 픽셀 색 채우기 (칸 단위)
    ///
    /// GL 상태 (GPU 경로만): 끝나면 기본 프레임버퍼(0)를 바인딩한다. 뷰포트·깊이·블렌드·컬링·폴리곤 모드는
    ///          굽기용으로 바뀐 채 남으므로 호출 측이 다음 렌더 전에 다시 설정할 것. CPU 경로는 GL 상태를 건드리지 않는다.
    /// </summary>
    public static class ImpostorBaker
    {
        /// <summary>카메라 거리 = 반지름 × 이 값 (직교 투영이라 화면 크기와는 무관).</summary>
        private const float CAMERA_DISTANCE_RATIO = 3f;

        private const EnableCap SAMPLE_ALPHA_TO_COVERAGE = (EnableCap)0x809E;   // OpenGL.Net 에 이름이 없음

        /// <summary>true(기본): CPU 로 구울 수 있는 소스는 CPU 로 굽는다. false: 항상 GPU.</summary>
        public static bool PreferCpu = true;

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

            bool useCpu = PreferCpu && source is IImpostorCpuBakeSource;
            if (useCpu) BakeCpu((IImpostorCpuBakeSource)source, settings, data, center, radius, camDist, proj);
            else BakeGpu(source, settings, data, center, radius, camDist, proj);

            // ── 확인: 덮인 픽셀이 하나도 없으면 굽기 실패 (빈 아틀라스를 캐시에 저장하지 않게 예외) ──
            int covered = 0;
            for (int i = 3; i < data.Albedo.Length; i += 4)
                if (data.Albedo[i] != 0) covered++;
            if (covered == 0)
                throw new InvalidOperationException($"[Impostor] '{source.Name}' 굽기 결과가 비어 있습니다 ({(useCpu ? "CPU" : "GPU")}).");

            // ── ③ 투명 픽셀 색 채우기 ─────────────────────────────────
            ImpostorPixels.Dilate(data.Albedo, data.NormalDepth, width, height, settings.FrameSize);

            Console.WriteLine($"[Impostor] 굽기 완료 '{data.Key}' ({(useCpu ? "CPU" : "GPU")})  {settings}  R={radius:F2}  " +
                              $"덮임 {100.0 * covered / (width * height):F1}%  {watch.ElapsedMilliseconds} ms");
            return data;
        }

        private static ImpostorBakeView MakeView(ImpostorSettings settings, int h, int v,
            Vertex3f center, float radius, float camDist, Matrix4x4f proj)
        {
            Vertex3f dir = ImpostorLayout.FrameDirection(settings, h, v);
            var eye = new Vertex3f(center.x + dir.x * camDist,
                                   center.y + dir.y * camDist,
                                   center.z + dir.z * camDist);
            Matrix4x4f view = Matrix4x4f.LookAt(eye, center, Vertex3f.UnitZ);

            return new ImpostorBakeView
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
        }

        // =================================================================
        //  CPU 굽기 — OpenGL 을 쓰지 않는다. 칸 단위 병렬.
        // =================================================================

        private sealed class CpuScratch
        {
            public readonly byte[] Albedo, NormalDepth;
            public readonly float[] Depth;
            public CpuScratch(int size)
            {
                Albedo = new byte[size * size * 4];
                NormalDepth = new byte[size * size * 4];
                Depth = new float[size * size];
            }
        }

        private static void BakeCpu(IImpostorCpuBakeSource source, ImpostorSettings settings, ImpostorData data,
            Vertex3f center, float radius, float camDist, Matrix4x4f proj)
        {
            int bakeSize = settings.BakeSize;
            int width = data.Width;
            int yawCount = settings.YawCount;

            Parallel.For(0, settings.FrameCount,
                () => new CpuScratch(bakeSize),
                (f, loop, s) =>
                {
                    int h = f % yawCount, v = f / yawCount;
                    ImpostorBakeView view = MakeView(settings, h, v, center, radius, camDist, proj);

                    // 클리어: 기본색 0, 법선 (0.5, 0.5, 0.5) · 깊이 1, 깊이 버퍼 = 가장 멂
                    Array.Clear(s.Albedo, 0, s.Albedo.Length);
                    for (int i = 0; i < s.NormalDepth.Length; i += 4)
                    {
                        s.NormalDepth[i] = 128; s.NormalDepth[i + 1] = 128; s.NormalDepth[i + 2] = 128; s.NormalDepth[i + 3] = 255;
                    }
                    for (int i = 0; i < s.Depth.Length; i++) s.Depth[i] = float.MaxValue;

                    source.RasterizeForBake(in view, bakeSize, s.Albedo, s.NormalDepth, s.Depth);

                    // 칸마다 아틀라스의 서로 다른 영역에 쓰므로 잠금이 필요 없다
                    ImpostorLayout.FrameOrigin(settings, h, v, out int x0, out int y0);
                    ImpostorPixels.DownsampleInto(s.Albedo, s.NormalDepth, bakeSize, settings.Supersample,
                        data.Albedo, data.NormalDepth, width, x0, y0);
                    return s;
                },
                s => { });
        }

        // =================================================================
        //  GPU 굽기 — RenderTarget2D(MRT 2장) + ReadPixels
        // =================================================================

        private static void BakeGpu(IImpostorBakeSource source, ImpostorSettings settings, ImpostorData data,
            Vertex3f center, float radius, float camDist, Matrix4x4f proj)
        {
            int width = data.Width;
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

                // 다른 렌더러가 남긴 상태 위에서 시작될 수 있다 → 결과에 영향 주는 것을 초기화
                Gl.Disable(EnableCap.ScissorTest);
                Gl.Disable(EnableCap.StencilTest);
                Gl.Disable(EnableCap.RasterizerDiscard);
                Gl.Disable(SAMPLE_ALPHA_TO_COVERAGE);
                Gl.ColorMask(true, true, true, true);
                Gl.BindBuffer(BufferTarget.PixelPackBuffer, 0);      // PBO 가 묶여 있으면 ReadPixels 가 배열 대신 PBO 로 간다
                Gl.PixelStore(PixelStoreParameter.PackAlignment, 4);
                Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);

                source.BeginBake();
                try
                {
                    for (int v = 0; v < settings.PitchCount; v++)
                    {
                        for (int h = 0; h < settings.YawCount; h++)
                        {
                            ImpostorBakeView bakeView = MakeView(settings, h, v, center, radius, camDist, proj);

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
        }
    }
}