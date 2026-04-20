using System;
using System.Diagnostics;
using System.Text;

namespace ZetaExt
{
    public class FrameTimer
    {
        private Stopwatch _sw = new Stopwatch();
        private double _totalSeconds = 0;
        private int _frameCount = 0;

        private double _avgSeconds = 0;
        private double _maxSeconds = 0;

        private long _elapsedMilliseconds;

        private Stopwatch _intervalSw = new Stopwatch();
        private string _name;

        // 기준 시간: 60 FPS = 1 / 60 = 약 0.016666...초
        private const double TARGET_FRAME_TIME = 1.0 / 60.0;

        public FrameTimer(string name, long elapsedMilliseconds = 1000)
        {
            _name = name;
            _elapsedMilliseconds = elapsedMilliseconds;
            _intervalSw.Start();
        }

        public void Begin()
        {
            _sw.Restart();
        }

        public void End()
        {
            _sw.Stop();
            double elapsed = _sw.Elapsed.TotalSeconds;

            _totalSeconds += elapsed;
            _frameCount++;

            if (elapsed > _maxSeconds) _maxSeconds = elapsed;

            if (_intervalSw.ElapsedMilliseconds >= _elapsedMilliseconds)
            {
                _avgSeconds = _totalSeconds / _frameCount;

                // 가시화 게이지 생성
                string gauge = GetVisualGauge(_avgSeconds, TARGET_FRAME_TIME);
                double usagePercent = (_avgSeconds / TARGET_FRAME_TIME) * 100.0;

                Console.WriteLine($"[{_name}] {gauge} {usagePercent:F1}% | Avg: {_avgSeconds:F5}s | Max: {_maxSeconds:F5}s | FPS: {(1.0 / _avgSeconds):F1}");

                _totalSeconds = 0;
                _frameCount = 0;
                _maxSeconds = 0;
                _intervalSw.Restart();
            }
        }

        /// <summary>
        /// 시간을 기반으로 ### 게이지 바를 생성합니다.
        /// </summary>
        private string GetVisualGauge(double current, double target)
        {
            const int GAUGE_WIDTH = 50; // 게이지 총 길이
            double ratio = current / target;
            int fillCount = (int)(ratio * GAUGE_WIDTH);

            StringBuilder sb = new StringBuilder("[");

            for (int i = 0; i < GAUGE_WIDTH; i++)
            {
                if (i < fillCount)
                {
                    // 100%를 넘어가면 ! 로 표시하여 경고, 아니면 #
                    sb.Append(i >= GAUGE_WIDTH ? "!" : "#");
                }
                else
                {
                    sb.Append(".");
                }
            }

            sb.Append("]");

            // 100% 초과 시 별도 표기
            if (ratio > 1.0) sb.Append(" OVER!");

            return sb.ToString();
        }

        public double AverageSeconds => _avgSeconds;
    }
}