using System;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>
    /// # 성벽 하나 (Rampart)
    /// 점들과 그 사이의 구간. 모양은 `RampartShape` 가 여기서 만든다
    ///
    /// - 구간 i 는 점 i 에서 점 i + 1 까지이다. 닫힌 성벽은 마지막 구간이 첫 점으로 돌아온다
    /// - 밖은 나아가는 방향의 오른쪽이다. `IsOuterLeft` 이면 왼쪽이다
    /// - 성문이 있는 점에서는 구간이 육축의 옆면까지만 간다
    /// </summary>
    public sealed class Rampart
    {
        public const float GATE_HALF = PalaceYardPlanner.GREAT_GATE_COUNT * KoreaPieces.KAN * 0.5f;     // 세 홍예 성문의 가로의 절반 (m)
        public const float WOOD_GATE_HALF = 3.6f;                                                       // 나무 문의 가로의 절반 (m)

        private List<RampartPoint> _points = new List<RampartPoint>();      // 점
        private List<RampartLeg> _legs = new List<RampartLeg>();            // 구간

        /// <summary>점의 수</summary>
        public int PointCount => _points.Count;

        /// <summary>구간의 수</summary>
        public int LegCount => _legs.Count;

        /// <summary>첫 점으로 돌아와 닫혔는가</summary>
        public bool IsClosed { get; private set; }

        /// <summary>나아가는 방향의 왼쪽이 밖인가</summary>
        public bool IsOuterLeft { get; set; }

        /// <summary>바뀔 때마다 늘어나는 값</summary>
        public int Version { get; private set; }

        /// <summary>단계의 단면표</summary>
        public RampartProfile Profile { get; }

        /// <summary>
        /// 생성자. 점 하나로 시작한다
        /// </summary>
        /// <param name="profile">단계. null 이면 도성</param>
        public Rampart(RampartPoint first, bool isOuterLeft, RampartProfile profile = null)
        {
            _points.Add(first ?? throw new ArgumentNullException(nameof(first)));
            IsOuterLeft = isOuterLeft;
            Profile = profile ?? RampartProfile.Capital;
        }

        private Rampart(bool isOuterLeft, RampartProfile profile)
        {
            IsOuterLeft = isOuterLeft;
            Profile = profile;
        }

        /// <summary>index 번째 점. 닫힌 성벽에서는 점의 수를 넘으면 처음으로 돌아온다</summary>
        public RampartPoint GetPoint(int index) => _points[index % _points.Count];

        /// <summary>index 번째 구간</summary>
        public RampartLeg GetLeg(int index) => _legs[index];

        /// <summary>점에 닿는 앞 구간의 번호. 없으면 -1</summary>
        public int GetLegBefore(int point) => point > 0 ? point - 1 : IsClosed ? _legs.Count - 1 : -1;

        /// <summary>점에서 나가는 구간의 번호. 없으면 -1</summary>
        public int GetLegAfter(int point) => point < _legs.Count ? point : -1;

        /// <summary>구간의 두 끝. 성문에서는 육축의 옆면이다</summary>
        public void GetEnds(int leg, out double x0, out double y0, out double x1, out double y1)
        {
            GetLeave(GetPoint(leg), out x0, out y0);
            GetArrive(GetPoint(leg + 1), out x1, out y1);
        }

        /// <summary>같은 점과 구간을 가진 다른 성벽. 놓기 전에 이어 보는 데 쓴다</summary>
        public Rampart Clone()
        {
            return new Rampart(IsOuterLeft, Profile) { _points = new List<RampartPoint>(_points), _legs = new List<RampartLeg>(_legs), IsClosed = IsClosed };
        }

        /// <summary>끝에 구간과 점을 잇는다.</summary>
        public void Append(RampartLeg leg, RampartPoint point)
        {
            _legs.Add(leg);
            _points.Add(point);
            Version++;
        }

        /// <summary>마지막 점에서 첫 점으로 이어 닫는다.</summary>
        public void Close(RampartLeg leg)
        {
            _legs.Add(leg);
            IsClosed = true;
            Version++;
        }

        /// <summary>거꾸로 센다. 모양은 그대로이고, 첫 점에서 이어 그릴 때 쓴다</summary>
        public void Reverse()
        {
            _points.Reverse();
            _legs.Reverse();
            _points = _points.ConvertAll(point => point.Reversed());
            _legs = _legs.ConvertAll(leg => leg.Reversed());
            IsOuterLeft = !IsOuterLeft;
            Version++;
        }

        /// <summary>구간 하나를 빼고 남은 성벽들을 output 에 더한다. 구간이 하나도 없는 것은 더하지 않는다</summary>
        public void Split(int removed, List<Rampart> output)
        {
            if (IsClosed)
            {
                // 뺀 구간의 다음 점에서 시작하는 열린 성벽
                Rampart opened = new Rampart(IsOuterLeft, Profile);
                for (int i = 0; i < _points.Count; i++) opened._points.Add(_points[(removed + 1 + i) % _points.Count]);
                for (int i = 1; i < _legs.Count; i++) opened._legs.Add(_legs[(removed + i) % _legs.Count]);
                output.Add(opened);
                return;
            }
            if (removed > 0) output.Add(Cut(0, removed));
            if (removed + 1 < _legs.Count) output.Add(Cut(removed + 1, _legs.Count - removed - 1));
        }

        private Rampart Cut(int start, int legCount)
        {
            return new Rampart(IsOuterLeft, Profile) { _points = _points.GetRange(start, legCount + 1), _legs = _legs.GetRange(start, legCount) };
        }

        /// <summary>점에서 떠나는 자리. 성문이면 육축의 나가는 쪽 옆면이다</summary>
        public static void GetLeave(RampartPoint point, out double x, out double y)
        {
            x = point.X + point.GateX * point.GateHalf;
            y = point.Y + point.GateY * point.GateHalf;
        }

        /// <summary>점에 닿는 자리. 성문이면 육축의 들어오는 쪽 옆면이다</summary>
        public static void GetArrive(RampartPoint point, out double x, out double y)
        {
            x = point.X - point.GateX * point.GateHalf;
            y = point.Y - point.GateY * point.GateHalf;
        }
    }
}
