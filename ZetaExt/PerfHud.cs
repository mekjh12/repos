using System;
using System.Diagnostics;
using System.Reflection;

namespace ZetaExt
{
    /// <summary>
    /// 구간별 성능 HUD 전체를 한 곳에서 관리한다: 텍스트 6줄 + 왼쪽 열(CPU / GPU / GC 그래프) + 오른쪽 열(프로세스 메모리 / 프로세스 CPU 그래프) + 색 범례.
    ///
    /// 데이터 출처: GpuTimerManager 의 "Update_xxx", "Render_xxx", "Blit_xxx" 타이머
    ///              (이름이 같은 PerfTimer 와 함께 쓰는 Probe 로 잰 값의 최근 평균).
    ///
    /// 사용법
    ///   생성(GL 컨텍스트가 있는 곳, 예: Init2d) : new PerfHud(addText, setText)
    ///   매 프레임 UpdateFrame                  : Update(deltaSeconds)   // 내부에서 주기(기본 0.5초)로만 갱신
    ///   매 프레임 2D UI 렌더 (블렌딩 켠 상태)    : Render()
    ///   토글(Ctrl+H)                           : Toggle()
    ///   종료                                   : Dispose()
    ///
    /// GC 그래프: 이번 갱신 간격 동안의 Gen0 / Gen1 / Gen2 수집 횟수 (Gen0 횟수에는 상위 세대 수집도 포함된다).
    ///            제목에는 렌더 스레드의 초당 할당량(KB/s)과 관리 힙 크기(MB)를 함께 표시한다.
    ///            할당량은 GC.GetAllocatedBytesForCurrentThread 를 리플렉션으로 한 번 찾아 쓴다 (4.7.2 참조 어셈블리에는 없고
    ///            4.8 런타임에는 있다). 없으면 할당량은 0 으로 표시한다.
    ///            이 HUD 자신의 문자열 할당도 포함되므로 값이 0 이 되지는 않는다 (대략의 기준선).
    ///
    /// 프로세스 메모리 그래프: Private 바이트 / 작업 집합 / 관리 힙(MB).  프로세스 CPU 그래프: 전체 프로세서 대비 합계 / User / Kernel (%).
    ///            Visual Studio 진단 도구와 같은 종류의 값이며 ProcessStats 가 Win32 API 로 할당 없이 읽는다.
    ///
    /// 범례는 그래프 오른쪽에 세로로 놓이며, 색 견본(사각형)은 그래프 선 색과 같은 색으로 PerfGraphHud 가 그리고
    /// 이름은 HUD 텍스트가 옆에 쓴다 (HUD 텍스트는 한 가지 색이라 색 견본을 따로 그린다).
    ///
    /// UiText2 에 의존하지 않도록 텍스트 추가/갱신은 델리게이트로 받는다.
    /// 호출 규칙: 모든 메서드는 GL 컨텍스트가 현재인 스레드에서 호출한다.
    /// </summary>
    public sealed class PerfHud : IDisposable
    {
        /// <summary>HUD 텍스트 추가. initialText 가 null 이면 빈 텍스트로 만든다.</summary>
        public delegate void AddTextFunc(string id, float x, float y, float fontSize, int maxChars, string initialText);

        /// <summary>HUD 텍스트 내용 갱신.</summary>
        public delegate void SetTextFunc(string id, string text);

        /// <summary>배치와 목표 FPS 설정. 기본값은 지금 화면 구성과 같다.</summary>
        public sealed class Settings
        {
            /// <summary>텍스트 첫 줄과 그래프의 왼쪽 위 기준 위치 (화면 비율, y 는 아래로 증가).</summary>
            public float Left = 0.01f;
            public float Top = 0.11f;

            public float LineStep = 0.02f;       // 텍스트 줄 간격
            public float FontSize = 0.6f;
            public int MaxChars = 64;            // HUD 텍스트 한 줄의 최대 글자 수 (넘으면 잘라서 쓴다)

            public float GraphWidth = 0.14f;
            public float GraphHeight = 0.12f;
            public float TitleSpace = 0.03f;     // 그래프 위의 제목 줄이 차지하는 높이
            public float GraphSpacing = 0.015f;  // CPU 그래프 아래와 GPU 제목 줄 사이 간격
            public float Column2Offset = 0.30f;  // 오른쪽 열(메모리 / 프로세스 CPU 그래프)의 Left 에서의 거리. 왼쪽 열 범례 글자와 겹치면 키운다.

