using OpenGL;
using System;

namespace ZetaExt
{
    public class GpuTimer : IDisposable
    {
        // === 구성 상수 ===
        private const int SAMPLE_COUNT = 50;
        private const QueryTarget Timestamp = (QueryTarget)36392;

        // === 쿼리 버퍼 (샘플 수만큼) ===
        private readonly uint[,] _queries = new uint[SAMPLE_COUNT, 2]; // [샘플index, 0=begin/1=end]
        private readonly float[] _samples = new float[SAMPLE_COUNT];

        private int _writeIndex = 0;   // 현재 기록 중인 슬롯
        private int _filledCount = 0;   // 누적된 샘플 수
        private bool _resultReady = false;

        public float AverageMilliseconds { get; private set; } = -1f;

        // ─────────────────────────────────────────
        public GpuTimer()
        {
            for (int i = 0; i < SAMPLE_COUNT; i++)
            {
                uint[] pair = new uint[2];
                Gl.GenQueries(pair);
                _queries[i, 0] = pair[0];
                _queries[i, 1] = pair[1];
            }
        }

        // ─────────────────────────────────────────
        public void Begin()
        {
            Gl.QueryCounter(_queries[_writeIndex, 0], Timestamp);
        }

        public void End()
        {
            Gl.QueryCounter(_queries[_writeIndex, 1], Timestamp);
            _resultReady = true;
        }

        // ─────────────────────────────────────────
        /// <summary>
        /// 매 프레임 호출. 50프레임마다 평균을 갱신하며 AverageMilliseconds에 저장.
        /// 아직 결과가 없으면 -1 반환, 갱신된 프레임엔 평균값 반환.
        /// </summary>
        public float GetMilliseconds()
        {
            if (!_resultReady) return -1f;

            // GPU 결과 준비 여부 확인 (비동기)
            Gl.GetQueryObject(_queries[_writeIndex, 1],
                QueryObjectParameterName.QueryResultAvailable,
                out int available);
            if (available == 0) return -1f;

            Gl.GetQueryObject(_queries[_writeIndex, 0],
                QueryObjectParameterName.QueryResult, out long t0);
            Gl.GetQueryObject(_queries[_writeIndex, 1],
                QueryObjectParameterName.QueryResult, out long t1);

            _samples[_writeIndex] = (t1 - t0) / 1_000_000f; // ns → ms
            _resultReady = false;

            _filledCount = Math.Min(_filledCount + 1, SAMPLE_COUNT);
            _writeIndex = (_writeIndex + 1) % SAMPLE_COUNT;

            // 50프레임 단위로 평균 갱신
            if (_filledCount == SAMPLE_COUNT && _writeIndex == 0)
            {
                float sum = 0f;
                for (int i = 0; i < SAMPLE_COUNT; i++)
                    sum += _samples[i];

                AverageMilliseconds = sum / SAMPLE_COUNT;
                return AverageMilliseconds;
            }

            return -1f;
        }

        // ─────────────────────────────────────────
        public void Dispose()
        {
            for (int i = 0; i < SAMPLE_COUNT; i++)
            {
                Gl.DeleteQueries(new[] { _queries[i, 0], _queries[i, 1] });
            }
        }
    }
}