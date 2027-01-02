using Common;
using Common.Abstractions;
using GlWindow;
using Occlusion;
using OpenGL;
using Physics;
using Structures;
using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Terrain;
using ZetaExt;

namespace csgl3d
{
    /// <summary>
    /// FormTerrain2 의 디버그 · 측정 기능.
    /// 렌더 결과를 바꾸는 시각화(HiZ 깊이 / G-버퍼 / 지형 디버그 모드 / 풀 디버그)와
    /// 성능 실험(렌더 해상도 배율)을 모았다. 누르는 키는 FormTerrain2.Keys.cs 의 개발자 키 표에 있다.
    /// </summary>
    public partial class FormTerrain2
    {
        private const float GBUFFER_DEPTH_SCALE = 100000.0f;     // G-버퍼 깊이의 배율. inc_gbuffer.glsl 의 GBUF_DEPTH_SCALE 과 같은 값

        // ── 디버그 뷰 상태 ─────────────────────────────────────────
        private bool _isVisibleHiZDepthBuffer = false;          // HiZ 깊이 버퍼 가시화 여부
        private bool _isVisibleGbuffer = false;                 // G-버퍼 가시화 여부
        private int _shadowMapView = 0;                         // 0 끔, 1 4분할, 2~5 캐스케이드 0~3 전체 화면
        private int _shadowDebugMode = 0;                       // 0 끔, 1 캐스케이드 색, 2 그림자 값, 3 점검
        private GlControl3.GBufferDebugMode _gBufferDebugMode = GlControl3.GBufferDebugMode.Split4;   // G-버퍼 디버그 모드
        private int _hiZLevel = 0;                              // 보고 있는 HiZ 밉 레벨
        private bool _isScreenCheckRequested;                   // 이번에 그린 화면의 값을 콘솔에 쓸 것인가 (F7)
        private bool _isTreeCountRequested;                     // 이번에 그린 나무의 수를 HUD 에 보여 줄 것인가 (HiZ 확인용)

        // ── G-버퍼 렌더 해상도 실험 (F4) ───────────────────────────
        // 창은 그대로 두고 G-버퍼 패스의 뷰포트만 줄인다.
        // 투영은 그대로라 "같은 장면 / 더 적은 픽셀" 이 되고,
        // HiZ·풀 생성·컬링은 전혀 영향받지 않는다.
        // → GBuffer_Terrain 시간이 픽셀 수에 비례해 줄면 프래그먼트/래스터 바운드,
        //   거의 안 줄면 버텍스·프리미티브 셋업·컴퓨트 바운드다.
        // ※ 켜면 화면 그림은 왼쪽 아래로 잘려 보인다 (측정 전용).
        private static readonly float[] RENDER_SCALES = { 1.0f, 0.707f, 0.5f, 0.25f };   // 픽셀 100 / 50 / 25 / 6 %
        private float _renderScale = 1.0f;                      // RenderFrame 의 G-버퍼 뷰포트 배율
        private int _renderScaleIndex = 0;

        // ── 디버그 뷰 렌더 (BlitToScreen 에서 호출) ───────────────

        /// <summary>
        /// 디버그 뷰가 켜져 있으면 그것을 화면에 그리고 true 를 돌려준다.
        /// false 면 호출자가 일반(디퍼드) 렌더를 한다.
        /// </summary>
        private bool TryRenderDebugView(Camera camera, int w, int h)
        {
            if (_isVisibleHiZDepthBuffer)
            {
                Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);
                _hiZ.Buffer.RenderDepthBuffer(_hiZ.DepthShader, camera, level: _hiZLevel);
                Gl.PolygonMode(MaterialFace.FrontAndBack, _glControl3.PolygonMode);
                return true;
            }