            public float LegendGap = 0.01f;           // 그래프 오른쪽 끝과 범례 사이 간격
            public float SwatchWidth = 0.012f;        // 범례 색 견본 크기
            public float SwatchHeight = 0.008f;
            public float TextCenterOffset = 0.008f;   // HUD 텍스트 y(글자 위쪽 기준)에서 글자 세로 중앙까지의 거리

            public float UpdateInterval = 0.5f;  // 텍스트·그래프 갱신 주기(초). 문자열 할당이 있으므로 길게 둔다.

            public int TargetFpsHigh = 140;      // 5번째 줄·그래프 노란 가로선
            public int TargetFpsLow = 60;        // 6번째 줄·그래프 빨간 가로선

            public string[] DetailTimers = new string[0];   // 따로 보여 줄 타이머의 이름 (Render 의 합계 안에 이미 들어 있는 것)
            public string[] DetailLabels = new string[0];   // 그 타이머를 화면에 쓰는 이름 (DetailTimers 와 같은 수)

            public string IdPrefix = "perf_";    // HUD 텍스트 id 접두사 (다른 텍스트와 겹치지 않게)
        }

        private const string GROUP_UPDATE = "Update";
        private const string GROUP_RENDER = "Render";
        private const string GROUP_BLIT = "Blit";

        // 범례: 0~4 Update / Render / Blit / 높은 FPS 한계 / 낮은 FPS 한계 (CPU 그래프 옆), 5~7 Gen0 / Gen1 / Gen2 (GC 그래프 옆),
        //       8~10 Private / 작업집합 / 관리힙 (메모리 그래프 옆), 11~13 합계 / User / Kernel (프로세스 CPU 그래프 옆)
        private const int LEGEND_COUNT = 14;
        private const int LEGEND_GC_FIRST = 5;
        private const int LEGEND_MEM_FIRST = 8;
        private const int LEGEND_PROC_FIRST = 11;

        private readonly SetTextFunc _setText;
        private readonly Settings _s;
        private readonly PerfGraphHud _graph;

        private readonly double _budgetHighMs;
        private readonly double _budgetLowMs;

        // HUD 텍스트 id
        private readonly string _idUpdate, _idRender, _idBlit, _idTotal, _idHigh, _idLow;
        private readonly string _idCpuTitle, _idGpuTitle, _idGcTitle, _idMemTitle, _idProcTitle;
        private readonly string[] _detailIds;        // 따로 보여 주는 타이머의 줄 (Settings.DetailTimers 의 순서)
        private readonly string[] _legendIds = new string[LEGEND_COUNT];
        private readonly string[] _legendTexts = new string[LEGEND_COUNT];

        // 구간별 최근 평균 (할당 없는 고정 배열): [0]=Update [1]=Render [2]=Blit
        private readonly double[] _cpu = new double[3];
        private readonly double[] _gpu = new double[3];

        // GC 통계: 직전 갱신 시점의 누적값 (이번 간격의 변화량 = 현재 - 직전)
        private int _lastGen0, _lastGen1, _lastGen2;
        private long _lastAllocBytes;
        private long _lastGcTicks;

        // GC.GetAllocatedBytesForCurrentThread 는 4.7.2 참조 어셈블리에 없어 컴파일 타임 호출이 불가능하다.
        // 실행 중 런타임에 있으면(4.8 등) 델리게이트로 한 번만 바인딩하고, 없으면 null.
        private static readonly Func<long> s_allocReader = CreateAllocReader();

        private static Func<long> CreateAllocReader()
        {
            try
            {
                MethodInfo m = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread",
                    BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
                if (m == null) return null;
                return (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), m);
            }
            catch
            {
                return null;
            }
        }

        private static long ReadAllocBytes()
        {
            Func<long> f = s_allocReader;
            return f != null ? f() : 0L;
        }

        private readonly ProcessStats _proc = new ProcessStats();

        private bool _visible = false;
        private float _timer;

