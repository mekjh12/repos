using LibreHardwareMonitor.Hardware;
using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;

namespace ZetaExt
{
    /// <summary>
    /// GPU 온도를 읽어 HUD 에 쓸 문자열로 돌려준다 (AMD / NVIDIA / Intel 은 LibreHardwareMonitorLib 가 처리).
    ///
    /// 렌더 스레드를 막지 않도록 센서 읽기는 전부 백그라운드 스레드에서 2초마다 한다.
    /// Text 는 그 스레드가 미리 만들어 둔 문자열을 돌려줄 뿐이라, 읽는 쪽(UpdateFrame)에는 할당도 대기도 없다.
    ///
    /// 필요: NuGet 패키지 LibreHardwareMonitorLib. GPU 센서만 켜므로 보통 관리자 권한은 필요 없다.
    /// GPU 가 여러 개면 온도가 읽히는 첫 번째 GPU 를 쓴다.
    ///
    /// 안전장치: 라이브러리를 로드하지 못해도(BadImageFormatException, FileNotFoundException 등) 앱은 멈추지 않고
    /// HUD 에 "N/A" 가 표시되며, 원인은 콘솔에 출력된다. 이를 위해 LibreHardwareMonitor 형식은
    /// 이 클래스가 아니라 아래의 LhmGpuReader 안에서만 쓴다 (형식을 쓰는 메서드는 JIT 컴파일 시점에
    /// 어셈블리를 로드하므로, try 안에서 처음 호출되는 별도 메서드에 가둬야 예외를 잡을 수 있다).
    /// </summary>
    public sealed class GpuTemperatureSensor : IDisposable
    {
        private const int POLL_MS = 2000;

        private const string TEXT_STARTING = "GPU 온도  (측정중)";
        private const string TEXT_UNAVAILABLE = "GPU 온도  N/A (센서 없음)";
        private const string TEXT_LOAD_FAILED = "GPU 온도  N/A (센서 라이브러리 로드 실패)";

        private readonly Thread _thread;
        private readonly ManualResetEventSlim _stop = new ManualResetEventSlim(false);

        private volatile bool _active = true;
        private volatile string _text = TEXT_STARTING;

        /// <summary>HUD 에 쓸 문자열. 예: "GPU 온도  Core 62C  HotSpot 75C  Mem 70C"</summary>
        public string Text { get { return _text; } }

        /// <summary>false 면 센서를 읽지 않는다 (HUD 를 숨긴 동안 끄는 용도).</summary>
        public bool Active
        {
            get { return _active; }
            set { _active = value; }
        }

        public GpuTemperatureSensor()
        {
            _thread = new Thread(Run)
            {
                IsBackground = true,
                Name = "GpuTemperatureSensor",
                Priority = ThreadPriority.BelowNormal
            };
            _thread.Start();
        }

        // ── 백그라운드 스레드 ─────────────────────────────────────────
        // 주의: 이 메서드에는 LibreHardwareMonitor 형식을 직접 쓰지 않는다 (object 로만 다룬다).
        private void Run()
        {
            object reader = null;
            try
            {
                // 라이브러리 로드 실패는 여기서 예외로 올라온다 (아래 catch 에서 처리)
                reader = LhmGpuReader.Create();

                while (!_stop.IsSet)
                {
                    if (_active)
                        _text = LhmGpuReader.Poll(reader) ?? TEXT_UNAVAILABLE;

                    _stop.Wait(POLL_MS);
                }
            }
            catch (Exception ex)
            {
                ReportFailure(ex);
            }
            finally
            {
                // Create 가 성공했을 때만(= 라이브러리가 로드됐을 때만) 닫는다
                if (reader != null)
                {
                    try { LhmGpuReader.Close(reader); } catch { }
                }
            }
        }

