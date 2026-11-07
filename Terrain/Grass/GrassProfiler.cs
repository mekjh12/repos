using OpenGL;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Terrain.Grass
{
    /// <summary>
    /// 풀 렌더링 GPU/CPU 시간 측정 → 콘솔 출력.
    /// <para>
    /// OpenGL.Net 의 QueryCounter / GetQueryObject 64비트 오버로드가 버전마다 이름이 달라
    /// P/Invoke 로 직접 호출한다. 드라이버가 GL_ARB_timer_query 를 지원하면 작동한다.
    /// 지원하지 않으면 Enabled 를 false 로 자동 전환한다.
    /// </para>
    /// <para>
    /// 결과는 RING 프레임 뒤에 읽는다. 같은 프레임에 읽으면 CPU 가 GPU 를 기다린다.
    /// 준비되지 않은 샘플은 버리지 않고 다음 Collect() 에서 다시 시도한다.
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

        // ── 슬롯 관리 ────────────────────────────────────────────────
        private const int RING = 6;    // 더 넉넉하게
        private const int MARKS = 3;    // 0: 생성 시작, 1: 생성 끝, 2: 드로우 끝

        private readonly uint[] _queries;
        private readonly uint[] _countBuf;

        // 슬롯 상태
        private enum SlotState { Free, Issued, Ready }
        private readonly SlotState[] _state;
        private readonly double[] _gen;    // ms
        private readonly double[] _draw;   // ms
        private readonly long[] _blades;

        private int _writeSlot;   // 다음 발행 슬롯

        // CPU 제출 시간
        private readonly Stopwatch _sw = new Stopwatch();
        private double _cpuThisFrame;

        // 누적
        private double _sumGpuGen, _sumGpuDraw, _sumCpu;
        private double _maxGpuTotal;
        private long _sumBlades;
        private int _gpuSamples, _cpuSamples;
        private readonly Stopwatch _printTimer = Stopwatch.StartNew();

        private readonly int _maxBuckets;
        private readonly int _cmdBytes;          // 명령 버퍼 전체 크기 (명령 maxBuckets × 20B + 풀잎 수 maxBuckets × 4B)
        private readonly uint[] _cmdTmp;          // 읽기용 (maxBuckets × 6 uint)
        private readonly long[] _sumLod;          // 버킷별 누적 풀잎 수
        private readonly uint[] _caps;            // 버킷별 용량 (instanceCount 를 이 값으로 클램프)
        private readonly string[] _labels;        // 버킷 표시 이름
        private readonly bool[] _overflow;        // 출력 구간 안에 넘친 적이 있는 버킷
        private int _bucketCount;

        public bool Enabled { get; set; } = true;
        public double PrintIntervalSec { get; set; } = 2.0;

        /// <param name="maxBuckets">버킷 최대 개수 (명령 버퍼에 있는 명령 수)</param>
        public GrassProfiler(int maxBuckets)
        {
            _maxBuckets = maxBuckets;
            _cmdBytes = maxBuckets * 6 * sizeof(uint);
            _cmdTmp = new uint[maxBuckets * 6];
            _sumLod = new long[maxBuckets];
            _caps = new uint[maxBuckets];
            _labels = new string[maxBuckets];
            _overflow = new bool[maxBuckets];
            _bucketCount = 0;
            LoadGlFunctions();
            if (!_glSupported)
            {
                Console.WriteLine("[Grass] GL_ARB_timer_query 미지원 — GPU 타이머 비활성화");
                Enabled = false;
            }

            _queries = new uint[RING * MARKS];
            _countBuf = new uint[RING];
            _state = new SlotState[RING];
            _gen = new double[RING];
            _draw = new double[RING];
            _blades = new long[RING];

            if (_glSupported) Gl.GenQueries(_queries);

            Gl.GenBuffers(_countBuf);
            for (int i = 0; i < RING; i++)
            {
                Gl.BindBuffer(BufferTarget.CopyWriteBuffer, _countBuf[i]);
                Gl.BufferData(BufferTarget.CopyWriteBuffer, (uint)_cmdBytes,
                              IntPtr.Zero, BufferUsage.StreamRead);
            }
            Gl.BindBuffer(BufferTarget.CopyWriteBuffer, 0);
        }

        /// <summary>
        /// 버킷 표가 바뀌었을 때 호출한다. 누적값을 비운다 (바뀌기 전 표로 쌓인 수치가 섞이지 않게).
        /// </summary>
        public void SetBuckets(int count, uint[] caps, string[] labels)
        {
            _bucketCount = Math.Min(count, _maxBuckets);
            for (int b = 0; b < _maxBuckets; b++)
            {
                _caps[b] = b < _bucketCount ? caps[b] : 0u;
                _labels[b] = b < _bucketCount ? labels[b] : null;
                _sumLod[b] = 0;
                _overflow[b] = false;
            }
            _sumGpuGen = _sumGpuDraw = _sumCpu = _maxGpuTotal = 0.0;
            _sumBlades = 0;
            _gpuSamples = _cpuSamples = 0;
        }

        // ── 구간 표시 ────────────────────────────────────────────────

        public void BeginGenerate()
        {
            if (!Enabled) return;
            CollectReady();   // 발행 전에 준비된 슬롯 수집
            _glQueryCounter(_queries[_writeSlot * MARKS + 0], GL_TIMESTAMP);
            _sw.Restart();
        }

        public void EndGenerate()
        {
            if (!Enabled) return;
            _cpuThisFrame = _sw.Elapsed.TotalMilliseconds;
            _glQueryCounter(_queries[_writeSlot * MARKS + 1], GL_TIMESTAMP);
            _sw.Restart();
        }

        /// <param name="cmdBuffer">간접 드로우 명령 버퍼 (LOD 마다 20B, instanceCount 는 각 명령의 offset 4B)</param>
        public void EndDraw(uint cmdBuffer)
        {
            if (!Enabled) return;

            _cpuThisFrame += _sw.Elapsed.TotalMilliseconds;
            _sumCpu += _cpuThisFrame;
            _cpuSamples++;

            // 명령 버퍼 전체 GPU 복사 (버킷별 instanceCount 를 나중에 읽는다)
            Gl.BindBuffer(BufferTarget.CopyReadBuffer, cmdBuffer);
            Gl.BindBuffer(BufferTarget.CopyWriteBuffer, _countBuf[_writeSlot]);
            Gl.CopyBufferSubData(BufferTarget.CopyReadBuffer, BufferTarget.CopyWriteBuffer,
                                 IntPtr.Zero, IntPtr.Zero, (uint)_cmdBytes);
            Gl.BindBuffer(BufferTarget.CopyReadBuffer, 0);
            Gl.BindBuffer(BufferTarget.CopyWriteBuffer, 0);

            _glQueryCounter(_queries[_writeSlot * MARKS + 2], GL_TIMESTAMP);
            _state[_writeSlot] = SlotState.Issued;

            // 다음 슬롯 — Issued 상태면 건너뜀 (뒤에서 CollectReady 가 처리)
            int next = (_writeSlot + 1) % RING;
            int tries = 0;
            while (_state[next] == SlotState.Issued && tries++ < RING)
                next = (next + 1) % RING;
            _writeSlot = next;

            PrintIfDue();
        }

        // ── 수집 ─────────────────────────────────────────────────────

        private void CollectReady()
        {
            for (int s = 0; s < RING; s++)
            {
                if (_state[s] != SlotState.Issued) continue;

                _glGetQueryObjectui64(_queries[s * MARKS + 2],
                                      GL_QUERY_RESULT_AVAILABLE, out ulong avail);
                if (avail == 0) continue;

                _glGetQueryObjectui64(_queries[s * MARKS + 0], GL_QUERY_RESULT, out ulong t0);
                _glGetQueryObjectui64(_queries[s * MARKS + 1], GL_QUERY_RESULT, out ulong t1);
                _glGetQueryObjectui64(_queries[s * MARKS + 2], GL_QUERY_RESULT, out ulong t2);

                _gen[s] = (t1 - t0) * 1e-6;
                _draw[s] = (t2 - t1) * 1e-6;

                // 버킷별 instanceCount 읽기
                Gl.BindBuffer(BufferTarget.CopyReadBuffer, _countBuf[s]);
                Gl.GetBufferSubData(BufferTarget.CopyReadBuffer, IntPtr.Zero, (uint)_cmdBytes, _cmdTmp);
                Gl.BindBuffer(BufferTarget.CopyReadBuffer, 0);

                long total = 0;
                for (int l = 0; l < _bucketCount; l++)
                {
                    // 풀잎 수는 명령 뒤 구간에 있다 (instanceCount 는 이제 묶음 수)
                    uint raw = _cmdTmp[_maxBuckets * 5 + l];
                    if (raw > _caps[l]) _overflow[l] = true;
                    long n = Math.Min(raw, _caps[l]);
                    _sumLod[l] += n;
                    total += n;
                }
                _blades[s] = total;

                _sumGpuGen += _gen[s];
                _sumGpuDraw += _draw[s];
                _maxGpuTotal = Math.Max(_maxGpuTotal, _gen[s] + _draw[s]);
                _sumBlades += _blades[s];
                _gpuSamples++;

                _state[s] = SlotState.Free;
            }
        }

        private void PrintIfDue()
        {
            if (_printTimer.Elapsed.TotalSeconds < PrintIntervalSec) return;
            _printTimer.Restart();

            if (_gpuSamples == 0)
            {
                // 발행 중인 슬롯 수를 보여줘서 쿼리는 가고 있는지 확인
                int issued = 0;
                foreach (var s in _state) if (s == SlotState.Issued) issued++;
                Console.WriteLine($"[Grass] GPU 결과 대기 중 (Issued 슬롯 {issued}/{RING})");
                return;
            }

            double gen = _sumGpuGen / _gpuSamples;
            double draw = _sumGpuDraw / _gpuSamples;
            double cpu = _cpuSamples > 0 ? _sumCpu / _cpuSamples : 0.0;
            long blade = _gpuSamples > 0 ? _sumBlades / _gpuSamples : 0;
            double nsPerBlade = blade > 0 ? draw * 1e6 / blade : 0.0;

            Console.WriteLine(
                $"[Grass] GPU 생성 {gen,6:F3}ms  드로우 {draw,6:F3}ms  합 {gen + draw,6:F3}ms (최대 {_maxGpuTotal:F3}ms) | " +
                $"CPU 제출 {cpu:F3}ms | 풀잎 {blade:N0}장 ({nsPerBlade:F1}ns/장) [{LodBreakdown()}] | {_gpuSamples}샘플");

            _sumGpuGen = _sumGpuDraw = _sumCpu = _maxGpuTotal = 0.0;
            _sumBlades = 0;
            for (int l = 0; l < _maxBuckets; l++) { _sumLod[l] = 0; _overflow[l] = false; }
            _gpuSamples = _cpuSamples = 0;
        }

        /// <summary>버킷별 평균 풀잎 수 "0~3m(마디5) a / 3~7m(마디5) b / …". 넘친 버킷은 (넘침) 표시.</summary>
        private string LodBreakdown()
        {
            var sb = new System.Text.StringBuilder();
            for (int l = 0; l < _bucketCount; l++)
            {
                if (l > 0) sb.Append(" / ");
                sb.Append(_labels[l] ?? ("B" + l)).Append(' ')
                  .Append((_sumLod[l] / Math.Max(_gpuSamples, 1)).ToString("N0"));
                if (_overflow[l]) sb.Append("(넘침)");   // 콘솔 코드페이지에서 특수 기호가 ? 로 깨지므로 글자로
            }
            return sb.ToString();
        }

        public void Dispose()
        {
            if (_glSupported && _queries != null) Gl.DeleteQueries(_queries);
            if (_countBuf != null) Gl.DeleteBuffers(_countBuf);
        }
    }
}