        // ─────────────────────────────────────────────────────────────
        public PerfHud(AddTextFunc addText, SetTextFunc setText, Settings settings = null)
        {
            if (addText == null) throw new ArgumentNullException(nameof(addText));
            if (setText == null) throw new ArgumentNullException(nameof(setText));

            _setText = setText;
            _s = settings ?? new Settings();

            _budgetHighMs = 1000.0 / _s.TargetFpsHigh;
            _budgetLowMs = 1000.0 / _s.TargetFpsLow;

            string p = _s.IdPrefix;
            _idUpdate = p + "update";
            _idRender = p + "render";
            _idBlit = p + "blit";
            _idTotal = p + "total";
            _idHigh = p + "fps_high";
            _idLow = p + "fps_low";
            _idCpuTitle = p + "cpu_title";
            _idGpuTitle = p + "gpu_title";
            _idGcTitle = p + "gc_title";
            _idMemTitle = p + "mem_title";
            _idProcTitle = p + "proc_title";

            // ── 텍스트 6줄: Update / Render / Blit / 합계 / 140FPS 한계 / 60FPS 한계
            string[] lineIds = { _idUpdate, _idRender, _idBlit, _idTotal, _idHigh, _idLow };
            for (int i = 0; i < lineIds.Length; i++)
                addText(lineIds[i], _s.Left, _s.Top + i * _s.LineStep, _s.FontSize, _s.MaxChars, null);

            // ── 따로 보여 주는 타이머
            _detailIds = new string[_s.DetailTimers.Length];
            for (int i = 0; i < _detailIds.Length; i++)
            {
                _detailIds[i] = p + "detail" + i;
                addText(_detailIds[i], _s.Left, _s.Top + (lineIds.Length + i) * _s.LineStep, _s.FontSize, _s.MaxChars, null);
            }

            // ── 그래프: CPU 가 위, GPU 가 그 아래. 각 그래프 위에 제목 줄이 있다.
            float afterLines = _s.Top + (lineIds.Length + _detailIds.Length) * _s.LineStep;

            float cpuTitleY = afterLines + 0.005f;
            float cpuTop = afterLines + _s.TitleSpace;

            float gpuTitleY = cpuTop + _s.GraphHeight + _s.GraphSpacing + 0.005f;
            float gpuTop = cpuTop + _s.GraphHeight + _s.GraphSpacing + _s.TitleSpace;

            float gcTitleY = gpuTop + _s.GraphHeight + _s.GraphSpacing + 0.005f;
            float gcTop = gpuTop + _s.GraphHeight + _s.GraphSpacing + _s.TitleSpace;

            // 오른쪽 열: 메모리 그래프는 CPU 그래프 줄, 프로세스 CPU 그래프는 GPU 그래프 줄에 맞춘다.
            float left2 = _s.Left + _s.Column2Offset;

            addText(_idCpuTitle, _s.Left, cpuTitleY, _s.FontSize, _s.MaxChars, null);
            addText(_idGpuTitle, _s.Left, gpuTitleY, _s.FontSize, _s.MaxChars, null);
            addText(_idGcTitle, _s.Left, gcTitleY, _s.FontSize, _s.MaxChars, null);
            addText(_idMemTitle, left2, cpuTitleY, _s.FontSize, _s.MaxChars, null);
            addText(_idProcTitle, left2, gpuTitleY, _s.FontSize, _s.MaxChars, null);

            PerfGraphHud.GraphRect[] rects = new PerfGraphHud.GraphRect[5];
            rects[PerfGraphHud.GRAPH_CPU] = new PerfGraphHud.GraphRect(_s.Left, cpuTop, _s.GraphWidth, _s.GraphHeight);
            rects[PerfGraphHud.GRAPH_GPU] = new PerfGraphHud.GraphRect(_s.Left, gpuTop, _s.GraphWidth, _s.GraphHeight);
            rects[PerfGraphHud.GRAPH_GC] = new PerfGraphHud.GraphRect(_s.Left, gcTop, _s.GraphWidth, _s.GraphHeight);
            rects[PerfGraphHud.GRAPH_MEM] = new PerfGraphHud.GraphRect(left2, cpuTop, _s.GraphWidth, _s.GraphHeight);
            rects[PerfGraphHud.GRAPH_PROC] = new PerfGraphHud.GraphRect(left2, gpuTop, _s.GraphWidth, _s.GraphHeight);

            _graph = new PerfGraphHud((float)_budgetHighMs, (float)_budgetLowMs, rects);

            // ── 범례: 그래프 오른쪽에 세로로. 색 견본(그래프 선과 같은 색) + 이름 텍스트
            _legendTexts[0] = "Update";
            _legendTexts[1] = "Render";
            _legendTexts[2] = "Blit";
            _legendTexts[3] = $"{_s.TargetFpsHigh}FPS 한계 {_budgetHighMs:F2}ms";
            _legendTexts[4] = $"{_s.TargetFpsLow}FPS 한계 {_budgetLowMs:F2}ms";
            _legendTexts[5] = "Gen0";
            _legendTexts[6] = "Gen1";
            _legendTexts[7] = "Gen2";
            _legendTexts[8] = "Private";
            _legendTexts[9] = "작업집합";
            _legendTexts[10] = "관리힙";
            _legendTexts[11] = "합계";
            _legendTexts[12] = "User";
            _legendTexts[13] = "Kernel";

            PerfGraphHud.GraphRect[] swatches = new PerfGraphHud.GraphRect[LEGEND_COUNT];

            for (int i = 0; i < LEGEND_COUNT; i++)
            {
                // 어느 그래프 옆인지에 따라 왼쪽 열 / 오른쪽 열, 시작 줄이 정해진다
                float graphLeft, firstRowY;
                int firstIndex;
                if (i < LEGEND_GC_FIRST) { graphLeft = _s.Left; firstRowY = cpuTop; firstIndex = 0; }
                else if (i < LEGEND_MEM_FIRST) { graphLeft = _s.Left; firstRowY = gcTop; firstIndex = LEGEND_GC_FIRST; }
                else if (i < LEGEND_PROC_FIRST) { graphLeft = left2; firstRowY = cpuTop; firstIndex = LEGEND_MEM_FIRST; }
                else { graphLeft = left2; firstRowY = gpuTop; firstIndex = LEGEND_PROC_FIRST; }

                float legendLeft = graphLeft + _s.GraphWidth + _s.LegendGap;
                float textLeft = legendLeft + _s.SwatchWidth + 0.005f;
                float rowY = firstRowY + (i - firstIndex) * _s.LineStep;
                _legendIds[i] = p + "legend" + i;

                addText(_legendIds[i], textLeft, rowY, _s.FontSize, _s.MaxChars, _legendTexts[i]);

                // 글자 세로 중앙에 색 견본의 중앙을 맞춘다
                float swatchTop = rowY + _s.TextCenterOffset - _s.SwatchHeight * 0.5f;
                swatches[i] = new PerfGraphHud.GraphRect(legendLeft, swatchTop, _s.SwatchWidth, _s.SwatchHeight);
            }
            _graph.SetLegend(swatches);

            ResetGcBaseline();
            _proc.Reset();
            _timer = _s.UpdateInterval;   // 첫 Update 에서 바로 한 번 갱신

            // 꺼진 상태(_visible == false)로 시작하므로 Hide() 는 값이 같아 아무것도 하지 않는다.
            // 그래서 여기서 직접 비워 둔다 (안 그러면 라벨·범례 글자와 id 문구가 첫 화면에 남는다).
            _graph.Visible = false;
            ClearTexts();
        }

