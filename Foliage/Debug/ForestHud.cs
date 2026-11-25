namespace Foliage
{
    /// <summary>
    /// 숲 현황 HUD 문장을 만든다. UI 에는 의존하지 않고 문자열만 돌려준다.
    /// 값이 바뀔 때만 문자열을 만들어 매 프레임 할당을 피한다.
    /// </summary>
    public sealed class ForestHud
    {
        private readonly TreeForestRenderer _forest;
        private readonly ForestTileBinder _binder;

        private readonly int[] _last = { -1, -1, -1, -1, -1, -1, -1, -1, -1 };
        private readonly int[] _now = new int[9];   // 매 프레임 재사용
        private int _speciesVersion = -1;

        public ForestHud(TreeForestRenderer forest, ForestTileBinder binder)
        {
            _forest = forest;
            _binder = binder;
        }

        /// <summary>지난 호출과 값이 같으면 false 를 돌려주고 문자열을 만들지 않는다.</summary>
        public bool TryBuildText(out string text)
        {
            text = null;

            int[] lod = _forest.LodVisibleCounts;
            int[] v = _now;
            v[0] = _binder.ActiveSlotCount; v[1] = _binder.PendingCount; v[2] = _binder.LowResSlotCount;
            v[3] = _binder.TotalTrees; v[4] = _forest.VisibleCount;
            v[5] = lod[0]; v[6] = lod[1]; v[7] = lod[2]; v[8] = lod[3];

            bool changed = _speciesVersion != _binder.SpeciesCountsVersion;
            _speciesVersion = _binder.SpeciesCountsVersion;
            for (int i = 0; i < v.Length; i++)
            {
                if (_last[i] == v[i]) continue;
                _last[i] = v[i];
                changed = true;
            }
            if (!changed) return false;

            text =
                $"🌲 [ 나무 현황 ]\n" +
                $"• 슬롯: {v[0]} / {ForestTileBinder.SLOT_COUNT}  (대기: {v[1]}, 저해상도: {v[2]})\n" +
                $"• 전체: {v[3]} 그루  |  화면 보임: {v[4]} 그루\n" +
                $"• LOD 단계: [{v[5]} / {v[6]} / {v[7]} / {v[8]}]\n" +
                $"• 수종별: [{string.Join(" / ", _binder.SpeciesTreeCounts)}]";
            return true;
        }
    }
}