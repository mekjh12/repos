using OpenGL;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Terrain.Grass
{
    /// <summary>
    /// 풀 렌더링 GPU/CPU 시간 세부 측정 → 콘솔 출력.
    /// <para>
    /// GL_TIMESTAMP(glQueryCounter) 마크를 명령 흐름 사이사이에 찍고, 이웃한 두 마크의 차이를 구간 시간으로 본다.
    /// 타임스탬프는 GL_TIME_ELAPSED 와 달리 중첩 제한이 없어서, 바깥에서 GpuTimerManager("Render3d") 가
    /// 재고 있어도 충돌하지 않는다.
    /// </para>
    /// <para>
    /// 마크 순서 (찍힌 것만 이어서 계산, 안 찍힌 마크는 0ms)
    ///   GEN_BEGIN → GEN_SETUP → GEN_END → DRAW_BEGIN → PRE[0..n-1] → MAIN[0..n-1] → DRAW_END
    ///   · 준비     : UpdateBuckets + ResetCommand (명령 버퍼 클리어)
    ///   · 디스패치 : 존별 컴퓨트 + 배리어
    ///   · 사이     : 생성과 드로우 사이에 다른 패스가 그린 시간 (풀 비용 아님, 참고용)
    ///   · 프리[b]  : 버킷 b 뎁스 프리패스
    ///   · 본[b]    : 버킷 b G-버퍼 패스 (첫 버킷은 상태 설정 포함)
    ///   · 마무리   : 상태 복원
    /// </para>
    /// <para>
    /// 결과는 RING 프레임 안에서 준비된 슬롯만 읽는다. 같은 프레임에 읽으면 CPU 가 GPU 를 기다린다.
    /// </para>
    /// </summary>
    public class GrassProfiler : IDisposable
    {
        // ── GL 함수 직접 바인딩 ──────────────────────────────────────
        [DllImport("opengl32.dll")] private static extern IntPtr wglGetProcAddress(string name);

        private delegate void GlQueryCounterFn(uint id, uint target);
        private delegate void GlGetQueryObjectui64Fn(uint id, uint pname, out ulong param);

        private static GlQueryCounterFn _glQueryCounter;
        private static GlGetQueryObjectui64Fn _glGetQueryObjectui64;

        private const uint GL_TIMESTAMP = 0x8E28;
        private const uint GL_QUERY_RESULT_AVAILABLE = 0x8867;
        private const uint GL_QUERY_RESULT = 0x8866;

        private static bool _glLoaded;
        private static bool _glSupported;

        private static void LoadGlFunctions()
        {
            if (_glLoaded) return;
            _glLoaded = true;
            try
            {
                IntPtr p0 = wglGetProcAddress("glQueryCounter");
                IntPtr p1 = wglGetProcAddress("glGetQueryObjectui64v");
                if (p0 == IntPtr.Zero || p1 == IntPtr.Zero) { _glSupported = false; return; }
                _glQueryCounter = Marshal.GetDelegateForFunctionPointer<GlQueryCounterFn>(p0);
                _glGetQueryObjectui64 = Marshal.GetDelegateForFunctionPointer<GlGetQueryObjectui64Fn>(p1);
                _glSupported = true;
            }
            catch { _glSupported = false; }
        }

        // ── 마크 번호 ────────────────────────────────────────────────
        private const int M_GEN_BEGIN = 0;
        private const int M_GEN_SETUP = 1;
        private const int M_GEN_END = 2;
        private const int M_DRAW_BEGIN = 3;
        private const int M_PRE0 = 4;              // PRE[b]  = M_PRE0 + b
        private readonly int M_MAIN0;              // MAIN[b] = M_MAIN0 + b
        private readonly int M_DRAW_END;
        private readonly int _marks;               // 슬롯당 마크 수

        // ── 슬롯 관리 ────────────────────────────────────────────────
        private const int RING = 6;

        private enum SlotState { Free, Open, Issued }

        private readonly uint[] _queries;          // RING × _marks
        private readonly bool[] _issued;           // RING × _marks
        private readonly uint[] _countBuf;         // 슬롯별 명령 버퍼 사본
        private readonly SlotState[] _state;
        private readonly int[] _slotVersion;       // 슬롯을 찍을 때의 버킷 표 버전
        private readonly double[] _slotCpuGen;
        private readonly double[] _slotCpuDraw;
        private readonly ulong[] _stamp;           // 수집용 임시 (_marks)
        private readonly double[] _dur;            // 수집용 임시 (_marks) — 마크 k 로 끝나는 구간 ms

        private int _writeSlot;
        private bool _frameOpen;                   // 이번 프레임을 재고 있는가 (슬롯이 모자라면 건너뛴다)

        // ── 버킷 ─────────────────────────────────────────────────────
        private readonly int _maxBuckets;
        private readonly int _cmdBytes;            // 명령 maxBuckets × 20B + 풀잎 수 maxBuckets × 4B
        private readonly uint[] _cmdTmp;
        private readonly uint[] _caps;
        private readonly string[] _labels;
        private readonly bool[] _overflow;
        private int _bucketCount;
        private int _tableVersion;

        // ── 누적 ─────────────────────────────────────────────────────
        private readonly double[] _sumDur;         // 마크별 구간 누적 ms
        private readonly long[] _sumLod;           // 버킷별 누적 풀잎 수
        private double _sumCpuGen, _sumCpuDraw;
        private double _maxGpuTotal;
        private long _sumBlades;
        private int _samples;
        private int _skippedFrames;

        // ── CPU 제출 시간 ────────────────────────────────────────────
        private readonly Stopwatch _sw = new Stopwatch();
        private double _cpuGen, _cpuDraw;
        private readonly Stopwatch _printTimer = Stopwatch.StartNew();
        private readonly StringBuilder _sb = new StringBuilder(2048);

        public bool Enabled { get; set; } = true;
        public double PrintIntervalSec { get; set; } = 2.0;

        /// <param name="maxBuckets">버킷 최대 개수 (명령 버퍼에 있는 명령 수)</param>
        public GrassProfiler(int maxBuckets)
        {
            _maxBuckets = maxBuckets;
            M_MAIN0 = M_PRE0 + maxBuckets;
            M_DRAW_END = M_MAIN0 + maxBuckets;
            _marks = M_DRAW_END + 1;

            _cmdBytes = maxBuckets * 6 * sizeof(uint);
            _cmdTmp = new uint[maxBuckets * 6];
            _caps = new uint[maxBuckets];
            _labels = new string[maxBuckets];
            _overflow = new bool[maxBuckets];
            _sumLod = new long[maxBuckets];

            _queries = new uint[RING * _marks];
            _issued = new bool[RING * _marks];
            _countBuf = new uint[RING];
            _state = new SlotState[RING];
            _slotVersion = new int[RING];
            _slotCpuGen = new double[RING];
            _slotCpuDraw = new double[RING];
            _stamp = new ulong[_marks];
            _dur = new double[_marks];
            _sumDur = new double[_marks];

            LoadGlFunctions();
            if (!_glSupported)
            {
                Console.WriteLine("[Grass] GL_ARB_timer_query 미지원 — GPU 타이머 비활성화");
                Enabled = false;
                return;
            }

            Gl.GenQueries(_queries);

            Gl.GenBuffers(_countBuf);
            for (int i = 0; i < RING; i++)
            {
                Gl.BindBuffer(BufferTarget.CopyWriteBuffer, _countBuf[i]);
                Gl.BufferData(BufferTarget.CopyWriteBuffer, (uint)_cmdBytes, IntPtr.Zero, BufferUsage.StreamRead);
            }
            Gl.BindBuffer(BufferTarget.CopyWriteBuffer, 0);
        }

        /// <summary>
        /// 버킷 표가 바뀌었을 때 호출한다. 누적값을 비우고, 바뀌기 전 표로 찍은 슬롯은 버린다.
        /// </summary>
        public void SetBuckets(int count, uint[] caps, string[] labels)
        {
            _bucketCount = Math.Min(count, _maxBuckets);
            for (int b = 0; b < _maxBuckets; b++)
            {
                _caps[b] = b < _bucketCount ? caps[b] : 0u;
                _labels[b] = b < _bucketCount ? labels[b] : null;
            }
            _tableVersion++;
            ResetAccum();
        }

        // ══════════════════════════════════════════════════════════════
        //  마크
        // ══════════════════════════════════════════════════════════════

        public void BeginGenerate()
        {
            if (!Enabled) { _frameOpen = false; return; }

            CollectReady();

            // 지난 프레임에 생성만 하고 드로우가 안 불린 슬롯은 버린다
            if (_state[_writeSlot] == SlotState.Open) _state[_writeSlot] = SlotState.Free;

            // GPU 가 RING 프레임 넘게 밀려 있으면 이번 프레임은 재지 않는다 (아직 안 읽은 슬롯을 덮지 않게)
            if (_state[_writeSlot] != SlotState.Free)
            {
                _frameOpen = false;
                _skippedFrames++;
                return;
            }

            _frameOpen = true;
            _state[_writeSlot] = SlotState.Open;
            Array.Clear(_issued, _writeSlot * _marks, _marks);

            Mark(M_GEN_BEGIN);
            _sw.Restart();
        }

        /// <summary>UpdateBuckets + ResetCommand 직후.</summary>
        public void MarkGenerateSetup() => Mark(M_GEN_SETUP);

        public void EndGenerate()
        {
            if (!_frameOpen) return;
            _cpuGen = _sw.Elapsed.TotalMilliseconds;
            Mark(M_GEN_END);
        }

        public void BeginDraw()
        {
            if (!_frameOpen) return;
            Mark(M_DRAW_BEGIN);
            _sw.Restart();
        }

        /// <summary>버킷 b 의 뎁스 프리패스 드로우 직후.</summary>
        public void MarkPrepass(int b)
        {
            if (b >= 0 && b < _maxBuckets) Mark(M_PRE0 + b);
        }

        /// <summary>버킷 b 의 본 패스 드로우 직후.</summary>
        public void MarkBucket(int b)
        {
            if (b >= 0 && b < _maxBuckets) Mark(M_MAIN0 + b);
        }

        /// <param name="cmdBuffer">간접 드로우 명령 버퍼 (명령 뒤에 버킷별 풀잎 수)</param>
        public void EndDraw(uint cmdBuffer)
        {
            if (!_frameOpen) return;

            _cpuDraw = _sw.Elapsed.TotalMilliseconds;
            Mark(M_DRAW_END);       // ← 먼저 찍고
            _frameOpen = false;     // ← 그 다음에 닫기

            // 버킷별 풀잎 수를 나중에 읽으려고 명령 버퍼 전체를 GPU 에서 복사해 둔다
            Gl.BindBuffer(BufferTarget.CopyReadBuffer, cmdBuffer);
            Gl.BindBuffer(BufferTarget.CopyWriteBuffer, _countBuf[_writeSlot]);
            Gl.CopyBufferSubData(BufferTarget.CopyReadBuffer, BufferTarget.CopyWriteBuffer,
                                 IntPtr.Zero, IntPtr.Zero, (uint)_cmdBytes);
            Gl.BindBuffer(BufferTarget.CopyReadBuffer, 0);
            Gl.BindBuffer(BufferTarget.CopyWriteBuffer, 0);

            _slotVersion[_writeSlot] = _tableVersion;
            _slotCpuGen[_writeSlot] = _cpuGen;
            _slotCpuDraw[_writeSlot] = _cpuDraw;
            _state[_writeSlot] = SlotState.Issued;
            _writeSlot = (_writeSlot + 1) % RING;

            PrintIfDue();
        }

        private void Mark(int m)
        {
            if (!_frameOpen) return;
            int i = _writeSlot * _marks + m;
            _glQueryCounter(_queries[i], GL_TIMESTAMP);
            _issued[i] = true;
        }

        // ══════════════════════════════════════════════════════════════
        //  수집
        // ══════════════════════════════════════════════════════════════

        private void CollectReady()
        {
            for (int s = 0; s < RING; s++)
            {
                if (_state[s] != SlotState.Issued) continue;

                int baseIdx = s * _marks;
                _glGetQueryObjectui64(_queries[baseIdx + M_DRAW_END], GL_QUERY_RESULT_AVAILABLE, out ulong avail);
                if (avail == 0) continue;

                _state[s] = SlotState.Free;
                if (_slotVersion[s] != _tableVersion) continue;   // 바뀌기 전 버킷 표로 찍은 샘플

                // ── 타임스탬프 → 구간 ────────────────────────────────
                for (int m = 0; m < _marks; m++)
                {
                    _dur[m] = 0.0;
                    if (_issued[baseIdx + m])
                        _glGetQueryObjectui64(_queries[baseIdx + m], GL_QUERY_RESULT, out _stamp[m]);
                }

                ulong prev = _stamp[M_GEN_BEGIN];
                ChainStep(baseIdx, M_GEN_SETUP, ref prev);
                ChainStep(baseIdx, M_GEN_END, ref prev);
                ChainStep(baseIdx, M_DRAW_BEGIN, ref prev);
                for (int b = 0; b < _bucketCount; b++) ChainStep(baseIdx, M_PRE0 + b, ref prev);
                for (int b = 0; b < _bucketCount; b++) ChainStep(baseIdx, M_MAIN0 + b, ref prev);
                ChainStep(baseIdx, M_DRAW_END, ref prev);

                for (int m = 0; m < _marks; m++) _sumDur[m] += _dur[m];

                double gen = (_stamp[M_GEN_END] - _stamp[M_GEN_BEGIN]) * 1e-6;
                double draw = (_stamp[M_DRAW_END] - _stamp[M_DRAW_BEGIN]) * 1e-6;
                _maxGpuTotal = Math.Max(_maxGpuTotal, gen + draw);

                // ── 버킷별 풀잎 수 ───────────────────────────────────
                Gl.BindBuffer(BufferTarget.CopyReadBuffer, _countBuf[s]);
                Gl.GetBufferSubData(BufferTarget.CopyReadBuffer, IntPtr.Zero, (uint)_cmdBytes, _cmdTmp);
                Gl.BindBuffer(BufferTarget.CopyReadBuffer, 0);

                long total = 0;
                for (int b = 0; b < _bucketCount; b++)
                {
                    uint raw = _cmdTmp[_maxBuckets * 5 + b];
                    if (raw > _caps[b]) _overflow[b] = true;
                    long n = Math.Min(raw, _caps[b]);
                    _sumLod[b] += n;
                    total += n;
                }
                _sumBlades += total;

                _sumCpuGen += _slotCpuGen[s];
                _sumCpuDraw += _slotCpuDraw[s];
                _samples++;
            }
        }

        /// <summary>마크 m 이 찍혔으면 앞 마크와의 차이를 구간 시간으로 기록한다.</summary>
        private void ChainStep(int baseIdx, int m, ref ulong prev)
        {
            if (!_issued[baseIdx + m]) return;
            ulong t = _stamp[m];
            _dur[m] = t > prev ? (t - prev) * 1e-6 : 0.0;
            prev = t;
        }

        // ══════════════════════════════════════════════════════════════
        //  출력
        // ══════════════════════════════════════════════════════════════

        private void PrintIfDue()
        {
            if (_printTimer.Elapsed.TotalSeconds < PrintIntervalSec) return;
            _printTimer.Restart();

            if (_samples == 0)
            {
                int issued = 0;
                foreach (var st in _state) if (st == SlotState.Issued) issued++;
                Console.WriteLine($"[Grass] GPU 결과 대기 중 (Issued 슬롯 {issued}/{RING}, 건너뛴 프레임 {_skippedFrames})");
                _skippedFrames = 0;
                return;
            }

            double k = 1.0 / _samples;
            double setup = _sumDur[M_GEN_SETUP] * k;
            double disp = _sumDur[M_GEN_END] * k;
            double gap = _sumDur[M_DRAW_BEGIN] * k;
            double tail = _sumDur[M_DRAW_END] * k;

            double pre = 0.0, main = 0.0;
            for (int b = 0; b < _bucketCount; b++)
            {
                pre += _sumDur[M_PRE0 + b] * k;
                main += _sumDur[M_MAIN0 + b] * k;
            }
            double gen = setup + disp;
            double draw = pre + main + tail;
            long blades = _sumBlades / _samples;

            _sb.Clear();
            _sb.AppendLine($"[Grass] ───── 평균 {_samples}샘플 ─────  합 {gen + draw:F3}ms (최대 {_maxGpuTotal:F3}ms)  풀잎 {blades:N0}장"
                           + (_skippedFrames > 0 ? $"  (건너뛴 프레임 {_skippedFrames})" : ""));
            _sb.AppendLine($"  생성   : 준비 {setup:F3}  디스패치 {disp:F3}  = {gen:F3}ms    CPU {_sumCpuGen * k:F3}ms");
            _sb.AppendLine($"  (사이) : {gap:F3}ms  ← 생성~드로우 사이 다른 패스 (풀 비용 아님)");
            _sb.AppendLine($"  드로우 : 프리 {pre:F3}  본 {main:F3}  마무리 {tail:F3}  = {draw:F3}ms    CPU {_sumCpuDraw * k:F3}ms");
            _sb.AppendLine("  버킷                     풀잎      프리ms     본ms   프리ns/장   본ns/장");

            for (int b = 0; b < _bucketCount; b++)
            {
                long n = _sumLod[b] / _samples;
                double pb = _sumDur[M_PRE0 + b] * k;
                double mb = _sumDur[M_MAIN0 + b] * k;
                string label = (_labels[b] ?? ("B" + b)) + (_overflow[b] ? "(넘침)" : "");

                _sb.Append("  ").Append(PadDisplay(label, 20))
                   .Append($"{n,9:N0}  {pb,8:F3}  {mb,8:F3}  {NsPer(pb, n),9:F1}  {NsPer(mb, n),9:F1}")
                   .AppendLine();
            }
            Console.Write(_sb.ToString());

            ResetAccum();
        }

        private static double NsPer(double ms, long n) => n > 0 ? ms * 1e6 / n : 0.0;

        /// <summary>한글을 2칸으로 쳐서 오른쪽을 공백으로 채운다 (콘솔 열 맞춤).</summary>
        private static string PadDisplay(string s, int width)
        {
            int w = 0;
            foreach (char c in s) w += c >= 0x1100 ? 2 : 1;
            return w >= width ? s + " " : s + new string(' ', width - w);
        }

        private void ResetAccum()
        {
            Array.Clear(_sumDur, 0, _sumDur.Length);
            Array.Clear(_sumLod, 0, _sumLod.Length);
            Array.Clear(_overflow, 0, _overflow.Length);
            _sumCpuGen = _sumCpuDraw = _maxGpuTotal = 0.0;
            _sumBlades = 0;
            _samples = 0;
            _skippedFrames = 0;
        }

        public void Dispose()
        {
            if (_glSupported && _queries != null) Gl.DeleteQueries(_queries);
            if (_glSupported && _countBuf != null) Gl.DeleteBuffers(_countBuf);
        }
    }
}