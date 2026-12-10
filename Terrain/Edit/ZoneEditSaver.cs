using System;
using System.Collections.Generic;
using System.Threading;

namespace Terrain.Edit
{
    /// <summary>
    /// .edit 파일 백그라운드 저장기.
    ///
    ///   메인 스레드 : Enqueue(델타 사본) → 같은 존의 이전 요청은 새 것으로 덮는다
    ///   저장 스레드 : 요청을 하나씩 꺼내 ZoneEditFile.Write (임시 파일 → 교체)
    ///   종료        : FlushAndWait 로 남은 요청을 모두 쓴 뒤 스레드 정지
    ///
    /// _pending 은 _lock 으로 보호한다.
    /// </summary>
    public sealed class ZoneEditSaver : IDisposable
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const string THREAD_NAME = "ZoneEditSaver";    // 저장 스레드 이름
        private const int IDLE_WAIT_MS = 500;                   // 요청이 없을 때 대기 시간 (ms)
        private const int FLUSH_TIMEOUT_MS = 10000;             // 종료 시 최대 대기 시간 (ms)

        // ── 구조체 ───────────────────────────────────────────────────
        /// <summary>저장 요청 하나.</summary>
        private struct SaveJob
        {
            public int Zx;          // 존 X 좌표
            public int Zy;          // 존 Y 좌표
            public float[] Delta;   // 델타 사본 (저장 스레드 소유)
        }

        // ── 멤버 ─────────────────────────────────────────────────────
        private readonly string _folder;                                // 편집 폴더 경로
        private readonly ZoneEditFile.PackSignature _signature;         // 원본 pack 서명 (헤더 기록용)

        private readonly object _lock = new object();                   // _pending / _writing 보호
        private readonly Dictionary<(int, int), SaveJob> _pending
            = new Dictionary<(int, int), SaveJob>();                    // 대기 요청 (존별 최신 1개)
        private readonly AutoResetEvent _signal = new AutoResetEvent(false);   // 새 요청 알림
        private readonly ManualResetEvent _idle = new ManualResetEvent(true);  // 대기 요청 없음 + 쓰는 중 아님

        private readonly Thread _thread;                                // 저장 스레드
        private volatile bool _stopping;                                // 정지 요청
        private bool _writing;                                          // 지금 쓰는 중 (_lock 안에서)
        private int _savedCount;                                        // 저장 성공 수 (Interlocked)
        private int _failedCount;                                       // 저장 실패 수 (Interlocked)

        // ── 속성 ─────────────────────────────────────────────────────
        /// <summary>대기 중인 저장 요청 수.</summary>
        public int PendingCount
        {
            get { lock (_lock) return _pending.Count; }
        }

        /// <summary>저장 성공 누적 수.</summary>
        public int SavedCount => _savedCount;

        /// <summary>저장 실패 누적 수.</summary>
        public int FailedCount => _failedCount;

        // ── 생성자 ───────────────────────────────────────────────────
        /// <summary>저장 스레드를 시작한다.</summary>
        public ZoneEditSaver(string folder, ZoneEditFile.PackSignature signature)
        {
            _folder = folder;
            _signature = signature;

            _thread = new Thread(ThreadLoop) { IsBackground = true, Name = THREAD_NAME };
            _thread.Start();
        }

        // ── 공개 함수 ────────────────────────────────────────────────
        /// <summary>
        /// 저장을 요청한다. 메인 스레드에서 호출.
        /// [중요] delta 는 사본이어야 한다 (ZoneEditData.TakeSaveSnapshot).
        /// </summary>
        public void Enqueue(int zx, int zy, float[] delta)
        {
            if (delta == null) return;

            lock (_lock)
            {
                // 같은 존의 이전 요청은 새 것으로 덮는다
                _pending[(zx, zy)] = new SaveJob { Zx = zx, Zy = zy, Delta = delta };
                _idle.Reset();
            }
            _signal.Set();
        }

        /// <summary>남은 요청을 모두 쓸 때까지 기다린다 (최대 FLUSH_TIMEOUT_MS).</summary>
        private bool FlushAndWait()
        {
            return _idle.WaitOne(FLUSH_TIMEOUT_MS);
        }

        /// <summary>남은 요청을 쓰고 스레드를 정지한다.</summary>
        public void Dispose()
        {
            if (_stopping) return;

            _stopping = true;
            _signal.Set();
            FlushAndWait();
            _thread.Join(FLUSH_TIMEOUT_MS);

            _signal.Dispose();
            _idle.Dispose();
        }

        // ── 비공개 함수 ──────────────────────────────────────────────
        /// <summary>저장 스레드 루프. 요청을 꺼내 쓰고, 없으면 신호를 기다린다.</summary>
        private void ThreadLoop()
        {
            while (true)
            {
                if (TryTakeJob(out SaveJob job))
                {
                    WriteJob(job);
                    continue;
                }

                // 남은 요청이 없을 때만 멈춘다 (종료 요청이 와도 먼저 다 쓴다)
                if (_stopping) break;
                _signal.WaitOne(IDLE_WAIT_MS);
            }
        }

        /// <summary>대기 요청 하나를 꺼낸다. 없으면 false (_idle 신호 설정).</summary>
        private bool TryTakeJob(out SaveJob job)
        {
            lock (_lock)
            {
                foreach (KeyValuePair<(int, int), SaveJob> pair in _pending)
                {
                    job = pair.Value;
                    _pending.Remove(pair.Key);
                    _writing = true;
                    return true;
                }

                // 요청도 없고 쓰는 중도 아니다 → FlushAndWait 를 깨운다
                _writing = false;
                _idle.Set();
                job = default(SaveJob);
                return false;
            }
        }

        /// <summary>요청 하나를 파일로 쓴다. 성공/실패 수를 센다.</summary>
        private void WriteJob(SaveJob job)
        {
            string path = ZoneEditFile.GetFilePath(_folder, job.Zx, job.Zy);

            if (ZoneEditFile.Write(path, job.Zx, job.Zy, job.Delta, _signature))
                Interlocked.Increment(ref _savedCount);
            else
                Interlocked.Increment(ref _failedCount);
        }
    }
}