        // ── 표시 여부 ─────────────────────────────────────────────────
        public bool Visible
        {
            get { return _visible; }
            set
            {
                if (_visible == value) return;
                _visible = value;
                _graph.Visible = value;

                if (value)
                {
                    ResetGcBaseline();
                    _proc.Reset();

                    for (int i = 0; i < LEGEND_COUNT; i++)
                        _setText(_legendIds[i], _legendTexts[i]);

                    _timer = _s.UpdateInterval;   // 켜자마자 다음 Update 에서 값을 채운다
                }
                else
                {
                    ClearTexts();
                }
            }
        }

        public void Toggle() { Visible = !Visible; }

        public void Hide() { Visible = false; }
        public void Show() { Visible = true; }

        // ── 매 프레임 ─────────────────────────────────────────────────
        /// <summary>UpdateFrame 에서 호출. 설정한 주기마다 텍스트를 갱신하고 그래프에 한 점을 추가한다.</summary>
        public void Update(float deltaSeconds)
        {
            if (!_visible) return;

            _timer += deltaSeconds;
            if (_timer < _s.UpdateInterval) return;
            _timer = 0f;

            Refresh();
        }

        /// <summary>2D UI 렌더 단계(블렌딩 켬, 깊이 테스트·컬링 끔)에서 호출. 그래프와 범례 색 견본만 그린다 (텍스트는 HUD 패널이 그린다).</summary>
        public void Render()
        {
            _graph.Render();
        }

