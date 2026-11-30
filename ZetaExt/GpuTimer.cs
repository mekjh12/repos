using OpenGL;
using System;

namespace ZetaExt
{
    /// <summary>
    /// GL 타임스탬프 쿼리로 구간의 GPU 시간을 잰다.
    /// 쿼리 쌍을 링 버퍼로 돌려서, GPU 가 CPU 보다 몇 프레임 뒤처져 있어도 결과를 잃지 않는다.
    /// 평균은 최근 SAMPLE_COUNT 개의 슬라이딩 윈도우이며, 첫 샘플부터 값이 나온다.
    /// </summary>
    public class GpuTimer : IDisposable
    {
        // === 구성 상수 ===
        /// <summary>평균을 내는 최근 샘플(프레임) 수.</summary>
        public const int SAMPLE_COUNT = 10;

        /// <summary>GPU 가 처리 중인 상태로 동시에 대기시킬 수 있는 쿼리 쌍 수 (GPU 지연 흡수용).</summary>
        private const int RING_SIZE = 8;

        /// <summary>이 횟수만큼 폴링해도 새 샘플이 없고 대기 중인 쿼리도 없으면 "쓰이지 않는 타이머"로 본다.</summary>
        private const int STALE_POLLS = 120;

        private const QueryTarget Timestamp = (QueryTarget)36392;

        // === 쿼리 링 버퍼 ===
        private readonly uint[,] _queries = new uint[RING_SIZE, 2]; // [슬롯, 0=begin / 1=end]
        private int _writeIndex = 0;   // 다음에 Begin 할 슬롯
        private int _readIndex = 0;    // 아직 읽지 않은 가장 오래된 슬롯
        private int _pending = 0;      // End 까지 끝났지만 아직 읽지 않은 쌍의 수
        private bool _open = false;    // Begin 은 했고 End 는 아직

        // === 슬라이딩 평균 ===
        private readonly float[] _samples = new float[SAMPLE_COUNT];
        private int _sampleCount = 0;
        private int _sampleHead = 0;
        private int _idlePolls = 0;

        /// <summary>최근 샘플 평균(ms). 첫 샘플이 들어오기 전에는 -1.</summary>
        public float AverageMilliseconds { get; private set; } = -1f;

        /// <summary>오랫동안 Begin/End 가 불리지 않은 타이머. 합계에서 빼야 한다.</summary>
        public bool IsStale => _idlePolls > STALE_POLLS;

        // ─────────────────────────────────────────
        public GpuTimer()
        {
            for (int i = 0; i < RING_SIZE; i++)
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
            // 외부에서 Collect() 를 부르지 않아도 되도록 자기 결과를 먼저 읽는다
            GetMilliseconds();

            // 링이 가득 찼다 = GPU 가 RING_SIZE 프레임 이상 뒤처짐. 이번 샘플은 건너뛴다.
            if (_pending >= RING_SIZE)
            {
                _open = false;
                return;
            }

            Gl.QueryCounter(_queries[_writeIndex, 0], Timestamp);
            _open = true;
        }

        public void End()
        {
            if (!_open) return;

            Gl.QueryCounter(_queries[_writeIndex, 1], Timestamp);
            _writeIndex = (_writeIndex + 1) % RING_SIZE;
            _pending++;
            _open = false;
        }

        // ─────────────────────────────────────────
        /// <summary>
        /// 준비된 결과를 오래된 것부터 모두 읽어 평균에 반영한다 (블로킹 없음).
        /// 새 샘플이 하나라도 들어오면 현재 평균을, 아니면 -1 을 돌려준다.
        /// </summary>
        public float GetMilliseconds()
        {
            bool gotSample = false;

            while (_pending > 0)
            {
                Gl.GetQueryObject(_queries[_readIndex, 1],
                    QueryObjectParameterName.QueryResultAvailable,
                    out int available);
                if (available == 0) break;   // 아직 GPU 가 여기까지 못 왔다 → 다음에 다시

                Gl.GetQueryObject(_queries[_readIndex, 0],
                    QueryObjectParameterName.QueryResult, out long t0);
                Gl.GetQueryObject(_queries[_readIndex, 1],
                    QueryObjectParameterName.QueryResult, out long t1);

                AddSample((t1 - t0) / 1_000_000f);   // ns → ms

                _readIndex = (_readIndex + 1) % RING_SIZE;
                _pending--;
                gotSample = true;
            }

            if (gotSample) _idlePolls = 0;
            else if (_pending == 0 && !_open) _idlePolls++;   // 대기 중인 작업도 없이 폴링만 늘어난다 = 안 쓰는 타이머

            return gotSample ? AverageMilliseconds : -1f;
        }

        private void AddSample(float ms)
        {
            _samples[_sampleHead] = ms;
            _sampleHead = (_sampleHead + 1) % SAMPLE_COUNT;
            if (_sampleCount < SAMPLE_COUNT) _sampleCount++;

            // 합계를 누적하지 않고 매번 다시 더한다 (부동소수점 오차 누적 방지, 샘플이 10개라 비용 무시 가능)
            float sum = 0f;
            for (int i = 0; i < _sampleCount; i++)
                sum += _samples[i];

            AverageMilliseconds = sum / _sampleCount;
        }

        // ─────────────────────────────────────────
        public void Dispose()
        {
            for (int i = 0; i < RING_SIZE; i++)
            {
                Gl.DeleteQueries(new[] { _queries[i, 0], _queries[i, 1] });
            }
        }
    }
}