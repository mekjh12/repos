using OpenGL;
using System;

namespace ZetaExt
{
    public class GpuTimer : IDisposable
    {
        private readonly uint[] _queries = new uint[2];
        private bool _resultReady = false;
        private const QueryTarget Timestamp = (QueryTarget)36392;

        public GpuTimer()
        {
            Gl.GenQueries(_queries);
        }

        public void Begin()
        {
            Gl.QueryCounter(_queries[0], Timestamp);
        }

        public void End()
        {
            Gl.QueryCounter(_queries[1], Timestamp);
            _resultReady = true;
        }

        /// <summary>
        /// 다음 프레임에서 호출. 결과가 없으면 -1 반환.
        /// </summary>
        public float GetMilliseconds()
        {
            if (!_resultReady) return -1f;

            // 결과 준비 여부 확인 (GPU 비동기)
            Gl.GetQueryObject(_queries[1],
                QueryObjectParameterName.QueryResultAvailable,
                out int available);

            if (available == 0) return -1f;

            Gl.GetQueryObject(_queries[0],
                QueryObjectParameterName.QueryResult,
                out long t0);
            Gl.GetQueryObject(_queries[1],
                QueryObjectParameterName.QueryResult,
                out long t1);

            _resultReady = false;
            return (t1 - t0) / 1_000_000f; // ns → ms
        }

        public void Dispose()
        {
            Gl.DeleteQueries(_queries);
        }
    }
}
