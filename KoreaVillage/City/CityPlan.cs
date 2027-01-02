using Common.Abstractions;
using Structures;
using System;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>도성의 크기</summary>
    public sealed class CitySize
    {
        /// <summary>모든 크기. 큰 것부터</summary>
        public static readonly IReadOnlyList<CitySize> All = new[]
        {
            new CitySize("큰 도성", 200.0f, 250.0f, 90),
            new CitySize("도성", 160.0f, 200.0f, 60),
            new CitySize("작은 도성", 128.0f, 160.0f, 36),
        };

        /// <summary>이름</summary>
        public string Name { get; }

        /// <summary>가로의 절반 (m)</summary>
        public float HalfWidth { get; }

        /// <summary>궁문에서 앞 성문까지 (m)</summary>
        public float Front { get; }

        /// <summary>살림집의 가장 많은 수</summary>
        public int Households { get; }

        private CitySize(string name, float halfWidth, float front, int households)
        {
            Name = name;
            HalfWidth = halfWidth;
            Front = front;
            Households = households;
        }
    }

    /// <summary>도성의 성벽의 점 하나</summary>
    public struct CityWallPoint
    {
        public double X;                // 자리 X (월드)
        public double Y;                // 자리 Y (월드)
        public RampartPointKind Kind;   // 세울 것
        internal int Link;              // 이 점으로 오는 구간이 무엇인가. 0 이상이면 그 마디에서 다음 마디로 가는 길, 음수이면 -1 - 마디 (성문의 곧은 구간)
    }

    /// <summary>도성의 길 한 토막. 곧은 네모이다</summary>
    internal struct CityStreet
    {
        public double X;        // 가운데 X (월드)
        public double Y;        // 가운데 Y (월드)
        public float Cos;       // 길의 방향
        public float Sin;       // 길의 방향
        public float HalfX;     // 길이의 절반 (m)
        public float HalfY;     // 폭의 절반 (m)

        /// <summary>길 가장자리까지의 거리 (m). 길 위는 음수</summary>
        public float GetDistance(double x, double y)
        {
            float dx = (float)(x - X), dy = (float)(y - Y);
            float u = Math.Abs(dx * Cos + dy * Sin) - HalfX, v = Math.Abs(-dx * Sin + dy * Cos) - HalfY;
            if (u <= 0.0f && v <= 0.0f) return Math.Max(u, v);
            u = Math.Max(u, 0.0f);
            v = Math.Max(v, 0.0f);
            return (float)Math.Sqrt(u * u + v * v);
        }
    }

    /// <summary>
    /// # 도성 하나의 계획 (CityPlan)
    /// 궁의 자리와 크기, 성벽의 점, 성문 셋, 길. `CitySiteFinder` 가 만든다
    ///
    /// ## 자리
    /// 궁문의 가운데가 원점이다. 밖에서 궁문을 바라볼 때 오른쪽이 u, 궁의 안쪽이 v 이다 (m)
    /// | 것 | 자리 |
    /// |---|---|
    /// | 궁 | u -55 ~ 55, v 0 ~ 278 |
    /// | 앞 성문 | u 0, v -`Front` 둘레. 궁문까지 큰길이 곧게 난다 |
    /// | 옆 성문 둘 | u 가 `HalfWidth` 둘레, v -30 둘레. 궁문 앞을 지나는 길로 이어진다 |
    /// | 뒤 성벽 | v 318 둘레. 성문이 없다 |
    /// </summary>
    public sealed class CityPlan
    {
        internal const float PALACE_HALF = PalaceMaker.COUNT_X * KoreaPieces.KAN * 0.5f;     // 궁의 가로의 절반 (m)
        internal const float PALACE_DEPTH = PalaceMaker.COUNT_Y * KoreaPieces.KAN;           // 궁의 앞뒤 (m)
        internal const float REAR = PALACE_DEPTH + 40.0f;       // 궁문에서 뒤 성벽까지 (m)
        internal const float PLAZA = 30.0f;                     // 궁문에서 그 앞을 지나는 길까지 (m)
        private const float WALL_GAP = 9.0f;                    // 집을 성벽의 줄에서 띄우는 거리 (m)
        private const float GATE_GAP = 27.0f;                   // 집을 성문의 가운데에서 띄우는 거리 (m)
        private const float PALACE_GAP = 7.0f;                  // 집을 궁담에서 띄우는 거리 (m)

        private readonly double _originX, _originY;     // 궁문의 가운데 (월드)
        private readonly double _cos, _sin;             // u 의 방향

        /// <summary>궁의 자리</summary>
        public PalaceSite Palace { get; }

        /// <summary>크기</summary>
        public CitySize Size { get; }

        /// <summary>성벽의 점. 시계 반대 방향으로 돈다. 첫 점은 성문이 아니다</summary>
        public IReadOnlyList<CityWallPoint> Points { get; private set; }

        /// <summary>성벽이 두른 땅</summary>
        public CityArea Area { get; private set; }

        /// <summary>집을 지을 만한 땅의 넓이 (m²). 길도 들어 있다</summary>
        public float TownArea { get; internal set; }

        /// <summary>지을 살림집의 수</summary>
        public int Households { get; internal set; }

        /// <summary>길</summary>
        internal List<CityStreet> Streets { get; } = new List<CityStreet>();

        /// <summary>성벽의 길이 (m)</summary>
        public float WallLength { get; private set; }

        /// <summary>
        /// 생성자
        /// </summary>
        internal CityPlan(PalaceSite palace, CitySize size)
        {
            Palace = palace;
            Size = size;
            palace.Wall.ToWorld(PalaceMaker.COUNT_X * 0.5, 0.0, out _originX, out _originY);
            _cos = Math.Cos(palace.Wall.Yaw);
            _sin = Math.Sin(palace.Wall.Yaw);
        }

        /// <summary>계획의 자리를 월드로 바꾼다.</summary>
        public void ToWorld(double u, double v, out double x, out double y)
        {
            x = _originX + u * _cos - v * _sin;
            y = _originY + u * _sin + v * _cos;
        }

        /// <summary>월드의 자리를 계획의 자리로 바꾼다.</summary>
        public void ToLocal(double x, double y, out double u, out double v)
        {
            double dx = x - _originX, dy = y - _originY;
            u = dx * _cos + dy * _sin;
            v = -dx * _sin + dy * _cos;
        }

        /// <summary>궁이나 그 둘레 gap 안인가</summary>
        internal bool IsPalace(double x, double y, float gap)
        {
            ToLocal(x, y, out double u, out double v);
            return Math.Abs(u) < PALACE_HALF + gap && v > -gap && v < PALACE_DEPTH + gap;
        }

        /// <summary>마을이 써도 되는 땅인가: 성벽의 안이고, 궁과 성벽과 성문에서 떨어져 있다</summary>
        public bool IsOpen(double x, double y)
        {
            if (IsPalace(x, y, PALACE_GAP) || !Area.Contains(x, y) || Area.GetWallDistance(x, y) < WALL_GAP) return false;
            return !IsNearGate(x, y, GATE_GAP);
        }

        /// <summary>성문의 가운데에서 distance 안인가</summary>
        internal bool IsNearGate(double x, double y, float distance)
        {
            foreach (CityWallPoint point in Points)
                if (point.Kind == RampartPointKind.Gate && (point.X - x) * (point.X - x) + (point.Y - y) * (point.Y - y) < distance * distance) return true;
            return false;
        }

        /// <summary>도성의 길의 가장자리까지의 거리 (m). 길 위는 음수</summary>
        internal float GetStreetDistance(double x, double y)
        {
            float nearest = float.MaxValue;
            for (int i = 0; i < Streets.Count; i++) nearest = Math.Min(nearest, Streets[i].GetDistance(x, y));
            return nearest;
        }

        /// <summary>성문마다 성문을 세울 자리. 성벽의 점의 순서이다</summary>
        public List<PalaceYardPlan> CreateGatePlans()
        {
            List<PalaceYardPlan> plans = new List<PalaceYardPlan>();
            for (int i = 1; i < Points.Count; i++)
            {
                if (Points[i].Kind != RampartPointKind.Gate) continue;
                double dx = Points[i].X - Points[i - 1].X, dy = Points[i].Y - Points[i - 1].Y, length = Math.Sqrt(dx * dx + dy * dy);
                plans.Add(RampartPlanner.CreateGatePlan(new RampartPoint(Points[i].X, Points[i].Y, 0.0f, 0.0f, RampartPointKind.Gate, (float)(dx / length), (float)(dy / length)), false));
            }
            return plans;
        }

        /// <summary>앞마을의 네모. 숲을 베어 집 지을 땅을 연다. 궁의 옆과 뒤의 숲은 남긴다</summary>
        public GroundRect GetTownRect()
        {
            ToWorld(0.0, -Size.Front * 0.42, out double x, out double y);
            return new GroundRect { X = (float)x, Y = (float)y, Cos = (float)_cos, Sin = (float)_sin, HalfX = Size.HalfWidth * 0.75f, HalfY = Size.Front * 0.40f };
        }

        /// <summary>마을의 성격과 가운데. `VillageMaker.Start` 에 넘긴다</summary>
        public VillageCharacter CreateVillage(out double centerX, out double centerY)
        {
            double middle = (REAR - Size.Front) * 0.5 - REAR * 0.15;        // 앞마을 쪽으로 조금 치우친다
            ToWorld(0.0, middle, out centerX, out centerY);
            double reach = Math.Max(middle + Size.Front, REAR * 0.85 - middle);
            return VillageCharacter.CreateCapital(Size.Name, (float)Math.Sqrt(reach * reach + Size.HalfWidth * Size.HalfWidth * 0.5), Households);
        }

        /// <summary>성벽의 점을 정한다.</summary>
        internal void SetPoints(List<CityWallPoint> points)
        {
            Points = points;
            Area = new CityArea(points.ConvertAll(point => (point.X, point.Y)));
            double length = 0.0;
            for (int i = 0; i < points.Count; i++)
            {
                CityWallPoint a = points[i], b = points[(i + 1) % points.Count];
                length += Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
            }
            WallLength = (float)length;
        }
    }
}