        // ── 갱신 ──────────────────────────────────────────────────────
        private void Refresh()
        {
            // GC 변화량은 수집 중이어도 매번 기준값을 갱신해 둔다 (그래야 다음 간격이 여러 간격으로 부풀지 않는다)
            ReadGcDelta(out int d0, out int d1, out int d2, out double allocKBps, out double heapMB);

            _proc.Read(out double pTotal, out double pUser, out double pKernel, out double privMB, out double wsMB);

            double cpuTotal = 0, gpuTotal = 0;
            bool ready = true;

            ready &= SetGroupLine(_idUpdate, GROUP_UPDATE, 0, ref cpuTotal, ref gpuTotal);
            ready &= SetGroupLine(_idRender, GROUP_RENDER, 1, ref cpuTotal, ref gpuTotal);
            ready &= SetGroupLine(_idBlit, GROUP_BLIT, 2, ref cpuTotal, ref gpuTotal);

            Set(_idTotal, ready
                ? $"합계    CPU {cpuTotal:F2}ms  GPU {gpuTotal:F2}ms"
                : "합계    (수집중)");

            // CPU 와 GPU 는 파이프라인으로 겹쳐 돌아가므로 프레임 시간은 둘 중 느린 쪽이 좌우한다
            double worst = Math.Max(cpuTotal, gpuTotal);
            SetBudgetLine(_idHigh, _s.TargetFpsHigh, _budgetHighMs, ready, worst);
            SetBudgetLine(_idLow, _s.TargetFpsLow, _budgetLowMs, ready, worst);

            for (int i = 0; i < _detailIds.Length; i++)
                Set(_detailIds[i], GpuTimerManager.TryGet(_s.DetailTimers[i], out double cpu, out double gpu)
                    ? $"- {_s.DetailLabels[i]}  CPU {cpu:F2}ms  GPU {gpu:F2}ms" : $"- {_s.DetailLabels[i]}  (쉼)");

            // 세 구간이 모두 수집됐을 때만 그래프에 한 점 추가 (수집 중이면 건너뜀)
            if (ready)
            {
                const int CPU = PerfGraphHud.GRAPH_CPU, GPU = PerfGraphHud.GRAPH_GPU, GC_G = PerfGraphHud.GRAPH_GC,
                          MEM = PerfGraphHud.GRAPH_MEM, PROC = PerfGraphHud.GRAPH_PROC;

                for (int i = 0; i < 3; i++)
                {
                    _graph.SetValue(CPU, i, (float)_cpu[i]);
                    _graph.SetValue(GPU, i, (float)_gpu[i]);
                }
                _graph.SetValue(GC_G, 0, d0);
                _graph.SetValue(GC_G, 1, d1);
                _graph.SetValue(GC_G, 2, d2);
                _graph.SetValue(MEM, 0, (float)privMB);
                _graph.SetValue(MEM, 1, (float)wsMB);
                _graph.SetValue(MEM, 2, (float)heapMB);
                _graph.SetValue(PROC, 0, (float)pTotal);
                _graph.SetValue(PROC, 1, (float)pUser);
                _graph.SetValue(PROC, 2, (float)pKernel);
                _graph.Commit();

                Set(_idCpuTitle, $"CPU (0~{_graph.GetYMax(CPU):F0}ms)");
                Set(_idGpuTitle, $"GPU (0~{_graph.GetYMax(GPU):F0}ms)");
                Set(_idGcTitle, $"GC 횟수 (0~{_graph.GetYMax(GC_G):F0})  할당 {allocKBps:F0}KB/s  힙 {heapMB:F1}MB");
                Set(_idMemTitle, $"프로세스 메모리 (0~{_graph.GetYMax(MEM):F0}MB)  Private {privMB:F0}MB");
                Set(_idProcTitle, $"프로세스 CPU (0~{_graph.GetYMax(PROC):F0}%)  합계 {pTotal:F1}%");
            }
        }

