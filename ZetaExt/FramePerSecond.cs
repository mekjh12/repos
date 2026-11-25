using System;
using System.Diagnostics;

namespace ZetaExt
{
    /// <summary>
    /// 완전 GC-Free FramePerSecond 클래스
    /// <para>
    /// ※ 변경 : 시간원을 Environment.TickCount → Stopwatch 로 교체.
    ///   TickCount 는 해상도가 약 15.6ms 라 5ms 짜리 프레임에서는 델타가 대부분 0 으로 측정되고
    ///   (0 은 1ms 로 보정되어 1000fps 로 환산), 가끔 15~16ms 가 튀어 EMA 가 엉뚱한 값으로 수렴했다.
    ///   Stopwatch 는 마이크로초급이라 고프레임에서도 실제 프레임 시간이 그대로 나온다.
    /// </para>
    /// <para>
    /// ※ 변경 : FPS 상한 200 → FPS_MAX. 기존에는 UpdateCachedFpsUint() 가 200 에서 잘라
    ///   V-Sync 를 꺼도 표시가 200 을 넘지 못했다.
    /// </para>
    /// <para>
    /// 시간을 쓰는 쪽은 정수 <see cref="DeltaTime"/>(ms) 대신
    /// <see cref="DeltaSeconds"/> / <see cref="DeltaMs"/> 를 쓸 것.
    /// 정수 ms 는 200fps 근처에서 1ms = 40fps 라 양자화 오차가 크고, 반올림 손실이 누적된다.
    /// </para>
    /// </summary>
    public class FramePerSecond
    {
        // ── 상한 ─────────────────────────────────────────────────────
        /// <summary>표시 가능한 최대 FPS. 이 값을 넘으면 잘린다.</summary>
        public const int FPS_MAX = 1000;

        /// <summary>이 시간(ms)을 넘는 프레임은 평균에 섞지 않는다 (로딩·창 이동 등 스파이크 무시).</summary>
        private const float SPIKE_IGNORE_MS = 1000.0f;

        /// <summary>EMA 시간상수의 역수 (1/ms). 0.005 → 약 200ms. 프레임 레이트와 무관하다.</summary>
        private const float WEIGHT_PER_MS = 0.005f;

        // ── 시간원 (Stopwatch, 고해상도) ─────────────────────────────
        private static readonly Stopwatch _sw = Stopwatch.StartNew();
        private static readonly double TICKS_TO_MS = 1000.0 / Stopwatch.Frequency;
        private static long _lastTicks = 0;

        // ── 상태 ─────────────────────────────────────────────────────
        private static float _deltaMs = 1000.0f / 60.0f;
        private static int _globalTick = 0;
        private static float _fps = 60.0f;

        // 캐시된 uint FPS (boxing 없음)
        private static uint _cachedFpsUint = 60;
        private static int _lastFpsUpdateTick = 0;

        /// <summary>FPS 캐시를 몇 프레임마다 갱신할지.</summary>
        private const int FPS_UPDATE_INTERVAL = 1;

        // ══════════════════════════════════════════════════════════════
        //  속성
        // ══════════════════════════════════════════════════════════════

        /// <summary>마지막 프레임 시간 (ms, 고해상도). 시간 적분에는 이 값을 쓸 것.</summary>
        public static float DeltaMs => _deltaMs;

        /// <summary>마지막 프레임 시간 (초, 고해상도).</summary>
        public static float DeltaSeconds => _deltaMs * 0.001f;

        /// <summary>
        /// 마지막 프레임 시간 (정수 ms). 기존 호출부 호환용.
        /// 0 이 되지 않도록 올림한다 — 내림하면 고프레임에서 0 이 되어 시간이 멈춘다.
        /// </summary>
        public static int DeltaTime
        {
            get
            {
                int ms = (int)(_deltaMs + 0.999f);
                return ms < 1 ? 1 : ms;
            }
        }

        public static int GlobalTick => _globalTick;

        /// <summary>완전 GC-Free uint FPS. 캐시된 값이라 boxing 없음.</summary>
        public static uint FPS => _cachedFpsUint;

