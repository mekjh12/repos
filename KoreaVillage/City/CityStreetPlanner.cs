using Landscape;
using Structures;
using System;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>
    /// # 도성의 길 내기 (CityStreetPlanner)
    /// 성문과 궁문을 잇는 길과 마을의 안길을 정한다
    ///
    /// | 길 | 지나는 곳 |
    /// |---|---|
    /// | 큰길 | 앞 성문에서 궁문까지 곧게. 대로 17 m |
    /// | 가로길 | 양옆의 성문에서 궁문 앞까지. 한길 5 m |
    /// | 안길 | 궁의 양옆으로 하나씩, 앞마을을 가로질러 하나. 마을 길 3.4 m |
    ///
    /// - 놓은 길(`Road`, `RoadOrigin.City`)로 낸다. 땅은 고르지도 다듬지도 않는다
    /// - 물, 가파른 곳, 궁에서는 끊긴다
    /// </summary>
    internal sealed class CityStreetPlanner
    {
        private const float GATE_OUT = 30.0f;           // 성문 밖으로 내는 길이 (m)
        private const float GATE_REACH = 36.0f;         // 성문의 가운데에서 이 안이면 성벽과의 거리를 보지 않는다 (m)
        private const float WALL_GAP = 9.0f;            // 성벽의 줄에서 띄우는 거리 (m)
        private const float MAX_DROP = 4.0f;            // 길 한 토막의 높이 차이의 최대 (m)
        private const float STEP = 9.6f;                // 놓을 수 있는지 살피는 토막의 길이 (m)
        private const int MIN_STEPS = 3;                // 이보다 짧게 끊긴 길은 내지 않는다 (토막)
        private const float MAIN_WIDTH = 17.0f;         // 큰길의 폭 (m)
        private const float CROSS_WIDTH = 5.0f;         // 가로길의 폭 (m)
        private const float LANE_WIDTH = 3.4f;          // 안길의 폭 (m)

        private readonly StructureStore _store;         // 구조물 저장소
        private readonly IVillageGround _ground;        // 땅

        /// <summary>
        /// 생성자
        /// </summary>
        public CityStreetPlanner(StructureStore store, IVillageGround ground)
        {
            _store = store;
            _ground = ground;
        }

        /// <summary>길을 정해 계획에 넣고, 놓을 길을 만든다. 땅을 고른 뒤에 부른다.</summary>
        /// <param name="output">비우고 채운다</param>
        public void Plan(CityPlan plan, List<Road> output)
        {
            output.Clear();
            plan.Streets.Clear();
            float half = plan.Size.HalfWidth, front = plan.Size.Front;
            List<(double u, double v)> gates = new List<(double u, double v)>();
            foreach (CityWallPoint point in plan.Points)
                if (point.Kind == RampartPointKind.Gate)
                {
                    plan.ToLocal(point.X, point.Y, out double u, out double v);
                    gates.Add((u, v));
                }

            // 큰길
            (double u, double v) main = gates.Find(gate => Math.Abs(gate.u) < half * 0.5);
            AddLine(plan, 0.0, main.v - GATE_OUT, 0.0, -5.0, RoadKind.Great, MAIN_WIDTH, output);

            // 가로길. 성문을 곧게 지난 뒤 궁문 앞으로 간다
            foreach ((double u, double v) gate in gates)
            {
                int side = Math.Sign(gate.u);
                if (Math.Abs(gate.u) < half * 0.5) continue;
                AddLine(plan, gate.u + side * GATE_OUT, gate.v, gate.u - side * 20.0, gate.v, RoadKind.Highway, CROSS_WIDTH, output);
                AddLine(plan, gate.u - side * 20.0, gate.v, side * MAIN_WIDTH * 0.25, -CityPlan.PLAZA - MAIN_WIDTH * 0.25, RoadKind.Highway, CROSS_WIDTH, output);
            }

            // 안길
            double lane = (CityPlan.PALACE_HALF + half) * 0.5, middle = -CityPlan.PLAZA - (front - CityPlan.PLAZA) * 0.52;
            for (int side = -1; side <= 1; side += 2)
            {
                AddLine(plan, side * lane, -front * 0.72, side * lane, CityPlan.REAR - 45.0, RoadKind.Village, LANE_WIDTH, output);
                AddLine(plan, 0.0, middle, side * half * 0.8, middle, RoadKind.Village, LANE_WIDTH, output);
            }
        }

        /// <summary>곧은 길 하나를 낸다. 낼 수 없는 곳에서는 끊는다.</summary>
        private void AddLine(CityPlan plan, double u0, double v0, double u1, double v1, RoadKind kind, float width, List<Road> output)
        {
            double length = Math.Sqrt((u1 - u0) * (u1 - u0) + (v1 - v0) * (v1 - v0)), dirU = (u1 - u0) / length, dirV = (v1 - v0) / length;
            int count = Math.Max(1, (int)Math.Ceiling(length / STEP));
            double step = length / count;
            float yaw = plan.Palace.Wall.Yaw + (float)Math.Atan2(dirV, dirU);
            int start = 0;
            for (int i = 0; i <= count; i++)
            {
                if (i < count)
                {
                    double along = (i + 0.5) * step;
                    plan.ToWorld(u0 + dirU * along, v0 + dirV * along, out double x, out double y);
                    if (IsClear(plan, x, y, yaw, width)) continue;
                }

                // 여기서 끊긴다
                if (i - start >= MIN_STEPS)
                {
                    plan.ToWorld(u0 + dirU * start * step, v0 + dirV * start * step, out double fromX, out double fromY);
                    plan.ToWorld(u0 + dirU * i * step, v0 + dirV * i * step, out double toX, out double toY);
                    output.Add(new Road(kind, width, new[] { new RoadPoint(fromX, fromY), new RoadPoint(toX, toY) }, RoadOrigin.City));
                    plan.Streets.Add(new CityStreet { X = (fromX + toX) * 0.5, Y = (fromY + toY) * 0.5, Cos = (float)Math.Cos(yaw), Sin = (float)Math.Sin(yaw), HalfX = (float)((i - start) * step * 0.5), HalfY = width * 0.5f });
                }
                start = i + 1;
            }
        }

        /// <summary>길 한 토막을 낼 수 있는 자리인가</summary>
        private bool IsClear(CityPlan plan, double x, double y, float yaw, float width)
        {
            if (plan.IsPalace(x, y, STEP * 0.4f)) return false;
            if (!plan.IsNearGate(x, y, GATE_REACH) && (!plan.Area.Contains(x, y) || plan.Area.GetWallDistance(x, y) < WALL_GAP)) return false;

            float cos = (float)Math.Cos(yaw), sin = (float)Math.Sin(yaw), lowest = float.MaxValue, highest = float.MinValue;
            for (int j = -1; j <= 1; j++)
                for (int i = -1; i <= 1; i++)
                {
                    double along = i * STEP * 0.5, across = j * width * 0.5;
                    double px = x + along * cos - across * sin, py = y + along * sin + across * cos;
                    float? height = _ground.SampleHeight((float)px, (float)py);
                    if (!height.HasValue || _ground.GetWaterDistance(px, py) < 2.0f || !_ground.IsZoneLoaded(_store.ToZone(px), _store.ToZone(py))) return false;
                    lowest = Math.Min(lowest, height.Value);
                    highest = Math.Max(highest, height.Value);
                }
            return highest - lowest <= MAX_DROP;
        }
    }
}
