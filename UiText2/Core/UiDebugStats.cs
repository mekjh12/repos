using System;

namespace UiText2
{
    /// <summary>
    /// 프레임당 메모리 할당·GC·드로우콜·메시 재생성을 센다. (진단용)
    /// 할당은 AppDomain.MonitoringTotalAllocatedMemorySize 로 잰다.
    /// 이 값은 수 KB 단위로 갱신되므로 한 프레임 값이 아니라 WINDOW_FRAMES 프레임 평균으로 본다.
    /// 앱 도메인 전체(모든 스레드)의 할당이라 UI 외의 코드 할당도 함께 잡힌다.
    /// 꺼져 있으면(Enabled=false) 모든 함수가 즉시 반환한다.
    /// </summary>
    public static class UiDebugStats
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const int WINDOW_FRAMES = 60;   // 평균을 내는 프레임 수

        // ── 멤버변수 ─────────────────────────────────────────────────
        private static bool _enabled;           // 측정 켜짐 여부

        private static long _frameStartBytes;   // BeginFrame 시점의 누적 할당 바이트
        private static int _frameStartGen0;     // BeginFrame 시점의 Gen0 GC 횟수

        private static long _windowBytes;       // 현재 구간에서 누적한 할당 바이트
        private static int _windowGen0;         // 현재 구간에서 누적한 Gen0 GC 횟수
        private static int _windowFrames;       // 현재 구간에서 지난 프레임 수

        private static int _drawCalls;          // 이번 프레임 드로우콜 수
        private static int _meshRebuilds;       // 이번 프레임 텍스트 메시 재생성 수

        private static int _lastDrawCalls;      // 직전 프레임 드로우콜 수
        private static int _lastMeshRebuilds;   // 직전 프레임 메시 재생성 수
        private static long _lastAvgBytes;      // 직전 구간의 프레임당 평균 할당 바이트
        private static int _lastWindowGen0;     // 직전 구간의 Gen0 GC 횟수

        // ── 속성 ─────────────────────────────────────────────────────

        /// <summary>측정 켜짐 여부</summary>
        public static bool Enabled => _enabled;

        /// <summary>직전 프레임의 드로우콜 수</summary>
        public static int DrawCalls => _lastDrawCalls;

        /// <summary>직전 프레임의 텍스트 메시 재생성 수</summary>
        public static int MeshRebuilds => _lastMeshRebuilds;

        /// <summary>직전 구간(60프레임)의 프레임당 평균 할당 바이트. 0 이면 할당 없음.</summary>
        public static long AllocBytesPerFrame => _lastAvgBytes;

        /// <summary>직전 구간(60프레임) 동안의 Gen0 GC 횟수</summary>
        public static int Gen0Collections => _lastWindowGen0;

        // ── 공개함수 ─────────────────────────────────────────────────

        /// <summary>측정을 켠다. AppDomain.MonitoringIsEnabled 를 true 로 만들고 카운터를 초기화한다.</summary>
        public static void Enable()
        {
            AppDomain.MonitoringIsEnabled = true;   // 한 번 켜면 프로세스가 끝날 때까지 꺼지지 않는다

            ResetCounters();
            _enabled = true;
        }

        /// <summary>측정을 끈다.</summary>
        public static void Disable()
        {
            _enabled = false;
        }

        /// <summary>프레임 시작에서 호출. 할당·GC 기준값을 기록하고 프레임 카운터를 0으로 돌린다.</summary>
        public static void BeginFrame()
        {
            if (!_enabled) return;

            _drawCalls = 0;
            _meshRebuilds = 0;

            _frameStartBytes = AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize;
            _frameStartGen0 = GC.CollectionCount(0);
        }

        /// <summary>프레임 끝에서 호출. 이번 프레임의 증가분을 구간에 더하고, 구간이 차면 평균을 확정한다.</summary>
        public static void EndFrame()
        {
            if (!_enabled) return;

            long bytes = AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize - _frameStartBytes;
            if (bytes < 0) bytes = 0;

            _windowBytes += bytes;
            _windowGen0 += GC.CollectionCount(0) - _frameStartGen0;
            _windowFrames++;

            _lastDrawCalls = _drawCalls;
            _lastMeshRebuilds = _meshRebuilds;

            if (_windowFrames >= WINDOW_FRAMES)
            {
                _lastAvgBytes = _windowBytes / _windowFrames;
                _lastWindowGen0 = _windowGen0;

                _windowBytes = 0;
                _windowGen0 = 0;
                _windowFrames = 0;
            }
        }

        /// <summary>드로우콜 1회를 센다. (렌더러가 DrawArrays 직전에 호출)</summary>
        public static void CountDrawCall()
        {
            if (_enabled) _drawCalls++;
        }

        /// <summary>텍스트 메시 재생성 1회를 센다. (Text.EnsureMesh 가 호출)</summary>
        public static void CountMeshRebuild()
        {
            if (_enabled) _meshRebuilds++;
        }

        /// <summary>
        /// 요약 문자열을 buf 에 기록하고 길이를 반환한다. (UiFormat 사용, 무할당)
        /// 예: "DC 12  Mesh 0  Alloc 0B  GC0 0"
        /// </summary>
        public static int WriteSummary(char[] buf)
        {
            if (buf == null) return 0;

            int pos = 0;
            pos = UiFormat.WriteString(buf, pos, "DC ");
            pos = UiFormat.WriteInt(buf, pos, _lastDrawCalls);
            pos = UiFormat.WriteString(buf, pos, "  Mesh ");
            pos = UiFormat.WriteInt(buf, pos, _lastMeshRebuilds);
            pos = UiFormat.WriteString(buf, pos, "  Alloc ");
            pos = UiFormat.WriteInt(buf, pos, (int)Math.Min(_lastAvgBytes, int.MaxValue));
            pos = UiFormat.WriteString(buf, pos, "B  GC0 ");
            pos = UiFormat.WriteInt(buf, pos, _lastWindowGen0);
            return pos;
        }

        // ── 비공개함수 ───────────────────────────────────────────────

        /// <summary>구간·프레임 카운터와 직전 값을 모두 0으로 되돌린다.</summary>
        private static void ResetCounters()
        {
            _windowBytes = 0;
            _windowGen0 = 0;
            _windowFrames = 0;

            _drawCalls = 0;
            _meshRebuilds = 0;

            _lastDrawCalls = 0;
            _lastMeshRebuilds = 0;
            _lastAvgBytes = 0;
            _lastWindowGen0 = 0;
        }
    }
}