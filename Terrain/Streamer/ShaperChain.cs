using Terrain.Edit;

namespace Terrain.Streamer
{
    /// <summary>
    /// # 땅을 다듬는 것 둘을 차례로 (ShaperChain)
    /// 첫째(강)를 다듬은 땅을 둘째(길)가 다시 다듬는다. 화면의 존과 `PackHeightField` 가 같은 것을 부른다
    /// </summary>
    public sealed class ShaperChain : IZoneShaper
    {
        // ── 멤버변수 ─────────────────────────────────────────────────
        private readonly IZoneShaper _first;        // 먼저 다듬는 것
        private readonly IZoneShaper _second;       // 나중에 다듬는 것

        // ── 생성자 ───────────────────────────────────────────────────
        public ShaperChain(IZoneShaper first, IZoneShaper second)
        {
            _first = first;
            _second = second;
        }

        // ── 공개함수 ─────────────────────────────────────────────────
        public int GetVersion(int zoneX, int zoneY)
        {
            int a = _first.GetVersion(zoneX, zoneY), b = _second.GetVersion(zoneX, zoneY);
            if (a == 0 && b == 0) return 0;

            int mixed = unchecked(a * 486187739 + b);
            return mixed == 0 ? 1 : mixed;
        }

        public TexelRect Shape(float[] heights, int zoneX, int zoneY)
        {
            TexelRect rect = _first.Shape(heights, zoneX, zoneY);
            return rect.Union(_second.Shape(heights, zoneX, zoneY));
        }
    }
}
