using OpenGL;
using System;
using System.Diagnostics;

namespace ZetaExt
{
    /// <summary>
    /// 한 프레임 안에서 CPU 가 명령을 보낸 때와 GPU 가 거기에 닿은 때를 같은 시계로 잰다.
    /// - CPU 와 GPU 가 겹쳐 일하는지, 어느 쪽이 기다리는지 본다. 구간마다의 시간은 `GpuTimer` 가 잰다
    /// - 늦음이 언제나 0 보다 크면 GPU 앞에 밀린 명령이 있는 것이다 -> GPU 가 프레임의 길이를 정한다. CPU 를 줄여도 빨라지지 않는다
    /// ! 명령을 `Gl.Flush` 로 나누어 보내지 않는다. 재어 보니 나눈 자리마다 GPU 에 빈틈이 생겨 느려졌다 (2026-12-29, 7.3 -> 8.5 ms)
    /// - 프레임마다 타임스탬프 쿼리 일고여덟 개라 언제나 켜 둔다. 구간 측정을 꺼도 남는다
    /// - 결과는 준비된 것만 읽으므로 GPU 를 기다리지 않는다. 출력할 때 한 번만 두 시계를 맞추느라 기다린다
    /// </summary>
    public static class FrameTimeline
    {
        private const int RING_SIZE = 8;                    // GPU 의 결과를 기다릴 수 있는 프레임 수
        private const int MAX_MARKS = 12;                   // 한 프레임에 남기는 자리의 최대 수
        private const double BLEND = 1.0 / 30.0;            // 평균에 새 프레임을 섞는 비율. 약 30프레임의 평균이 된다
        private const double IDLE_SHARE = 0.25;             // GPU 가 한 프레임에서 이 비율보다 오래 쉬면 CPU 나 드라이버가 늦은 것으로 본다
        private const int CLOCK_TRIES = 5;                  // 두 시계를 맞춰 보는 횟수. 가장 짧게 걸린 것을 쓴다
        private const QueryTarget TIMESTAMP = (QueryTarget)36392;   // GL_TIMESTAMP

        /// <summary>한 프레임의 기록</summary>
        private sealed class Record
        {
            public readonly string[] Names = new string[MAX_MARKS];     // 자리의 이름
            public readonly double[] Cpu = new double[MAX_MARKS];       // CPU 가 보낸 때 (ms)
            public readonly uint[] Queries = new uint[MAX_MARKS];       // GPU 가 닿은 때를 적을 쿼리
            public int Count;                                           // 남긴 자리의 수
            public long Serial;                                         // 프레임 번호
        }

        private static readonly Record[] _ring = new Record[RING_SIZE]; // 기록 링 버퍼
        private static int _writeIndex;                     // 지금 적는 기록
        private static int _pending;                        // 다 적었지만 아직 읽지 않은 기록의 수
        private static bool _isOpen;                        // 지금 프레임을 적고 있는가
        private static bool _isPrintRequested;              // 다음 프레임이 시작될 때 출력할 것인가
        private static long _serial;                        // 프레임 번호

        private static readonly string[] _names = new string[MAX_MARKS];    // 평균을 낸 자리의 이름
        private static readonly double[] _cpu = new double[MAX_MARKS];      // 프레임의 시작에서 잰 CPU 의 때 (ms, 평균)
        private static readonly double[] _gpu = new double[MAX_MARKS];      // 프레임의 시작에서 잰 GPU 의 때 (ms, 평균)
        private static int _count;                          // 평균을 낸 자리의 수. 0 = 아직 없음
        private static double _clockGap;                    // 시작 자리의 GPU 시계 - CPU 시계 (ms, 평균). 두 시계의 차이에 늦게 시작한 만큼이 더해져 있다
        private static double _cpuPeriod;                   // 프레임의 시작에서 다음 시작까지 (CPU, ms, 평균)
        private static double _gpuPeriod;                   // 프레임의 시작에서 다음 시작까지 (GPU, ms, 평균)
        private static double _lastCpuStart;                // 마지막으로 읽은 프레임이 시작한 때 (CPU)
        private static double _lastGpuStart;                // 마지막으로 읽은 프레임이 시작한 때 (GPU)
        private static long _lastSerial = -1;               // 마지막으로 읽은 프레임의 번호

        /// <summary>프레임을 시작한다. 지난 프레임의 기록을 닫는다. GL 컨텍스트가 붙어 있을 때 프레임의 맨 앞에서 부른다.</summary>
        public static void Begin()
        {
            if (_isOpen)
            {
                _isOpen = false;
                _pending++;
                _writeIndex = (_writeIndex + 1) % RING_SIZE;
            }
            Collect();
            if (_isPrintRequested) Print();

            _serial++;
            if (_pending >= RING_SIZE) return;      // GPU 가 너무 뒤처졌다. 이번 프레임은 재지 않는다

            if (_ring[_writeIndex] == null)
            {
                _ring[_writeIndex] = new Record();
                Gl.GenQueries(_ring[_writeIndex].Queries);
            }
            _ring[_writeIndex].Count = 0;
            _ring[_writeIndex].Serial = _serial;
            _isOpen = true;
            Mark("시작");
        }

        /// <summary>지금까지의 명령에 이름을 붙인다. 프레임마다 같은 차례로 부른다.</summary>
        public static void Mark(string name)
        {
            if (!_isOpen) return;

            Record record = _ring[_writeIndex];
            if (record.Count >= MAX_MARKS) return;

            Gl.QueryCounter(record.Queries[record.Count], TIMESTAMP);
            record.Names[record.Count] = name;
            record.Cpu[record.Count] = GetCpuTime();
            record.Count++;
        }

