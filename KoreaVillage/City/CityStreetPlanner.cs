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
    /// | 큰길 | 앞 성문에서 궁문까지 곧게. 폭 약 17 m |
    /// | 가로길 | 양옆의 성문에서 궁문 앞까지 |
    /// | 안길 | 궁의 양옆으로 하나씩, 앞마을을 가로질러 하나 |
    ///
    /// - 길은 보이지 않는 부재 `다진 마당`을 이어 놓은 흙바닥이다. 땅은 고르지 않는다
    /// - 물, 가파른 곳, 이미 지은 것에서는 끊긴다
    /// </summary>
    internal sealed class CityStreetPlanner
    {
        private const float GATE_OUT = 30.0f;           // 성문 밖으로 내는 길이 (m)
        private const float GATE_REACH = 36.0f;         // 성문의 가운데에서 이 안이면 성벽과의 거리를 보지 않는다 (m)
        private const float WALL_GAP = 9.0f;            // 성벽의 줄에서 띄우는 거리 (m)
        private const float MAX_DROP = 4.0f;            // 길 한 장의 높이 차이의 최대 (m)
        private const int MIN_TILES = 3;                // 이보다 짧게 끊긴 길은 내지 않는다 (장)

        private static readonly PieceKind TILE = PalaceGroundPieces.PackedYard;     // 길 한 장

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

        /// <summary>길을 정해 계획에 넣고, 놓을 부재를 만든다. 땅을 고른 뒤에 부른다.</summary>
        /// <param name="output">비우고 채운다</param>
        public void Plan(CityPlan plan, List<Piece> output)
        {
            output.Clear();
            plan.Streets.Clear();
            float width = TILE.Width, half = plan.Size.HalfWidth, front = plan.Size.Front;
            List<(double u, double v)> gates = new List<(double u, double v)>();
            foreach (CityWallPoint point in plan.Points)
                if (point.Kind == RampartPointKind.Gate)
                {
                    plan.ToLocal(point.X, point.Y, out double u, out double v);
                    gates.Add((u, v));
                }

            // 큰길. 두 장을 나란히 놓는다
            (double u, double v) main = gates.Find(gate => Math.Abs(gate.u) < half * 0.5);
            AddLine(plan, 0.0, main.v - GATE_OUT, 0.0, -5.0, 2, output);

            // 가로길. 성문을 곧게 지난 뒤 궁문 앞으로 간다
            foreach ((double u, double v) gate in gates)
            {
                int side = Math.Sign(gate.u);
                if (Math.Abs(gate.u) < half * 0.5) continue;
                AddLine(plan, gate.u + side * GATE_OUT, gate.v, gate.u - side * 20.0, gate.v, 1, output);
                AddLine(plan, gate.u - side * 20.0, gate.v, side * width, -CityPlan.PLAZA - width * 0.5, 1, output);
            }

            // 안길
            double lane = (CityPlan.PALACE_HALF + half) * 0.5, middle = -CityPlan.PLAZA - (front - CityPlan.PLAZA) * 0.52;
            for (int side = -1; side <= 1; side += 2)
            {
                AddLine(plan, side * lane, -front * 0.72, side * lane, CityPlan.REAR - 45.0, 1, output);
                AddLine(plan, side * width, middle, side * half * 0.8, middle, 1, output);
            }
        }

        /// <summary>곧은 길 하나를 낸다. 낼 수 없는 곳에서는 끊는다.</summary>
        /// <param name="rows">나란히 놓는 장의 수</param>
        private void AddLine(CityPlan plan, double u0, double v0, double u1, double v1, int rows, List<Piece> output)
        {
            const float OVERLAP = 2.4f;         // 나란한 두 장이 겹치는 폭 (m)
            double length = Math.Sqrt((u1 - u0) * (u1 - u0) + (v1 - v0) * (v1 - v0)), dirU = (u1 - u0) / length, dirV = (v1 - v0) / length;
            int count = Math.Max(1, (int)Math.Ceiling(length / TILE.Width));
            double step = length / count;
            float yaw = plan.Palace.Wall.Yaw + (float)Math.Atan2(dirV, dirU), width = TILE.Width + (rows - 1) * (TILE.Width - OVERLAP);
            List<Piece> run = new List<Piece>(), tiles = new List<Piece>();
            int start = 0;
            for (int i = 0; i <= count; i++)
            {
                tiles.Clear();
                for (int row = 0; row < rows && i < count; row++)
                {
                    double along = (i + 0.5) * step, offset = (row - (rows - 1) * 0.5) * (TILE.Width - OVERLAP);
                    plan.ToWorld(u0 + dirU * along - dirV * offset, v0 + dirV * along + dirU * offset, out double x, out double y);
                    Piece tile = TryCreateTile(plan, x, y, yaw);
                    if (tile != null) tiles.Add(tile);
                }
                if (i < count && tiles.Count == rows)
                {
                    run.AddRange(tiles);
                    continue;
                }

                // 여기서 끊긴다
                if (i - start >= MIN_TILES)
                {
                    double middle = (start + i) * 0.5 * step;
                    plan.ToWorld(u0 + dirU * middle, v0 + dirV * middle, out double x, out double y);
                    plan.Streets.Add(new CityStreet { X = x, Y = y, Cos = (float)Math.Cos(yaw), Sin = (float)Math.Sin(yaw), HalfX = (float)((i - start) * step * 0.5), HalfY = width * 0.5f });
                    output.AddRange(run);
                }
                run.Clear();
                start = i + 1;
            }
        }

        /// <summary>길 한 장. 놓을 수 없는 자리이면 null</summary>
        private Piece TryCreateTile(CityPlan plan, double x, double y, float yaw)
        {
            if (plan.IsPalace(x, y, TILE.Width * 0.4f)) return null;
            if (!plan.IsNearGate(x, y, GATE_REACH) && (!plan.Area.Contains(x, y) || plan.Area.GetWallDistance(x, y) < WALL_GAP)) return null;

            Footprint area = new Footprint(x, y, TILE.Width, TILE.Depth, yaw);
            float cos = (float)Math.Cos(yaw), sin = (float)Math.Sin(yaw), lowest = float.MaxValue, highest = float.MinValue;
            for (int j = -1; j <= 1; j++)
                for (int i = -1; i <= 1; i++)
                {
                    double px = x + (i * cos - j * sin) * area.HalfX, py = y + (i * sin + j * cos) * area.HalfY;
                    float? height = _ground.SampleHeight((float)px, (float)py);
                    if (!height.HasValue || _ground.GetWaterDistance(px, py) < 2.0f || !_ground.IsZoneLoaded(_store.ToZone(px), _store.ToZone(py))) return null;
                    lowest = Math.Min(lowest, height.Value);
                    highest = Math.Max(highest, height.Value);
                }
            if (highest - lowest > MAX_DROP) return null;

            // 땅속에 묻혀 밟히지 않게 가장 낮은 땅에 맞춘다
            int zoneX = _store.ToZone(x), zoneY = _store.ToZone(y);
            float top = lowest - PalaceGroundPieces.DEPTH;
            return new Piece(TILE, zoneX, zoneY, (float)(x - zoneX * (double)_store.ZoneSize), (float)(y - zoneY * (double)_store.ZoneSize),
                top, top - TILE.Thickness, (float)Math.IEEERemainder(yaw, Math.PI * 2.0), true) { IsGenerated = true };
        }
    }
}