        private void ReportFailure(Exception ex)
        {
            bool loadFailure = ex is BadImageFormatException
                            || ex is FileNotFoundException
                            || ex is FileLoadException
                            || ex is TypeLoadException;

            _text = loadFailure ? TEXT_LOAD_FAILED : TEXT_UNAVAILABLE;

            Console.WriteLine("[GpuTemperatureSensor] 센서를 사용할 수 없습니다: " + ex.GetType().Name);
            Console.WriteLine("  " + ex.Message);

            // 어떤 파일이 문제인지 (BadImageFormatException / FileNotFoundException 은 FileName 을 가진다)
            BadImageFormatException bad = ex as BadImageFormatException;
            if (bad != null) Console.WriteLine("  문제가 된 파일: " + bad.FileName);

            FileNotFoundException missing = ex as FileNotFoundException;
            if (missing != null) Console.WriteLine("  찾지 못한 파일: " + missing.FileName);

            Console.WriteLine("  프로세스: " + (Environment.Is64BitProcess ? "64비트" : "32비트")
                            + ", .NET: " + Environment.Version);
        }

        // ─────────────────────────────────────────────────────────────
        public void Dispose()
        {
            _stop.Set();
            _thread.Join(500);   // 센서를 읽는 중이면 오래 기다리지 않는다 (백그라운드 스레드라 앱 종료는 막지 않는다)
        }

        // ═════════════════════════════════════════════════════════════
        /// <summary>
        /// LibreHardwareMonitor 형식을 쓰는 코드는 전부 여기에 모은다.
        /// 각 메서드는 인라인되지 않게 해서, 어셈블리 로드 실패가 호출한 쪽의 try 안에서 예외로 나타나게 한다.
        /// </summary>
        private static class LhmGpuReader
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            public static object Create()
            {
                Computer computer = new Computer { IsGpuEnabled = true };
                computer.Open();   // 시작 비용이 큰 Open() 도 렌더 스레드가 아니라 백그라운드 스레드에서 한다
                return computer;
            }

            /// <summary>온도가 읽히면 HUD 문자열을, 못 읽으면 null 을 돌려준다.</summary>
            [MethodImpl(MethodImplOptions.NoInlining)]
            public static string Poll(object reader)
            {
                Computer computer = (Computer)reader;

                float core = float.NaN, hotSpot = float.NaN, memory = float.NaN;

                foreach (IHardware hw in computer.Hardware)
                {
                    // GpuAmd / GpuNvidia / GpuIntel (버전에 따라 이름이 달라 접두사로 판별)
                    if (!hw.HardwareType.ToString().StartsWith("Gpu", StringComparison.Ordinal)) continue;

                    hw.Update();

                    foreach (ISensor sensor in hw.Sensors)
                    {
                        if (sensor.SensorType != SensorType.Temperature || !sensor.Value.HasValue) continue;

                        float v = sensor.Value.Value;
                        string name = sensor.Name ?? "";

                        if (name.IndexOf("Hot Spot", StringComparison.OrdinalIgnoreCase) >= 0) hotSpot = v;
                        else if (name.IndexOf("Memory", StringComparison.OrdinalIgnoreCase) >= 0) memory = v;
                        else if (float.IsNaN(core)) core = v;   // "GPU Core"
                    }

                    if (!float.IsNaN(core) || !float.IsNaN(hotSpot) || !float.IsNaN(memory))
                        return BuildText(core, hotSpot, memory);   // 온도가 읽히는 첫 번째 GPU 를 쓴다
                }

                return null;
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static void Close(object reader)
            {
                ((Computer)reader).Close();
            }

            /// <summary>읽힌 센서만 이어 붙인다. (° 기호는 HUD 글꼴에 없을 수 있어 C 로 쓴다)</summary>
            private static string BuildText(float core, float hotSpot, float memory)
            {
                string text = "GPU 온도";
                if (!float.IsNaN(core)) text += "  Core " + core.ToString("F0") + "C";
                if (!float.IsNaN(hotSpot)) text += "  HotSpot " + hotSpot.ToString("F0") + "C";
                if (!float.IsNaN(memory)) text += "  Mem " + memory.ToString("F0") + "C";
                return text;
            }
        }
    }
}