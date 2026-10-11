using System;
using System.Collections.Generic;

namespace ZetaExt
{
    public class GpuTimerManager
    {
        private static readonly Dictionary<string, GpuTimer> _timers = new Dictionary<string, GpuTimer>();

        public static void Begin(string name)
        {
            GpuTimer timer;
            if (!_timers.TryGetValue(name, out timer))
            {
                timer = new GpuTimer();
                _timers[name] = timer;
            }
            timer.Begin();
        }

        public static void End(string name)
        {
            GpuTimer timer;
            if (_timers.TryGetValue(name, out timer))
                timer.End();
        }

        public static float GetMilliseconds(string name)
        {
            GpuTimer timer;
            if (_timers.TryGetValue(name, out timer))
                return timer.GetMilliseconds();
            return -1f;
        }

        /// <summary>
        /// 프레임 시작 시 호출 - 모든 타이머 샘플 수집 (비동기, 블로킹 없음)
        /// </summary>
        public static void Collect()
        {
            foreach (KeyValuePair<string, GpuTimer> kv in _timers)
                kv.Value.GetMilliseconds();
        }

        public static void PrintAll()
        {

            Console.WriteLine("[GpuTimerManager 결과]");
            Console.WriteLine(string.Format("{0,-30}\t{1,8}", "Label", "GPU Avg"));
            Console.WriteLine(new string('-', 55));

            foreach (KeyValuePair<string, GpuTimer> kv in _timers)
            {
                float ms = kv.Value.AverageMilliseconds;
                string val = ms < 0f ? "  (수집중)" : string.Format("{0,6:F3}ms", ms);
                Console.WriteLine(string.Format("{0,-30}\t{1}", kv.Key, val));
            }

            Console.WriteLine(new string('-', 55));
        }

        /// <summary>
        /// CPU(PerfTimer) vs GPU 괴리 출력 - 동기화 대기 추정
        /// </summary>
        public static void PrintCompare(string name)
        {
            GpuTimer timer;
            if (!_timers.TryGetValue(name, out timer)) return;

            float gpuMs = timer.AverageMilliseconds;
            double cpuMs = PerfTimer.GetAvgMs(name);

            if (gpuMs < 0f)
            {
                Console.WriteLine(string.Format("[{0}] GPU 수집 중... ({1}/50)", name, 0));
                return;
            }

            double gap = cpuMs - gpuMs;
            string diagnosis = gap > 2.0 ? "← 동기화 대기 의심" : "← GPU 자체 부하";

            Console.WriteLine(string.Format(
                "[CPU/GPU] {0,-25} CPU={1:F2}ms  GPU={2:F3}ms  괴리={3:F2}ms  {4}",
                name, cpuMs, gpuMs, gap, diagnosis));
        }

        public static void DisposeAll()
        {
            foreach (KeyValuePair<string, GpuTimer> kv in _timers)
                kv.Value.Dispose();
            _timers.Clear();
        }
    }
}