            if (_shadowMapView != 0 && _shadow != null)
            {
                int single = _shadowMapView == 1 ? -1 : _shadowMapView - 2;
                _shadowMapDebugShader.Draw(_shadow.Map.Texture, _shadow.Map.Layers, w, h, single);
                Gl.PolygonMode(MaterialFace.FrontAndBack, _glControl3.PolygonMode);
                return true;
            }

            if (_isVisibleGbuffer)
            {
                _glControl3.BlitDebugView(w, h, _renderDepthShader, _gBufferDebugMode);
                return true;
            }

            return false;
        }

        /// <summary>GPU 시간과 메모리를 콘솔에 쓰고, 프레임의 흐름과 이번 프레임의 화면 점검을 요청한다. (F7)</summary>
        private void PrintMeasurements()
        {
            GpuTimerManager.PrintAll();
            PrintLightStatistics();
            PrintBuild();
            PrintMemory();
            if (_crowdRenderer != null) Console.WriteLine($"[마을 사람] 보이는 {_crowdRenderer.PersonCount}명, 그리기 명령 {_crowdRenderer.DrawCount}번 (한 사람씩이면 {_crowdRenderer.PartCount}번)");
            FrameTimeline.RequestPrint();
            PrintThreadsLater();
            _isScreenCheckRequested = true;
        }

        /// <summary>최적화한 빌드인지, 디버거가 붙어 있는지 콘솔에 쓴다. 둘 중 하나라도 어긋나면 CPU 시간이 몇 배까지 늘어난다.</summary>
        private static void PrintBuild()
        {
            object[] attributes = typeof(Animate.Animator).Assembly.GetCustomAttributes(typeof(System.Diagnostics.DebuggableAttribute), false);
            bool isSlow = attributes.Length > 0 && ((System.Diagnostics.DebuggableAttribute)attributes[0]).IsJITOptimizerDisabled;
            bool isAttached = System.Diagnostics.Debugger.IsAttached;
            Console.WriteLine($"[실행] {(isSlow ? "Debug (최적화 안 함)" : "Release (최적화)")}, 디버거 {(isAttached ? "붙음" : "없음")}, 코어 {Environment.ProcessorCount}개"
                + (isSlow || isAttached ? "  -> 속도는 Release 를 Ctrl + F5 로 켜서 잰다" : ""));
        }

        /// <summary>
        /// 1초 동안 어느 스레드가 코어를 가장 많이 썼는지 재어 콘솔에 쓴다.
        /// 주 스레드가 아닌 것 하나가 100 % 에 가까우면 그래픽 드라이버가 프레임을 붙잡고 있는 것이다
        /// </summary>
        private static async void PrintThreadsLater()
        {
            const int MEASURE_TIME = 1000;      // 재는 시간 (ms)
#pragma warning disable 618
            int main = AppDomain.GetCurrentThreadId();      // 창을 가진 스레드의 OS 번호
#pragma warning restore 618
            System.Collections.Generic.Dictionary<int, double> before = ReadThreadTimes();
            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            await System.Threading.Tasks.Task.Delay(MEASURE_TIME);

            double elapsed = watch.Elapsed.TotalMilliseconds;
            System.Collections.Generic.List<(int id, double share)> shares = new System.Collections.Generic.List<(int id, double share)>();
            foreach (System.Collections.Generic.KeyValuePair<int, double> after in ReadThreadTimes())
                shares.Add((after.Key, (after.Value - (before.TryGetValue(after.Key, out double start) ? start : 0.0)) / elapsed * 100.0));
            shares.Sort((a, b) => b.share.CompareTo(a.share));

            System.Text.StringBuilder text = new System.Text.StringBuilder("[스레드] 코어 하나에서 쓴 비율:");
            for (int i = 0; i < Math.Min(6, shares.Count); i++)
                text.Append($"  {(shares[i].id == main ? "주 스레드" : "#" + shares[i].id)} {shares[i].share:F0}%");
            Console.WriteLine(text.ToString());
        }

        private static System.Collections.Generic.Dictionary<int, double> ReadThreadTimes()
        {
            System.Collections.Generic.Dictionary<int, double> times = new System.Collections.Generic.Dictionary<int, double>();
            using (System.Diagnostics.Process process = System.Diagnostics.Process.GetCurrentProcess())
                foreach (System.Diagnostics.ProcessThread thread in process.Threads)
                {
                    try { times[thread.Id] = thread.TotalProcessorTime.TotalMilliseconds; }
                    catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception) { }     // 그새 끝난 스레드
                }
            return times;
        }

