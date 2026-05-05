using System;
using System.Collections.Generic;

namespace ZetaExt
{
    public class GpuTimerManager
    {
        private static readonly Dictionary<string, GpuTimer> _timers = new Dictionary<string, GpuTimer>();

        public static void Begin(string name)
        {
            if (!_timers.TryGetValue(name, out var timer))
            {
                timer = new GpuTimer();
                _timers[name] = timer;
            }
            timer.Begin();
        }

        public static void End(string name)
        {
            if (_timers.TryGetValue(name, out var timer))
                timer.End();
        }

        public static float GetMilliseconds(string name)
        {
            if (_timers.TryGetValue(name, out var timer))
                return timer.GetMilliseconds();
            return -1f;
        }

        public static void PrintAll()
        {
            foreach (var timer in _timers)
            {
                float ms = timer.Value.GetMilliseconds();
                if (ms >= 0)
                    Console.WriteLine($"[GPU] {timer.Key}: {ms:F3}ms");
            }
        }

        public static void DisposeAll()
        {
            foreach (var timer in _timers.Values)
                timer.Dispose();
            _timers.Clear();
        }
    }
}