        /// <summary>더 정확한 float FPS (평활화된 값).</summary>
        public static float FPSFloat => _fps;

        /// <summary>프레임 시간 평균 (ms). 1000/FPSFloat.</summary>
        public static float FrameTimeMs => _fps > 0.0001f ? 1000.0f / _fps : 0.0f;

        // ══════════════════════════════════════════════════════════════
        //  갱신
        // ══════════════════════════════════════════════════════════════

        /// <summary>프레임 업데이트 (매 프레임 호출). 힙 할당 없음.</summary>
        public static void Update()
        {
            long nowTicks = _sw.ElapsedTicks;
            float dt = (float)((nowTicks - _lastTicks) * TICKS_TO_MS);
            _lastTicks = nowTicks;

            // 타이머 역행·0 방어 (하이퍼스레딩 환경의 미세 역행 포함)
            if (dt < 0.001f) dt = 0.001f;

            _deltaMs = dt;
            _globalTick++;

            // 스파이크(로딩·창 이동·브레이크포인트)는 평균을 망치므로 섞지 않는다
            if (dt <= SPIKE_IGNORE_MS)
            {
                float inst = 1000.0f / dt;

                // 가중치를 경과 시간에 비례시켜 프레임 레이트와 무관한 시간상수를 만든다
                float wd = WEIGHT_PER_MS * dt;
                if (wd > 1.0f) wd = 1.0f;

                _fps = (1.0f - wd) * _fps + wd * inst;
            }

            if (_globalTick - _lastFpsUpdateTick >= FPS_UPDATE_INTERVAL)
            {
                UpdateCachedFpsUint();
                _lastFpsUpdateTick = _globalTick;
            }
        }

        /// <summary>캐시된 uint FPS 갱신 — 할당·boxing 없음.</summary>
        private static void UpdateCachedFpsUint()
        {
            int fpsInt = (int)(_fps + 0.5f);          // 반올림
            if (fpsInt < 0) fpsInt = 0;
            if (fpsInt > FPS_MAX) fpsInt = FPS_MAX;
            _cachedFpsUint = (uint)fpsInt;            // int → uint 변환은 값 변환, 힙 할당 없음
        }

        /// <summary>강제로 FPS 캐시 업데이트.</summary>
        public static void ForceUpdateFpsCache()
        {
            UpdateCachedFpsUint();
        }

        /// <summary>
        /// 측정 재시작. 로딩이 끝난 직후처럼 긴 공백 뒤에 부르면
        /// 그 공백이 첫 프레임 델타로 잡히는 것을 막는다.
        /// </summary>
        public static void Reset(float initialFps = 60.0f)
        {
            _lastTicks = _sw.ElapsedTicks;
            _deltaMs = 1000.0f / (initialFps > 1.0f ? initialFps : 1.0f);
            _fps = initialFps;
            UpdateCachedFpsUint();
        }

        // ══════════════════════════════════════════════════════════════
        //  진단
        // ══════════════════════════════════════════════════════════════

        /// <summary>FPS 통계. ValueTuple(구조체)이라 힙 할당 없음.</summary>
        public static (uint current, float precise, int updateInterval) GetFpsStats()
        {
            return (_cachedFpsUint, _fps, FPS_UPDATE_INTERVAL);
        }

        /// <summary>
        /// 타이머가 고해상도인지. false 면 Stopwatch 가 시스템 타이머로 폴백한 것이라
        /// 측정이 다시 거칠어진다 (일반적인 Windows 데스크톱에서는 true).
        /// </summary>
        public static bool IsHighResolutionTimer => Stopwatch.IsHighResolution;

        /// <summary>디버깅용. 문자열을 만들므로 매 프레임 호출하지 말 것.</summary>
        public static string GetDebugInfo()
        {
            return $"FPS: {_cachedFpsUint} (precise: {_fps:F2}, tick: {_globalTick}, delta: {_deltaMs:F3}ms)";
        }
    }
}