        /// <summary>다음 프레임이 시작될 때 평균을 콘솔에 쓴다. (F7)</summary>
        public static void RequestPrint() => _isPrintRequested = true;

        /// <summary>준비된 기록을 오래된 것부터 읽어 평균에 섞는다.</summary>
        private static void Collect()
        {
            while (_pending > 0)
            {
                Record record = _ring[(_writeIndex - _pending + RING_SIZE) % RING_SIZE];
                Gl.GetQueryObject(record.Queries[record.Count - 1], QueryObjectParameterName.QueryResultAvailable, out int isReady);
                if (isReady == 0) return;

                Add(record);
                _pending--;
            }
        }

        private static void Add(Record record)
        {
            double cpuStart = record.Cpu[0], gpuStart = GetGpuTime(record.Queries[0]);
            bool isNext = record.Serial == _lastSerial + 1;
            double cpuPeriod = cpuStart - _lastCpuStart, gpuPeriod = gpuStart - _lastGpuStart;
            _lastSerial = record.Serial;
            _lastCpuStart = cpuStart;
            _lastGpuStart = gpuStart;
            if (!isNext) return;        // 앞 프레임을 재지 않아 프레임의 길이를 모른다

            bool isSame = _count == record.Count;
            for (int i = 0; i < record.Count && isSame; i++) isSame = _names[i] == record.Names[i];
            double blend = isSame ? BLEND : 1.0;        // 그리는 차례가 바뀌었으면 (버퍼 보기 등) 평균을 새로 낸다
            _count = record.Count;
            for (int i = 0; i < record.Count; i++)
            {
                _names[i] = record.Names[i];
                _cpu[i] += (record.Cpu[i] - cpuStart - _cpu[i]) * blend;
                _gpu[i] += (GetGpuTime(record.Queries[i]) - gpuStart - _gpu[i]) * blend;
            }
            _clockGap += (gpuStart - cpuStart - _clockGap) * blend;
            _cpuPeriod += (cpuPeriod - _cpuPeriod) * blend;
            _gpuPeriod += (gpuPeriod - _gpuPeriod) * blend;
        }

        private static void Print()
        {
            _isPrintRequested = false;
            if (_count == 0)
            {
                Console.WriteLine("[프레임의 흐름] 아직 모은 것이 없다");
                return;
            }

            double late = _clockGap - MeasureClockGap();        // GPU 가 프레임을 시작하기까지 늦은 시간
            _lastSerial = -1;                                   // 시계를 맞추느라 기다린 프레임은 평균에 넣지 않는다
            Console.WriteLine($"[프레임의 흐름] CPU 가 프레임을 시작한 때를 0 으로 잰 시각 (ms, 약 30프레임의 평균)");
            Console.WriteLine(string.Format("{0,-12}\t{1,10}\t{2,10}\t{3,10}", "자리", "CPU 보냄", "GPU 닿음", "늦음"));
            for (int i = 0; i < _count; i++) PrintRow(_names[i], _cpu[i], _gpu[i] + late);
            PrintRow("다음 시작", _cpuPeriod, _gpuPeriod + late);
            int last = _count - 1;
            Console.WriteLine($"  화면을 넘기고 다음 프레임까지 (CPU) {_cpuPeriod - _cpu[last]:F3}   " +
                $"다 그리고 다음 프레임까지 (GPU, 우리 명령이 없던 시간) {_gpuPeriod - _gpu[last]:F3}   프레임 {_cpuPeriod:F3} ms = {1000.0 / Math.Max(_cpuPeriod, 0.001):F0} FPS");
            if (_gpuPeriod - _gpu[last] > IDLE_SHARE * _gpuPeriod)
            {
                Console.WriteLine("  GPU 가 명령을 기다리며 쉰다 -> CPU 의 일이나 그리기 명령의 수(드라이버의 일)를 줄여야 빨라진다");
                return;
            }
            Console.WriteLine(late > 0.5 * _cpuPeriod
                ? $"  GPU 가 {late / Math.Max(_cpuPeriod, 0.001):F1} 프레임 뒤에서 쉬지 않고 따라온다 -> GPU 가 할 일을 줄여야 빨라진다"
                : "  GPU 가 거의 바로 따라온다 -> CPU 가 명령을 만드는 동안 GPU 가 기다린다");
        }

        private static void PrintRow(string name, double cpu, double gpu)
            => Console.WriteLine(string.Format("{0,-12}\t{1,10:F3}\t{2,10:F3}\t{3,10:F3}", name, cpu, gpu, gpu - cpu));

        /// <summary>두 시계의 차이 (GPU - CPU, ms). ! GPU 가 끝나기를 기다린다</summary>
        private static double MeasureClockGap()
        {
            uint[] query = new uint[1];
            Gl.GenQueries(query);
            double shortest = double.MaxValue, gap = 0.0;
            Gl.Finish();
            for (int i = 0; i < CLOCK_TRIES; i++)
            {
                double before = GetCpuTime();
                Gl.QueryCounter(query[0], TIMESTAMP);
                Gl.Finish();
                double after = GetCpuTime();
                if (after - before >= shortest) continue;

                shortest = after - before;
                gap = GetGpuTime(query[0]) - (before + after) * 0.5;
            }
            Gl.DeleteQueries(query);
            return gap;
        }

        private static double GetCpuTime() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

        private static double GetGpuTime(uint query)
        {
            Gl.GetQueryObject(query, QueryObjectParameterName.QueryResult, out long nanoseconds);
            return nanoseconds / 1000000.0;
        }
    }
}
