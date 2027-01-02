using System;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>
    /// # 성벽의 모양 (RampartShape)
    /// 성벽 하나의 구간들을 마디로 나누고, 충돌에 쓸 덩어리를 만든다. 성벽이 바뀌면 새로 만든다
    ///
    /// ## 단면 (선에서 밖으로 나온 거리, m)
    /// | 자리 | 있는 것 |
    /// |---|---|
    /// | `INNER` ~ `OUTER` | 윗길. 여장까지 |
    /// | `PARAPET_IN` ~ `PARAPET_OUT` | 여장 |
    /// | `STAIRS_INNER` ~ `INNER` | 계단이 있는 곳의 계단 |
    /// | `OUTER` ~ `BASTION_FRONT` | 치성이 있는 곳의 치성 |
    ///
    /// 바깥면은 밑으로 갈수록 나온다 (`OUTER_BATTER`). 안쪽 면은 덜 나온다
    /// </summary>
    public sealed class RampartShape
    {
        public const float HEIGHT = PalaceFortPieces.FORT_HEIGHT;   // 땅에서 윗길까지 (m). 육축과 같아야 성문에 이어진다
        public const float INNER = -1.9f;               // 윗길의 안쪽 끝 (m)
        public const float OUTER = 2.3f;                // 윗길의 바깥쪽 끝 (m). 육축 위의 여장을 비운 폭(4.8 m)보다 좁다
        public const float OUTER_BATTER = 0.10f;        // 바깥면이 1 m 내려갈 때 나오는 길이 (m)
        public const float INNER_BATTER = 0.05f;        // 안쪽 면이 1 m 내려갈 때 나오는 길이 (m)
        public const float PARAPET_OUT = 2.24f;         // 여장의 바깥면 (m)
        public const float PARAPET_IN = 1.86f;          // 여장의 안쪽 면 (m)
        public const float PARAPET_HEIGHT = 1.2f;       // 윗길에서 여장의 꼭대기까지 (m)
        public const float BASTION_HALF = 4.8f;         // 치성의 가로의 절반 (m)
        public const float BASTION_FRONT = 8.3f;        // 선에서 치성의 앞면까지 (m)
        public const float STAIRS_INNER = -3.9f;        // 계단의 안쪽 끝 (m)
        public const float STAIRS_LANDING = 1.6f;       // 계단 위의 참 (m)
        public const float STAIRS_RISE = 0.2f;          // 한 단의 높이 (m)
        public const float STAIRS_RUN = 0.32f;          // 한 단의 깊이 (m)
        public const float WOOD_GATE_OPENING = 2.1f;    // 나무 문의 트인 곳의 절반 (m)
        public const float WOOD_GATE_POST = 0.9f;       // 나무 문의 기둥이 목책 위로 솟은 길이 (m)
        private const float BASE_DEPTH = 1.0f;          // 충돌에서 밑동의 나온 길이를 재는 높이 (땅에서, m)

        private readonly List<RampartBastion> _bastions = new List<RampartBastion>();       // 치성
        private readonly List<RampartStairs> _stairs = new List<RampartStairs>();           // 계단
        private readonly List<RampartSolid> _solids = new List<RampartSolid>();             // 덩어리

        /// <summary>성벽</summary>
        public Rampart Rampart { get; }

        /// <summary>구간마다의 모양</summary>
        public RampartRun[] Runs { get; }

        /// <summary>치성</summary>
        public IReadOnlyList<RampartBastion> Bastions => _bastions;

        /// <summary>계단</summary>
        public IReadOnlyList<RampartStairs> Stairs => _stairs;

        /// <summary>충돌에 쓰는 덩어리</summary>
        internal IReadOnlyList<RampartSolid> Solids => _solids;

        /// <summary>
        /// 생성자
        /// </summary>
        public RampartShape(Rampart rampart)
        {
            Rampart = rampart ?? throw new ArgumentNullException(nameof(rampart));
            Runs = new RampartRun[rampart.LegCount];
            for (int i = 0; i < Runs.Length; i++) Runs[i] = new RampartRun(rampart, i);
            for (int i = 0; i < Runs.Length; i++) AddBody(i);

            for (int i = 0; i < rampart.PointCount; i++)
            {
                RampartPoint point = rampart.GetPoint(i);
                int before = rampart.GetLegBefore(i), after = rampart.GetLegAfter(i);
                if (before < 0 && after < 0) continue;

                if (IsWoodGate(point)) AddWoodGate(point, before >= 0 ? before : after);
                if (point.Kind == RampartPointKind.Bastion) AddBastion(point, before, after);
                if (point.Kind == RampartPointKind.Stairs)
                {
                    // 앞 구간 쪽으로 내려간다. 첫 점이면 다음 구간 쪽이다
                    bool isBack = before >= 0;
                    AddStairs(new RampartStairs(Runs[isBack ? before : after], rampart.GetLeg(isBack ? before : after), point, isBack), isBack ? before : after);
                }
            }
        }

        /// <summary>메시가 그리는 나무 문의 점인가</summary>
        public static bool IsWoodGate(RampartPoint point)
        {
            return point.Kind == RampartPointKind.Gate && point.GateForm == RampartGateForm.Wood;
        }

        /// <summary>몸체와 여장의 덩어리</summary>
        private void AddBody(int leg)
        {
            RampartRun run = Runs[leg];
            RampartProfile profile = Rampart.Profile;
            int last = run.Stations.Length - 1;
            for (int i = 0; i < last; i++)
            {
                RampartRun.Station a = run.Stations[i], b = run.Stations[i + 1];
                float foot = profile.Outer + profile.OuterBatter * Math.Max(0.0f, Math.Min(a.Top - a.OuterBottom, b.Top - b.OuterBottom) - BASE_DEPTH * 2.0f);
                bool isStart = i == 0 && run.IsStartOpen, isEnd = i == last - 1 && run.IsEndOpen;
                AddStrip(leg, run, i, profile.Inner, foot, a.Top, b.Top, true, isEnd, true, isStart);
                if (a.HasParapet && profile.ParapetHeight > 0.0f) AddStrip(leg, run, i, profile.ParapetIn, profile.Outer, a.Top + profile.ParapetHeight, b.Top + profile.ParapetHeight, true, isEnd, false, isStart);
            }
        }

        /// <summary>마디 하나의 띠. 불린은 안쪽, 뒤, 바깥쪽, 앞의 순서로, 속에 든 것을 그쪽으로 밀어낼 수 있는가이다</summary>
        private void AddStrip(int leg, RampartRun run, int i, float from, float to, float topA, float topB, bool isInner, bool isEnd, bool isOuter, bool isStart)
        {
            double[] x = new double[4], y = new double[4];
            run.At(i, from, out x[0], out y[0]);
            run.At(i + 1, from, out x[1], out y[1]);
            run.At(i + 1, to, out x[2], out y[2]);
            run.At(i, to, out x[3], out y[3]);
            _solids.Add(new RampartSolid(Rampart, leg, x, y, topA, topB, new[] { isInner, isEnd, isOuter, isStart }));
        }

        /// <summary>나무 문의 두 옆. 가운데의 트인 곳은 비운다</summary>
        private void AddWoodGate(RampartPoint point, int leg)
        {
            RampartRun.GetOut(point.GateX, point.GateY, Rampart.IsOuterLeft, out float outX, out float outY);
            float top = point.Top + WOOD_GATE_POST;
            for (int side = -1; side <= 1; side += 2)
            {
                float from = side < 0 ? -KoreaVillage.Rampart.WOOD_GATE_HALF : WOOD_GATE_OPENING, to = side < 0 ? -WOOD_GATE_OPENING : KoreaVillage.Rampart.WOOD_GATE_HALF;
                double[] x = new double[4], y = new double[4];
                for (int i = 0; i < 4; i++)
                {
                    float along = i == 1 || i == 2 ? to : from, offset = i >= 2 ? Rampart.Profile.Outer : Rampart.Profile.Inner;
                    x[i] = point.X + (double)point.GateX * along + (double)outX * offset;
                    y[i] = point.Y + (double)point.GateY * along + (double)outY * offset;
                }
                // 성벽에 붙은 변으로는 밀어내지 않는다
                _solids.Add(new RampartSolid(Rampart, leg, x, y, top, top, new[] { true, side < 0, true, side > 0 }));
            }
        }

        private void AddBastion(RampartPoint point, int before, int after)
        {
            RampartBastion bastion = new RampartBastion(point, before < 0 ? null : Runs[before], after < 0 ? null : Runs[after]);
            _bastions.Add(bastion);
            int leg = before >= 0 ? before : after;

            // 몸체. 가로 a, 앞으로 b
            float left = bastion.Left, right = bastion.Right, top = point.Top, rail = top + PARAPET_HEIGHT;
            const float WALL = PARAPET_OUT - PARAPET_IN;      // 여장의 두께 (m)
            AddBox(leg, bastion, left, right, 0.0f, BASTION_FRONT, top, true);
            AddBox(leg, bastion, left, right, BASTION_FRONT - WALL, BASTION_FRONT, rail, false);
            AddBox(leg, bastion, left, left + WALL, bastion.LeftParapet, BASTION_FRONT, rail, false);
            AddBox(leg, bastion, right - WALL, right, bastion.RightParapet, BASTION_FRONT, rail, false);
        }

        /// <summary>치성의 네모난 덩어리. 여장은 치성의 안쪽으로만 밀어낸다</summary>
        private void AddBox(int leg, RampartBastion bastion, float a0, float a1, float b0, float b1, float top, bool isBody)
        {
            double[] x = new double[4], y = new double[4];
            bastion.At(a0, b0, out x[0], out y[0]);
            bastion.At(a1, b0, out x[1], out y[1]);
            bastion.At(a1, b1, out x[2], out y[2]);
            bastion.At(a0, b1, out x[3], out y[3]);
            bool isFront = a1 - a0 > 1.0f;
            bool[] isOpen = isBody ? new[] { false, true, true, true } : isFront ? new[] { true, false, false, false } : new[] { false, a0 <= bastion.Left, false, a1 >= bastion.Right };
            _solids.Add(new RampartSolid(Rampart, leg, x, y, top, top, isOpen));
        }

        private void AddStairs(RampartStairs stairs, int leg)
        {
            _stairs.Add(stairs);
            if (stairs.StepCount == 0) return;

            float top = stairs.Point.Top;
            AddStairStrip(leg, stairs, 0.0f, STAIRS_LANDING, top, top, new[] { true, false, false, true });
            AddStairStrip(leg, stairs, STAIRS_LANDING, STAIRS_LANDING + stairs.StepCount * STAIRS_RUN, top, top - stairs.StepCount * STAIRS_RISE, new[] { true, true, false, false });
        }

        private void AddStairStrip(int leg, RampartStairs stairs, float from, float to, float topA, float topB, bool[] isOpen)
        {
            double[] x = new double[4], y = new double[4];
            stairs.At(from, STAIRS_INNER, out x[0], out y[0]);
            stairs.At(to, STAIRS_INNER, out x[1], out y[1]);
            stairs.At(to, INNER, out x[2], out y[2]);
            stairs.At(from, INNER, out x[3], out y[3]);
            _solids.Add(new RampartSolid(Rampart, leg, x, y, topA, topB, isOpen));
        }
    }

    /// <summary>
    /// # 치성 (RampartBastion)
    /// 점에서 밖으로 나온 네모. 꺾인 점이면 꺾인 각의 가운데를 바라본다. 성벽의 끝에 있으면 구간이 있는 쪽의 절반만 있다
    /// 자리는 가로 a (나아가는 방향이 +)와 밖으로 나온 거리 b 로 말한다
    /// </summary>
    public sealed class RampartBastion
    {
        private readonly float _outX, _outY;        // 바라보는 방향
        private readonly float _alongX, _alongY;    // 가로의 방향

        /// <summary>점</summary>
        public RampartPoint Point { get; }

        /// <summary>앞 구간. 없으면 null</summary>
        public RampartRun Before { get; }

        /// <summary>다음 구간. 없으면 null</summary>
        public RampartRun After { get; }

        /// <summary>왼쪽 끝 (a, m)</summary>
        public float Left => Before != null ? -RampartShape.BASTION_HALF : 0.0f;

        /// <summary>오른쪽 끝 (a, m)</summary>
        public float Right => After != null ? RampartShape.BASTION_HALF : 0.0f;

        /// <summary>왼쪽 옆의 여장이 시작하는 곳 (b, m). 성벽의 여장에 닿는다</summary>
        public float LeftParapet { get; }

        /// <summary>오른쪽 옆의 여장이 시작하는 곳 (b, m)</summary>
        public float RightParapet { get; }

        /// <summary>
        /// 생성자
        /// </summary>
        public RampartBastion(RampartPoint point, RampartRun before, RampartRun after)
        {
            Point = point;
            Before = before;
            After = after;
            RampartRun run = before ?? after;
            RampartRun.Station at = before != null ? before.Stations[before.Stations.Length - 1] : after.Stations[0];
            float length = (float)Math.Sqrt(at.CutX * at.CutX + at.CutY * at.CutY);
            _outX = at.CutX / length;
            _outY = at.CutY / length;
            float side = -_outY * run.DirX + _outX * run.DirY < 0.0f ? -1.0f : 1.0f;      // 나아가는 방향이 + 가 되게
            _alongX = -_outY * side;
            _alongY = _outX * side;
            LeftParapet = before != null ? GetOut(before, before.Stations.Length - 2) : RampartShape.PARAPET_IN;
            RightParapet = after != null ? GetOut(after, 1) : RampartShape.PARAPET_IN;
        }

        /// <summary>자리 (월드)</summary>
        public void At(float a, float b, out double x, out double y)
        {
            x = Point.X + (double)_alongX * a + (double)_outX * b;
            y = Point.Y + (double)_alongY * a + (double)_outY * b;
        }

        /// <summary>방향. a 는 가로, b 는 밖으로</summary>
        public void Turn(float a, float b, out float x, out float y)
        {
            x = _alongX * a + _outX * b;
            y = _alongY * a + _outY * b;
        }

        /// <summary>성벽의 여장의 안쪽 면이 치성의 옆면에 닿는 곳 (b)</summary>
        private float GetOut(RampartRun run, int station)
        {
            run.At(station, RampartShape.PARAPET_IN, out double x, out double y);
            return (float)((x - Point.X) * _outX + (y - Point.Y) * _outY);
        }
    }

    /// <summary>
    /// # 성벽의 계단 (RampartStairs)
    /// 안쪽 면에 붙어 성벽과 나란히 내려간다. 위에 참이 있고, 땅에 닿을 때까지 단이 이어진다
    /// </summary>
    public sealed class RampartStairs
    {
        private const float END_GAP = 0.6f;         // 구간의 반대쪽 끝에서 비워 두는 길이 (m)

        private readonly RampartLeg _leg;           // 높이
        private readonly bool _isBack;              // 구간의 시작 쪽으로 내려가는가
        private readonly float _start;              // 참이 시작하는 자리 (점에서 잰 거리, m)

        /// <summary>점</summary>
        public RampartPoint Point { get; }

        /// <summary>붙은 구간</summary>
        public RampartRun Run { get; }

        /// <summary>단의 수</summary>
        public int StepCount { get; }

        /// <summary>점에서 마지막 단까지의 거리 (m)</summary>
        public float Reach => _start + RampartShape.STAIRS_LANDING + StepCount * RampartShape.STAIRS_RUN;

        /// <summary>땅에 닿았는가. 구간이 짧아 닿지 못하면 false</summary>
        public bool IsLanded { get; }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="isBack">점이 구간의 끝인가. 그때는 시작 쪽으로 내려간다</param>
        public RampartStairs(RampartRun run, RampartLeg leg, RampartPoint point, bool isBack)
        {
            Run = run;
            Point = point;
            _leg = leg;
            _isBack = isBack;

            // 안쪽으로 꺾인 점에서는 이웃 구간에 닿지 않게 물러난다
            RampartRun.Station station = run.Stations[isBack ? run.Stations.Length - 1 : 0];
            float shear = (station.CutX * run.DirX + station.CutY * run.DirY) * RampartShape.STAIRS_INNER;
            _start = Math.Max(0.0f, isBack ? -shear : shear);

            int most = Math.Max(0, (int)((run.Length - END_GAP - _start - RampartShape.STAIRS_LANDING) / RampartShape.STAIRS_RUN));
            while (StepCount < most)
            {
                StepCount++;
                float end = RampartShape.STAIRS_LANDING + StepCount * RampartShape.STAIRS_RUN;
                if (point.Top - StepCount * RampartShape.STAIRS_RISE > GetLow(end) + RampartShape.STAIRS_RISE) continue;
                IsLanded = true;
                break;
            }
        }

        /// <summary>참의 시작에서 distance 만큼 내려간 쪽의 자리 (월드)</summary>
        public void At(float distance, float offset, out double x, out double y)
        {
            Run.AtStraight(ToS(distance), offset, out x, out y);
        }

        /// <summary>그 자리의 가장 낮은 땅 (월드)</summary>
        public float GetLow(float distance) => _leg.GetInnerLow(ToS(distance) / Run.Length);

        private float ToS(float distance) => _isBack ? Run.Length - _start - distance : _start + distance;
    }
}
