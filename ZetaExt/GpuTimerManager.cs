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
        /// 접두사("Update", "Render", "Blit")로 묶인 타이머("Update_xxx" ...)의 평균 CPU/GPU 합계.
        /// 하나라도 GPU 값이 아직 수집 중이거나 해당 접두사의 타이머가 없으면 false.
        /// CPU 값은 같은 이름의 PerfTimer 에서 가져오므로 두 타이머의 이름이 같아야 한다.
        /// </summary>
        public static bool TryGetGroup(string prefix, out double cpuMs, out double gpuMs)
        {
            cpuMs = 0;
            gpuMs = 0;
            bool any = false, ready = true;
            string key = prefix + "_";   // 루프 안에서 매번 문자열을 만들지 않도록 한 번만

            foreach (KeyValuePair<string, GpuTimer> kv in _timers)
            {
                if (!kv.Key.StartsWith(key, StringComparison.Ordinal)) continue;
                if (kv.Value.IsStale) continue;   // 쓰지 않는 타이머(예: 꺼 둔 나무)의 옛 값은 제외
                any = true;

                float gpu = kv.Value.AverageMilliseconds;
                if (gpu < 0f) { ready = false; continue; }

                gpuMs += gpu;
                cpuMs += PerfTimer.GetRecentAvgMs(kv.Key);
            }
            return any && ready;
        }

        /// <summary>
        /// 접두사별로 타이머 항목과 합계를 콘솔에 출력한다 (예: PrintGroups("Update", "Render", "Blit")).
        /// </summary>
        public static void PrintGroups(params string[] prefixes)
        {
            foreach (string prefix in prefixes)
            {
                Console.WriteLine(string.Format("[{0}]", prefix));
                string key = prefix + "_";
                double cpuSum = 0, gpuSum = 0;
                bool pending = false;

                foreach (KeyValuePair<string, GpuTimer> kv in _timers)
                {
                    if (!kv.Key.StartsWith(key, StringComparison.Ordinal)) continue;
                    if (kv.Value.IsStale) continue;   // 쓰지 않는 타이머(예: 꺼 둔 나무)의 옛 값은 제외

                    float gpu = kv.Value.AverageMilliseconds;
                    double cpu = PerfTimer.GetRecentAvgMs(kv.Key);

                    if (gpu < 0f)
                    {
                        pending = true;
                        Console.WriteLine(string.Format("  {0,-24} CPU={1,7:F3}ms  GPU=(수집중)", kv.Key, cpu));
                        continue;
                    }

                    cpuSum += cpu;
                    gpuSum += gpu;
                    Console.WriteLine(string.Format("  {0,-24} CPU={1,7:F3}ms  GPU={2,7:F3}ms", kv.Key, cpu, gpu));
                }

                Console.WriteLine(string.Format("  {0,-24} CPU={1,7:F3}ms  GPU={2,7:F3}ms{3}",
                    "합계", cpuSum, gpuSum, pending ? "  (일부 수집중)" : ""));
            }
        }

        /// <summary>
        /// CPU(PerfTimer) vs GPU 괴리 출력 - 동기화 대기 추정
        /// </summary>
        public static void PrintCompare(string name)
        {
            GpuTimer timer;
            if (!_timers.TryGetValue(name, out timer)) return;

            float gpuMs = timer.AverageMilliseconds;
            double cpuMs = PerfTimer.GetRecentAvgMs(name);

            if (gpuMs < 0f)
            {
                Console.WriteLine(string.Format("[{0}] GPU 수집 중... (최대 {1}프레임 필요)", name, GpuTimer.SAMPLE_COUNT));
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