using System;
using System.Collections.Generic;

namespace ZetaExt
{
    public class GpuTimerManager
    {
        private static readonly Dictionary<string, GpuTimer> _timers = new Dictionary<string, GpuTimer>();

        // "Render3d"/"BlitScreen"처럼 이름이 "Render_"/"Blit_" 접두사가 아니라서 TryGetGroup 합계엔 안 잡히지만,
        // 실제로는 그 하위 Render_*/Blit_* 항목들을 통째로 감싸는 바깥쪽 타이머. PrintAll 에서 헷갈리지 않게 표시한다.
        private static readonly Dictionary<string, string> _wrapperNotes = new Dictionary<string, string>
        {
            { "Render3d", "Render_* 합 + α (하위 항목 감싸는 3D 렌더 단계 전체)" },
            { "BlitScreen", "Blit_* 합 + α (하위 항목 감싸는 블릿 단계 전체)" },
            { "Plant", "Render_Terrain 안에 포함된 하위 항목 (심은 풀. 아래 Plant_* 의 합)" },
            { "NearTerrain", "Render_Terrain 안에 포함된 하위 항목 (근거리 지형)" },
            { "Shadow_C0", "Render_Shadow 안에 포함 (캐스케이드 0, 이중 계산 방지로 별도 접두사)" },
            { "Shadow_C1", "Render_Shadow 안에 포함 (캐스케이드 1)" },
            { "Shadow_C2", "Render_Shadow 안에 포함 (캐스케이드 2)" },
            { "Shadow_C3", "Render_Shadow 안에 포함 (캐스케이드 3)" },
            { "Shadow_P0", "Render_Shadow 안에 포함 (큰 풀, 캐스케이드 0)" },
            { "Water_Copy", "Blit_Water 안에 포함 (물 밑의 바닥을 읽을 화면 베끼기. 비침을 구했으면 Blit_Reflect 에서 베낀다)" },
            { "Water_Far", "Blit_Water 안에 포함 (먼 물)" },
            { "Water_Near", "Blit_Water 안에 포함 (가까운 강의 수면)" },
            { "Water_Wake", "Blit_Water 안에 포함 (바위와 캐릭터 둘레의 물살, 물방울)" },
            { "Shade_Depth", "Blit_Shade 안에 포함 (구석의 그늘: 깊이를 절반으로)" },
            { "Shade_Trace", "Blit_Shade 안에 포함 (구석의 그늘: 지평선 재기. 1/2 해상도)" },
            { "Shade_Blur", "Blit_Shade 안에 포함 (구석의 그늘: 섞기)" },
            { "Fog_Trace", "Blit_Fog 안에 포함 (안개를 지나고 남는 빛. 1/4 해상도)" },
            { "Fog_Color", "Blit_Fog 안에 포함 (안개의 색. 1/8 해상도)" },
            { "Fog_Blend", "Blit_Fog 안에 포함 (화면에 덮기)" },
            { "Frame_All", "프레임 전체: 다음 프레임 시작까지 (GlControl3 작업 + SwapBuffers + 대기 포함)" },
            { "Frame_Code", "UpdateFrame 시작 ~ BlitToScreen 끝" },
        };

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

        /// <summary>
        /// 모든 타이머의 CPU·GPU 평균을 출력한다 (F7).
        /// 쓰지 않는 타이머(예: 꺼 둔 나무)는 옛 평균이 남아 있으므로 "(미사용)" 으로 표시한다.
        /// CPU 값은 같은 이름의 PerfTimer 에서 가져온다 (Probe 로 잰 구간만 있다).
        /// GPU 값은 타임스탬프 사이의 경과 시간이라, GPU 가 CPU 명령을 기다리며 놀던 시간도 들어간다.
        /// CPU·GPU 값이 거의 같으면 GPU 가 CPU 를 기다리는 중(직렬화)이므로 GPU 값을 실제 부하로 보면 안 된다.
        /// </summary>
        public static void PrintAll()
        {
            Console.WriteLine("[GpuTimerManager 결과]");
            Console.WriteLine(string.Format("{0,-30}\t{1,10}\t{2,10}", "Label", "CPU Avg", "GPU Avg"));
            Console.WriteLine(new string('-', 70));

            foreach (KeyValuePair<string, GpuTimer> kv in _timers)
            {
                float gpu = kv.Value.AverageMilliseconds;
                double cpu = PerfTimer.GetRecentAvgMs(kv.Key);

                string gpuText = gpu < 0f ? "  (수집중)" : string.Format("{0,8:F3}ms", gpu);
                string cpuText = string.Format("{0,8:F3}ms", cpu);

                string note;
                if (kv.Value.IsStale)
                    note = "\t(미사용: 옛 값)";
                else if (_wrapperNotes.TryGetValue(kv.Key, out string wrapNote))
                    note = "\t(" + wrapNote + ")";
                else
                    note = "";

                Console.WriteLine(string.Format("{0,-30}\t{1}\t{2}{3}", kv.Key, cpuText, gpuText, note));
            }

            Console.WriteLine(new string('-', 70));
        }

        /// <summary>타이머 하나의 평균 CPU·GPU 시간. 없거나 쓰지 않거나 아직 모으는 중이면 false.</summary>
        public static bool TryGet(string name, out double cpuMs, out double gpuMs)
        {
            cpuMs = 0;
            gpuMs = 0;
            if (!_timers.TryGetValue(name, out GpuTimer timer) || timer.IsStale || timer.AverageMilliseconds < 0f) return false;

            cpuMs = PerfTimer.GetRecentAvgMs(name);
            gpuMs = timer.AverageMilliseconds;
            return true;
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