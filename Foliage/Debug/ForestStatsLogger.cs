using System;

namespace Foliage
{
    /// <summary>
    /// 숲 통계 로그. <see cref="Enabled"/> 가 true 면 1초마다 [ForestStat] 한 줄
    /// (굽기·높이 샘플·LOD 개수)을 콘솔에 찍는다.
    /// 나무 타일 굽기나 LOD 문제를 다시 볼 때 켠다 (ForestTileBinder.LogFailures 와 함께).
    /// </summary>
    public sealed class ForestStatsLogger
    {
        public bool Enabled { get; set; }

        private readonly TreeForestRenderer _forest;
        private readonly ForestTileBinder _binder;

        private float _elapsed;
        private int _frames;
        private double _msSum, _msMax;
        private long _tryBake, _fail, _samples, _baked, _rebaked;

        public ForestStatsLogger(TreeForestRenderer forest, ForestTileBinder binder)
        {
            _forest = forest;
            _binder = binder;
        }

        /// <summary>바인더 갱신 직후 매 프레임 호출. 누적하다가 1초마다 한 줄 출력한다.</summary>
        /// <param name="treesVisible">나무를 그리는 중인지 (LOD 줄 출력 여부)</param>
        public void Update(float deltaSeconds, bool treesVisible)
        {
            if (!Enabled) return;

            ForestTileBinder b = _binder;
            _frames++;
            _msSum += b.StatUpdateMs;
            if (b.StatUpdateMs > _msMax) _msMax = b.StatUpdateMs;
            _tryBake += b.StatTryBake;
            _fail += b.StatFail;
            _samples += b.StatSamples;
            _baked += b.StatBaked;
            _rebaked += b.StatRebaked;

            _elapsed += deltaSeconds;
            if (_elapsed < 1f) return;

            string lod = "";
            if (treesVisible)
            {
                int[] l = _forest.LodVisibleCounts;
                lod = $" | 보임 {_forest.VisibleCount} [LOD0 {l[0]} / LOD1 {l[1]} / LOD2 {l[2]} / 임포스터 {l[3]}]" +
                      (_forest.ForcedLod >= 0 ? $" 강제 LOD {_forest.ForcedLod}" : "");
            }
            Console.WriteLine(
                $"[ForestStat] {_frames}프레임  Binder 평균 {_msSum / _frames:F2}ms 최대 {_msMax:F2}ms | " +
                $"대기 {b.PendingCount} 활성 {b.ActiveSlotCount} 저해상도 {b.LowResSlotCount} | " +
                $"TryBake {_tryBake} (실패 {_fail}) 굽기 {_baked} 다시굽기 {_rebaked} | " +
                $"SampleHeight {_samples}{lod}");

            _elapsed = 0f;
            _frames = 0;
            _msSum = _msMax = 0;
            _tryBake = _fail = _samples = _baked = _rebaked = 0;
        }
    }
}