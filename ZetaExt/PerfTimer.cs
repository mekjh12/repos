using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ZetaExt
{
    public static class PerfTimer
    {
        private static readonly Dictionary<string, Stat> _stats = new Dictionary<string, Stat>();
        private static readonly double _freq = Stopwatch.Frequency / 1000.0;

        /// <summary>최근 평균을 내는 샘플 수. GpuTimer.SAMPLE_COUNT 와 같게 맞춰 CPU/GPU 를 같은 기간으로 비교한다.</summary>
        private const int RECENT_SAMPLES = 10;

        private struct Stat
        {
            public double TotalMs;
            public double MinMs;
            public double MaxMs;
            public int Count;

            // 최근 RECENT_SAMPLES 개의 링 버퍼 (배열은 라벨당 한 번만 만든다)
            public double[] Recent;
            public int RecentHead;
            public int RecentCount;

            /// <summary>시작 이후 누적 평균.</summary>
            public double AvgMs => Count > 0 ? TotalMs / Count : 0;

            /// <summary>최근 RECENT_SAMPLES 개의 평균.</summary>
            public double RecentAvgMs
            {
                get
                {
                    if (RecentCount == 0) return 0;
                    double sum = 0;
                    for (int i = 0; i < RecentCount; i++)
                        sum += Recent[i];
                    return sum / RecentCount;
                }
            }
        }

        // ── using 패턴 ──────────────────────────────
        public static Scope Measure(string label) => new Scope(label);

        public readonly struct Scope : IDisposable
        {
            private readonly string _label;
            private readonly long _start;

            internal Scope(string label)
            {
                _label = label;
                _start = Stopwatch.GetTimestamp();
            }

            public void Dispose()
            {
                long end = Stopwatch.GetTimestamp();
                double elapsedMs = (end - _start) / PerfTimer._freq;
                PerfTimer.Record(_label, elapsedMs);
            }
        }

        // ── Begin / End ──────────────────────────────
        private static readonly Dictionary<string, long> _begins = new Dictionary<string, long>();

        public static void Begin(string label)
            => _begins[label] = Stopwatch.GetTimestamp();

        public static void End(string label)
        {
            long start;
            if (!_begins.TryGetValue(label, out start)) return;
            double elapsedMs = (Stopwatch.GetTimestamp() - start) / _freq;
            Record(label, elapsedMs);
        }

        // ── 내부 기록 ────────────────────────────────
        private static void Record(string label, double ms)
        {
            Stat s;
            if (!_stats.TryGetValue(label, out s))
                s = new Stat { MinMs = double.MaxValue };

            s.TotalMs += ms;
            s.Count++;
            if (ms < s.MinMs) s.MinMs = ms;
            if (ms > s.MaxMs) s.MaxMs = ms;

            if (s.Recent == null) s.Recent = new double[RECENT_SAMPLES];
            s.Recent[s.RecentHead] = ms;
            s.RecentHead = (s.RecentHead + 1) % RECENT_SAMPLES;
            if (s.RecentCount < RECENT_SAMPLES) s.RecentCount++;

            _stats[label] = s;
        }

        // ── 결과 조회 ────────────────────────────────
        /// <summary>시작 이후 누적 평균.</summary>
        public static double GetAvgMs(string label)
        {
            Stat s;
            return _stats.TryGetValue(label, out s) ? s.AvgMs : 0;
        }

        /// <summary>최근 RECENT_SAMPLES 개 평균. 현재 상태를 보려면 이쪽을 쓴다.</summary>
        public static double GetRecentAvgMs(string label)
        {
            Stat s;
            return _stats.TryGetValue(label, out s) ? s.RecentAvgMs : 0;
        }

        public static void PrintAll()
        {
            Console.WriteLine("[PerfTimer 측정 결과]");
            Console.WriteLine($"{"Label",-40}\t{"Avg",8}\t{"Recent",8}\t{"Min",8}\t{"Max",8}\t{"Count",6}");
            Console.WriteLine(new string('-', 100));

            foreach (KeyValuePair<string, Stat> kv in _stats)
            {
                string label = kv.Key;
                Stat s = kv.Value;
                Console.WriteLine(
                    string.Format("{0,-40}\t{1,6:F2}ms\t{2,6:F2}ms\t{3,6:F2}ms\t{4,6:F2}ms\t{5,6}",
                        label, s.AvgMs, s.RecentAvgMs, s.MinMs, s.MaxMs, s.Count));
            }

            Console.WriteLine(new string('-', 100));
        }

        public static string Summary(string label)
        {
            Stat s;
            if (!_stats.TryGetValue(label, out s)) return "[" + label + "] 기록 없음";
            return string.Format("[{0}] avg={1:F2}ms  recent={2:F2}ms  min={3:F2}ms  max={4:F2}ms  n={5}",
                label, s.AvgMs, s.RecentAvgMs, s.MinMs, s.MaxMs, s.Count);
        }

        // Reset: nullable string? → 오버로드로 분리
        public static void Reset() => _stats.Clear();
        public static void Reset(string label) => _stats.Remove(label);
    }
}