        /// <summary>이 프로그램이 쓰는 메모리를 콘솔에 쓴다. 32비트에서는 주소 공간이 2 ~ 4 GB 라 그 근처에서 메모리 부족이 난다.</summary>
        private static void PrintMemory()
        {
            using (System.Diagnostics.Process process = System.Diagnostics.Process.GetCurrentProcess())
            {
                Console.WriteLine($"[메모리] {(Environment.Is64BitProcess ? 64 : 32)}비트  쓰는 메모리 {process.PrivateMemorySize64 / 1048576:N0} MB" +
                    (Environment.Is64BitProcess ? "" : $"  주소 공간 {process.VirtualMemorySize64 / 1048576:N0} MB"));
            }
        }

        /// <summary>
        /// 요청이 있으면 화면 가운데와 그 아래의 값을 콘솔에 쓴다. 화면이 검을 때 어디까지 그려졌는지 알아보는 데 쓴다.
        /// 디퍼드와 연기를 그린 바로 뒤, 프레임버퍼 0 이 붙어 있을 때 부른다.
        /// </summary>
        private void CheckScreen(int w, int h)
        {
            if (!_isScreenCheckRequested) return;
            _isScreenCheckRequested = false;

            GlErrorLog.Check("이번 프레임");
            CheckPixel("가운데", w / 2, h / 2);
            CheckPixel("아래쪽", w / 2, h / 5);
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            GlErrorLog.Check("화면 점검");
        }

        /// <summary>픽셀 하나의 G-버퍼 색과 깊이, 화면에 나온 색을 콘솔에 쓴다.</summary>
        /// <param name="y">아래에서 잰 픽셀</param>
        private void CheckPixel(string place, int x, int y)
        {
            Gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, _gbuffer.FramebufferId);
            float[] albedo = ReadPixel(ReadBufferMode.ColorAttachment0, x, y);
            float[] normal = ReadPixel(ReadBufferMode.ColorAttachment1, x, y);
            float[] depth = ReadPixel(ReadBufferMode.ColorAttachment2, x, y);
            Gl.ReadBuffer(ReadBufferMode.ColorAttachment0);

            Gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, 0);
            float[] screen = ReadPixel(ReadBufferMode.Back, x, y);

            Console.WriteLine($"[화면 점검] {place}: 색 {albedo[0]:F2} {albedo[1]:F2} {albedo[2]:F2}  종류 {normal[3] * 3.0f:F0}  " +
                $"깊이 {depth[0] * GBUFFER_DEPTH_SCALE:F1} m  -> 화면 {screen[0]:F2} {screen[1]:F2} {screen[2]:F2}");
        }

        /// <summary>붙어 있는 읽기 프레임버퍼에서 픽셀 하나를 읽는다. GPU 를 기다린다.</summary>
        private static float[] ReadPixel(ReadBufferMode source, int x, int y)
        {
            float[] rgba = new float[4];
            GCHandle handle = GCHandle.Alloc(rgba, GCHandleType.Pinned);
            try
            {
                Gl.ReadBuffer(source);
                Gl.ReadPixels(x, y, 1, 1, PixelFormat.Rgba, PixelType.Float, handle.AddrOfPinnedObject());
            }
            finally { handle.Free(); }
            return rgba;
        }

        /// <summary>요청이 있으면 방금 그린 나무의 수를 HUD 에 한 번 보여 준다. 나무를 그린 바로 뒤에 부른다.</summary>
        private void ShowTreeCount()
        {
            if (!_isTreeCountRequested) return;

            _isTreeCountRequested = false;
            _hudGroup.SetText("culled", _forestPass.DescribeDrawn());
        }

        // ── 개발자 키의 동작 (FormTerrain2.Keys.cs 가 부른다) ──────

        /// <summary>HiZ 버퍼의 마지막 밉 레벨 (보는 레벨의 범위 제한용).</summary>
        private int HiZMaxLevel()
        {
            int size = Math.Max(1, Math.Max(_glControl3.Width, _glControl3.Height) >> HiZPass.DOWN_LEVEL);
            return (int)Math.Floor(Math.Log(size, 2));
        }

        /// <summary>보고 있는 HiZ 레벨을 delta 만큼 바꾼다.</summary>
        private void ChangeHiZLevel(int delta)
        {
            _hiZLevel = Math.Max(0, Math.Min(_hiZLevel + delta, HiZMaxLevel()));
            _hudGroup.SetText("culled", $"HiZ 레벨 {_hiZLevel}");
        }

        /// <summary>G-버퍼의 mode 를 본다. 이미 보고 있으면 끈다.</summary>
        private void ToggleGBufferView(GlControl3.GBufferDebugMode mode)
        {
            _isVisibleGbuffer = !_isVisibleGbuffer || _gBufferDebugMode != mode;
            _gBufferDebugMode = mode;
        }

        /// <summary>나무를 HiZ 로 거르기를 켜고 끄고, 다음에 그린 나무의 수를 보여 준다.</summary>
        private void ToggleTreeHiZ()
        {
            if (_forestPass == null) return;

            _forestPass.ToggleHiZ();
            _isTreeCountRequested = true;
        }

        /// <summary>나무 통계(컬링 원자 연산 + GPU 리드백)를 켜고 끈다.</summary>
        private void ToggleTreeStats()
        {
            if (_forestPass == null) return;

            _hudGroup.SetText("culled", _forestPass.ToggleStats());
            if (!_forestPass.StatsEnabled) _hudGroup.SetText("trees", " ");
        }

        /// <summary>섀도맵 보기를 바꾼다 (끔 -> 4분할 -> 캐스케이드 0 ~ 3 -> 끔).</summary>
        private void CycleShadowMapView()
        {
            _shadowMapView = (_shadowMapView + 1) % 6;
            _hudGroup.SetText("culled", _shadowMapView == 0 ? "섀도맵 보기 끔"
                : _shadowMapView == 1 ? "섀도맵 4분할 (좌상 0, 우상 1, 좌하 2, 우하 3)"
                : $"섀도맵 캐스케이드 {_shadowMapView - 2} 전체 화면");
        }

        /// <summary>그림자 디버그 색을 바꾼다 (끔 -> 캐스케이드 색 -> 그림자 값 -> 점검 -> 끔).</summary>
        private void CycleShadowDebug()
        {
            _shadowDebugMode = (_shadowDebugMode + 1) % 4;
            string[] names =
            {
                "그림자 디버그 끔",
                "그림자 디버그: 캐스케이드 색 (빨강→초록→파랑→노랑, 자홍 = 꺼짐)",
                "그림자 디버그: 그림자 값만 (흰색 = 빛)",
                "그림자 디버그: 점검 (가까이 빨강 → 멀리 흰색이 정상)",
            };
            string state = _shadow.StateText;
            _hudGroup.SetText("culled", $"{names[_shadowDebugMode]}  [CPU: {state}]");
            Console.WriteLine($"[Shadow] 디버그 {_shadowDebugMode}, CPU 계산 상태: {state}, 태양 고도 {_sunLight.Elevation:F1}도");
        }

        /// <summary>중거리 지형을 진단해 콘솔과 mid_terrain_report.txt 에 남긴다.</summary>
        private void ReportMidTerrain()
        {
            _hudGroup.SetText("culled", "중거리 지형을 진단하는 중...");
            _terrainRenderer.RequestMidReport(verdict => _hudGroup.SetText("culled", verdict));
        }

        /// <summary>지금 타일의 길과 물 거리 그림(SDF)의 상태를 콘솔에 남긴다.</summary>
        private void DumpFeatureSdf()
        {
            _terrainStreamer.FeatureSdfStreamer.DumpDebugState(_terrainStreamer.FeatureSdfStreamer.CurrentTileX, _terrainStreamer.FeatureSdfStreamer.CurrentTileY);
        }

        /// <summary>근거리(0), 중거리(1), 원거리(2) 지형 그리기를 켜고 끈다. 다음에 켤 때도 남는다.</summary>
        private void ToggleTerrainRange(int range)
        {
            bool isOn;
            if (range == 0) isOn = _terrainRenderer.IsRenderNearTerrain = !_terrainRenderer.IsRenderNearTerrain;
            else if (range == 1) isOn = _terrainRenderer.IsRenderMidTerrain = !_terrainRenderer.IsRenderMidTerrain;
            else isOn = _terrainRenderer.IsRenderFarTerrain = !_terrainRenderer.IsRenderFarTerrain;

            IniFile.WritePrivateProfileString("render_zone", range == 0 ? "near" : range == 1 ? "mid" : "far", isOn.ToString());
            _hudGroup.SetText("culled", $"{(range == 0 ? "근거리" : range == 1 ? "중거리" : "원거리")} 지형 {(isOn ? "ON" : "OFF")}");
        }

        /// <summary>구간 측정(GPU 타임스탬프 쿼리 + CPU 타이머)을 켜고 끈다.</summary>
        private void ToggleProbe()
        {
            _isProbeEnabled = !_isProbeEnabled;
            _hudGroup.SetText("culled", $"구간 측정 {(_isProbeEnabled ? "ON" : "OFF")}");
        }

        /// <summary>해소기를 재어 콘솔과 resolver_benchmark.txt 에 남긴다. 끝날 때까지 멈춘다.</summary>
        private void RunResolverBenchmark()
        {
            ResolverBenchmark.RunAll();
            _hudGroup.SetText("culled", "해소기 측정 끝 (resolver_benchmark.txt)");
        }

        /// <summary>물리 디버그 그림의 깊이 검사를 켜고 끈다.</summary>
        private void TogglePhysicsDepthTest()
        {
            _physicsDepthTest = !_physicsDepthTest;
            _hudGroup.SetText("culled", $"물리 깊이검사 {(_physicsDepthTest ? "ON" : "OFF")}");
        }

        /// <summary>면을 채워 그리기와 선으로 그리기를 바꾼다.</summary>
        private void ToggleWireframe()
        {
            _glControl3.PolygonMode = _glControl3.PolygonMode == PolygonMode.Fill ? PolygonMode.Line : PolygonMode.Fill;
        }

        /// <summary>F4 : G-버퍼 패스 뷰포트 배율을 순환한다 (창 크기는 그대로).</summary>
        private void CycleRenderScale()
        {
            _renderScaleIndex = (_renderScaleIndex + 1) % RENDER_SCALES.Length;
            _renderScale = RENDER_SCALES[_renderScaleIndex];

            int rw = Math.Max(16, (int)(_glControl3.Width * _renderScale));
            int rh = Math.Max(16, (int)(_glControl3.Height * _renderScale));
            float px = _renderScale * _renderScale;

            _hudGroup.SetText("culled",
                $"G버퍼 뷰포트 {rw}×{rh}  (변 ×{_renderScale:0.###}, 픽셀 {px:P0})" +
                (_renderScale < 1f ? "  ※ 측정 모드 — 화면 잘림 정상" : ""));
            Console.WriteLine($"[Render] 뷰포트 {rw}×{rh}  변 ×{_renderScale:0.###}  픽셀 {px:P0}");
        }
    }
}