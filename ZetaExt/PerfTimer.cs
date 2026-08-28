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

        private struct Stat
        {
            public double TotalMs;
            public double MinMs;
            public double MaxMs;
            public int Count;

            public double AvgMs => Count > 0 ? TotalMs / Count : 0;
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

            _stats[label] = s;
        }

        // ── 결과 조회 ────────────────────────────────
        public static double GetAvgMs(string label)
        {
            Stat s;
            return _stats.TryGetValue(label, out s) ? s.AvgMs : 0;
        }

        public static void PrintAll()
        {
            Console.WriteLine("[PerfTimer 측정 결과]");
            Console.WriteLine($"{"Label",-40}\t{"Avg",8}\t{"Min",8}\t{"Max",8}\t{"Count",6}");
            Console.WriteLine(new string('-', 90));

            foreach (KeyValuePair<string, Stat> kv in _stats)
            {
                string label = kv.Key;
                Stat s = kv.Value;
                Console.WriteLine(
                    string.Format("{0,-40}\t{1,6:F2}ms\t{2,6:F2}ms\t{3,6:F2}ms\t{4,6}",
                        label, s.AvgMs, s.MinMs, s.MaxMs, s.Count));
            }

            Console.WriteLine(new string('-', 90));
        }

        public static string Summary(string label)
        {
            Stat s;
            if (!_stats.TryGetValue(label, out s)) return "[" + label + "] 기록 없음";
            return string.Format("[{0}] avg={1:F2}ms  min={2:F2}ms  max={3:F2}ms  n={4}",
                label, s.AvgMs, s.MinMs, s.MaxMs, s.Count);
        }

        // Reset: nullable string? → 오버로드로 분리
        public static void Reset() => _stats.Clear();
        public static void Reset(string label) => _stats.Remove(label);
    }
}
