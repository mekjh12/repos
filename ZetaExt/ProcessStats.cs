using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ZetaExt
{
    /// <summary>
    /// 현재 프로세스의 CPU 사용률(%)과 메모리(MB)를 읽는다 (Visual Studio 진단 도구의 "프로세스 메모리", "CPU" 와 같은 종류의 값).
    ///
    /// Process 클래스(Refresh 할 때마다 배열 할당)를 쓰지 않고 Win32 API 를 직접 불러서 읽을 때 GC 할당이 없다.
    ///  - CPU %  : GetProcessTimes 의 (user + kernel) 증가분 / (경과 시간 x 논리 프로세서 수). 전체 프로세서 대비 비율(진단 도구와 같은 기준).
    ///  - 메모리 : GetProcessMemoryInfo 의 PrivateUsage(전용 바이트), WorkingSetSize(작업 집합).
    /// API 를 못 찾으면 Available 이 false 가 되고 값은 0 이다.
    /// </summary>
    internal sealed class ProcessStats
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_MEMORY_COUNTERS_EX
        {
            public uint cb;
            public uint PageFaultCount;
            public UIntPtr PeakWorkingSetSize;
            public UIntPtr WorkingSetSize;
            public UIntPtr QuotaPeakPagedPoolUsage;
            public UIntPtr QuotaPagedPoolUsage;
            public UIntPtr QuotaPeakNonPagedPoolUsage;
            public UIntPtr QuotaNonPagedPoolUsage;
            public UIntPtr PagefileUsage;
            public UIntPtr PeakPagefileUsage;
            public UIntPtr PrivateUsage;
        }

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll")]
        private static extern bool GetProcessTimes(IntPtr process, out long creation, out long exit, out long kernel, out long user);

        [DllImport("psapi.dll")]
        private static extern bool GetProcessMemoryInfo(IntPtr process, ref PROCESS_MEMORY_COUNTERS_EX counters, uint size);

        private static readonly uint MEM_STRUCT_SIZE = (uint)Marshal.SizeOf(typeof(PROCESS_MEMORY_COUNTERS_EX));
        private const double MB = 1024.0 * 1024.0;
        private const double FILETIME_TICKS_PER_SEC = 10000000.0;   // 100ns 단위

        private readonly IntPtr _process = GetCurrentProcess();   // 의사 핸들(-1): 닫을 필요 없다
        private readonly int _cores = Math.Max(1, Environment.ProcessorCount);

        private long _lastKernel, _lastUser, _lastTicks;
        private bool _hasBaseline;

        public bool Available { get; private set; } = true;

        /// <summary>현재 값을 기준으로 잡는다 (생성 직후, HUD 를 다시 켤 때).</summary>
        public void Reset()
        {
            _hasBaseline = false;
            try
            {
                if (GetProcessTimes(_process, out long c, out long e, out long k, out long u))
                {
                    _lastKernel = k;
                    _lastUser = u;
                    _lastTicks = Stopwatch.GetTimestamp();
                    _hasBaseline = true;
                }
            }
            catch (Exception)
            {
                Available = false;
            }
        }

        /// <summary>직전 Reset/Read 이후의 CPU 사용률(%)과 현재 메모리(MB)를 읽고 기준값을 갱신한다. 할당 없음.</summary>
        public void Read(out double totalPct, out double userPct, out double kernelPct,
                         out double privateMB, out double workingSetMB)
        {
            totalPct = userPct = kernelPct = 0;
            privateMB = workingSetMB = 0;
            if (!Available) return;

            try
            {
                if (GetProcessTimes(_process, out long c, out long e, out long k, out long u))
                {
                    long now = Stopwatch.GetTimestamp();
                    if (_hasBaseline)
                    {
                        double wall = (now - _lastTicks) / (double)Stopwatch.Frequency;
                        if (wall < 0.001) wall = 0.001;
                        double denom = wall * _cores * FILETIME_TICKS_PER_SEC / 100.0;   // 퍼센트로 바로 환산

                        kernelPct = (k - _lastKernel) / denom;
                        userPct = (u - _lastUser) / denom;
                        totalPct = kernelPct + userPct;
                    }
                    _lastKernel = k;
                    _lastUser = u;
                    _lastTicks = now;
                    _hasBaseline = true;
                }

                PROCESS_MEMORY_COUNTERS_EX m = new PROCESS_MEMORY_COUNTERS_EX();
                m.cb = MEM_STRUCT_SIZE;
                if (GetProcessMemoryInfo(_process, ref m, MEM_STRUCT_SIZE))
                {
                    privateMB = (double)(ulong)m.PrivateUsage / MB;
                    workingSetMB = (double)(ulong)m.WorkingSetSize / MB;
                }
            }
            catch (Exception)
            {
                Available = false;
            }
        }
    }
}