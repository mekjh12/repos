using Structures;
using System;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>
    /// # 길을 이어 줄 곳 (RoadLinkTarget)
    /// 성문이나 마을 하나. 가장 가까운 길까지 저절로 길을 낼 때 쓴다
    ///
    /// | 것 | 시작하는 자리 | 나아갈 쪽 |
    /// |---|---|---|
    /// | 성문 | 성문 밖 `GATE_OUT` | 성 밖 |
    /// | 마을 | 집들의 가운데 | 정하지 않음 |
    ///
    /// - 마을은 `HOUSE_GAP` 안에 있는 집끼리 묶은 것이다. 성안의 집은 성문이 맡으므로 뺀다
    /// </summary>
    public sealed class RoadLinkTarget
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const double GATE_OUT = 12.0;           // 성문의 가운데에서 밖으로 나온 거리 (m)
        private const double HOUSE_GAP = 45.0;          // 이 안에 있으면 한마을로 본다 (m)
        private const int MIN_HOUSES = 4;               // 마을로 보는 가장 적은 집의 수

        // ── 속성 ─────────────────────────────────────────────────────
        /// <summary>시작하는 자리 X (월드)</summary>
        public double X { get; private set; }

        /// <summary>시작하는 자리 Y (월드)</summary>
        public double Y { get; private set; }

        /// <summary>나아갈 쪽 X. 정하지 않으면 X 와 Y 모두 0</summary>
        public double DirX { get; private set; }

        /// <summary>나아갈 쪽 Y</summary>
        public double DirY { get; private set; }

        /// <summary>집들의 자리 (월드). 성문이면 null</summary>
        public List<(double x, double y)> Houses { get; private set; }

        /// <summary>성문인가. 아니면 마을이다</summary>
        public bool IsGate => Houses == null;

        // ── 생성자 ───────────────────────────────────────────────────
        private RoadLinkTarget()
        {
        }

        // ── 정적함수 ─────────────────────────────────────────────────
        /// <summary>둘레의 성문과 마을을 가까운 것부터 모은다. 올라와 있는 구조물만 본다</summary>
        /// <param name="reach">살피는 거리 (m)</param>
        public static List<RoadLinkTarget> Collect(StructureStore store, RampartStore ramparts, double worldX, double worldY, float reach)
        {
            List<RoadLinkTarget> targets = new List<RoadLinkTarget>();
            List<CityArea> cities = new List<CityArea>();
            foreach (Rampart rampart in ramparts.Ramparts)
            {
                if (rampart.IsClosed && rampart.Profile.Grade == RampartProfile.CAPITAL_GRADE) cities.Add(CityArea.Of(rampart));
                for (int i = 0; i < rampart.PointCount; i++)
                {
                    RampartPoint point = rampart.GetPoint(i);
                    if (point.Kind != RampartPointKind.Gate) continue;

                    // 밖은 나아가는 방향의 오른쪽이다 (Rampart)
                    double side = rampart.IsOuterLeft ? -1.0 : 1.0, outX = point.GateY * side, outY = -point.GateX * side;
                    targets.Add(new RoadLinkTarget { X = point.X + outX * GATE_OUT, Y = point.Y + outY * GATE_OUT, DirX = outX, DirY = outY });
                }
            }
            CollectVillages(store, cities, worldX, worldY, reach, targets);
            targets.RemoveAll(target => GetGap(target.X, target.Y, worldX, worldY) > reach);
            targets.Sort((a, b) => GetGap(a.X, a.Y, worldX, worldY).CompareTo(GetGap(b.X, b.Y, worldX, worldY)));
            return targets;
        }

        private static void CollectVillages(StructureStore store, List<CityArea> cities, double worldX, double worldY, float reach, List<RoadLinkTarget> output)
        {
            List<Building> buildings = new List<Building>();
            List<(double x, double y)> houses = new List<(double x, double y)>();
            store.CollectBuildingsNear(worldX, worldY, reach, reach, buildings);
            foreach (Building building in buildings)
            {
                double x = building.ZoneX * (double)store.ZoneSize + building.LocalX, y = building.ZoneY * (double)store.ZoneSize + building.LocalY;
                if (!cities.Exists(city => city.Contains(x, y))) houses.Add((x, y));
            }

            while (houses.Count > 0)
            {
                // 하나에서 시작해 가까운 집을 모두 끌어온다
                List<(double x, double y)> group = new List<(double x, double y)> { houses[houses.Count - 1] };
                houses.RemoveAt(houses.Count - 1);
                for (int i = 0; i < group.Count; i++)
                    for (int k = houses.Count - 1; k >= 0; k--)
                    {
                        if (GetGap(group[i].x, group[i].y, houses[k].x, houses[k].y) > HOUSE_GAP) continue;
                        group.Add(houses[k]);
                        houses.RemoveAt(k);
                    }
                if (group.Count < MIN_HOUSES) continue;

                double sumX = 0.0, sumY = 0.0;
                foreach ((double x, double y) house in group)
                {
                    sumX += house.x;
                    sumY += house.y;
                }
                output.Add(new RoadLinkTarget { X = sumX / group.Count, Y = sumY / group.Count, Houses = group });
            }
        }

        private static double GetGap(double ax, double ay, double bx, double by)
        {
            return Math.Sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by));
        }
    }
}
