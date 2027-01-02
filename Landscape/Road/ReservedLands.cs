using Common.Abstractions;

namespace Landscape
{
    /// <summary>
    /// # 비워 둔 땅 둘을 하나로 (ReservedLands)
    /// 숲, 바위, 절벽은 비워 둔 땅을 하나만 받는다. 논밭과 길을 묶어 넘긴다
    /// </summary>
    public sealed class ReservedLands : IReservedLand
    {
        // ── 멤버변수 ─────────────────────────────────────────────────
        private readonly IReservedLand _first;      // 첫째 (논밭)
        private readonly IReservedLand _second;     // 둘째 (길)

        // ── 생성자 ───────────────────────────────────────────────────
        public ReservedLands(IReservedLand first, IReservedLand second)
        {
            _first = first;
            _second = second;
        }

        // ── 공개함수 ─────────────────────────────────────────────────
        public IReservedArea[] FindAreas(int zoneX, int zoneY)
        {
            IReservedArea[] a = _first.FindAreas(zoneX, zoneY), b = _second.FindAreas(zoneX, zoneY);
            if (a == null || a.Length == 0) return b;
            if (b == null || b.Length == 0) return a;

            IReservedArea[] both = new IReservedArea[a.Length + b.Length];
            a.CopyTo(both, 0);
            b.CopyTo(both, a.Length);
            return both;
        }

        public int GetVersion(int zoneX, int zoneY)
        {
            return unchecked(_first.GetVersion(zoneX, zoneY) + _second.GetVersion(zoneX, zoneY) * 486187739);
        }

        public bool IsReserved(double worldX, double worldY, float margin)
        {
            return _first.IsReserved(worldX, worldY, margin) || _second.IsReserved(worldX, worldY, margin);
        }
    }
}