        // ── GC 통계 ───────────────────────────────────────────────────
        /// <summary>현재 GC 누적값을 기준값으로 잡는다 (생성 직후, HUD 를 다시 켤 때).</summary>
        private void ResetGcBaseline()
        {
            _lastGen0 = GC.CollectionCount(0);
            _lastGen1 = GC.CollectionCount(1);
            _lastGen2 = GC.CollectionCount(2);
            _lastAllocBytes = ReadAllocBytes();
            _lastGcTicks = Stopwatch.GetTimestamp();
        }

        /// <summary>직전 호출 이후의 GC 수집 횟수 변화와 초당 할당량(KB/s), 현재 관리 힙 크기(MB)를 구하고 기준값을 갱신한다. 할당 없음.</summary>
        private void ReadGcDelta(out int d0, out int d1, out int d2, out double allocKBps, out double heapMB)
        {
            int g0 = GC.CollectionCount(0);
            int g1 = GC.CollectionCount(1);
            int g2 = GC.CollectionCount(2);
            long alloc = ReadAllocBytes();
            long now = Stopwatch.GetTimestamp();

            double seconds = (now - _lastGcTicks) / (double)Stopwatch.Frequency;
            if (seconds < 0.001) seconds = 0.001;

            d0 = g0 - _lastGen0;
            d1 = g1 - _lastGen1;
            d2 = g2 - _lastGen2;
            allocKBps = (alloc - _lastAllocBytes) / 1024.0 / seconds;
            heapMB = GC.GetTotalMemory(false) / (1024.0 * 1024.0);   // false: 수집을 일으키지 않고 현재 값만 읽는다

            _lastGen0 = g0;
            _lastGen1 = g1;
            _lastGen2 = g2;
            _lastAllocBytes = alloc;
            _lastGcTicks = now;
        }

        /// <summary>한 구간의 CPU·GPU 평균을 한 줄에 쓰고 합계에 더한다. 수집 중이면 false.</summary>
        private bool SetGroupLine(string id, string group, int slot, ref double cpuTotal, ref double gpuTotal)
        {
            bool ok = GpuTimerManager.TryGetGroup(group, out double cpu, out double gpu);
            if (ok)
            {
                cpuTotal += cpu;
                gpuTotal += gpu;
                _cpu[slot] = cpu;
                _gpu[slot] = gpu;
            }

            Set(id, ok
                ? $"{group,-7} CPU {cpu:F2}ms  GPU {gpu:F2}ms"
                : $"{group,-7} (수집중)");
            return ok;
        }

        /// <summary>목표 FPS 의 프레임 시간 한계값과, 현재 합계가 그 안에 드는지를 한 줄로 쓴다.</summary>
        private void SetBudgetLine(string id, int targetFps, double budgetMs, bool ready, double worstMs)
        {
            string status = !ready ? ""
                : worstMs <= budgetMs ? $"OK (여유 {budgetMs - worstMs:F2}ms)"
                : $"초과 +{worstMs - budgetMs:F2}ms";

            Set(id, $"{targetFps}FPS 한계 {budgetMs:F2}ms  {status}");
        }

        private void ClearTexts()
        {
            Set(_idUpdate, "");
            Set(_idRender, "");
            Set(_idBlit, "");
            Set(_idTotal, "");
            Set(_idHigh, "");
            Set(_idLow, "");
            Set(_idCpuTitle, "");
            Set(_idGpuTitle, "");
            Set(_idGcTitle, "");
            Set(_idMemTitle, "");
            Set(_idProcTitle, "");
            for (int i = 0; i < _detailIds.Length; i++) Set(_detailIds[i], "");

            for (int i = 0; i < LEGEND_COUNT; i++)
                Set(_legendIds[i], "");
        }

        /// <summary>HUD 텍스트의 maxChars 한도를 넘지 않게 잘라서 쓴다.</summary>
        private void Set(string id, string text)
        {
            if (text.Length > _s.MaxChars)
                text = text.Substring(0, _s.MaxChars);

            _setText(id, text);
        }

        // ─────────────────────────────────────────────────────────────
        public void Dispose()
        {
            _graph.Dispose();
        }
    }
}