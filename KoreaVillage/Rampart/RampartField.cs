using Common.Abstractions;
using Structures;
using System;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>
    /// # 놓인 성벽 (RampartField)
    /// 저장소의 성벽마다 모양을 만들어 두고, 딛기와 부딪힘, 겨누기를 셈한다
    /// - 바꾼 뒤에는 `Refresh` 를 부른다. 바뀐 성벽만 새로 만든다
    ///
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class RampartField
    {
        private const float CELL = 8.0f;        // 덩어리를 나누어 담는 칸의 한 변 (m)
        private const int PUSH_COUNT = 5;       // 모퉁이에서 여러 덩어리에 닿을 때 되풀이하는 최대 횟수

        private sealed class Entry
        {
            public RampartShape Shape;      // 모양
            public int Version;             // 만들 때의 `Rampart.Version`
        }

        private readonly Dictionary<Rampart, Entry> _entries = new Dictionary<Rampart, Entry>();                            // 성벽마다의 모양
        private readonly Dictionary<(int, int), List<RampartSolid>> _cells = new Dictionary<(int, int), List<RampartSolid>>();      // 칸마다 걸친 덩어리
        private readonly List<RampartShape> _shapes = new List<RampartShape>();                                             // 모든 모양

        /// <summary>저장소</summary>
        public RampartStore Store { get; }

        /// <summary>모든 성벽의 모양</summary>
        public IReadOnlyList<RampartShape> Shapes => _shapes;

        /// <summary>`Refresh` 할 때마다 늘어나는 값</summary>
        public int Version { get; private set; }

        /// <summary>
        /// 생성자
        /// </summary>
        public RampartField(RampartStore store)
        {
            Store = store ?? throw new ArgumentNullException(nameof(store));
            Refresh();
        }

        /// <summary>저장소에서 바뀐 것을 반영한다.</summary>
        public void Refresh()
        {
            Version++;
            _shapes.Clear();
            _cells.Clear();
            HashSet<Rampart> live = new HashSet<Rampart>();
            foreach (Rampart rampart in Store.Ramparts)
            {
                live.Add(rampart);
                if (!_entries.TryGetValue(rampart, out Entry entry) || entry.Version != rampart.Version)
                    _entries[rampart] = entry = new Entry { Shape = new RampartShape(rampart), Version = rampart.Version };
                _shapes.Add(entry.Shape);
                foreach (RampartSolid solid in entry.Shape.Solids) AddToCells(solid);
            }
            List<Rampart> gone = new List<Rampart>();
            foreach (Rampart rampart in _entries.Keys) if (!live.Contains(rampart)) gone.Add(rampart);
            foreach (Rampart rampart in gone) _entries.Remove(rampart);
        }

        /// <summary>성벽의 모양. 저장소에 없는 것이면 null</summary>
        public RampartShape Find(Rampart rampart)
        {
            return rampart != null && _entries.TryGetValue(rampart, out Entry entry) ? entry.Shape : null;
        }

        /// <summary>maxTopZ 이하에서 디딜 수 있는 윗면 가운데 가장 높은 것. 없으면 null</summary>
        public float? GetSupportHeight(float worldX, float worldY, float maxTopZ)
        {
            List<RampartSolid> solids = FindCell(worldX, worldY);
            if (solids == null) return null;

            float? best = null;
            foreach (RampartSolid solid in solids)
            {
                if (!solid.Contains(worldX, worldY)) continue;
                float top = solid.GetTop(worldX, worldY);
                if (top <= maxTopZ && (!best.HasValue || top > best.Value)) best = top;
            }
            return best;
        }

        /// <summary>세운 원기둥(캐릭터)을 성벽 밖으로 민다. 부딪히지 않았으면 false 이고 위치는 입력 그대로이다.</summary>
        /// <param name="footZ">발 높이 (월드)</param>
        /// <param name="radius">반지름 (m). 칸의 한 변보다 작아야 한다</param>
        /// <param name="stepHeight">걸어서 올라서는 턱의 높이 (m)</param>
        public bool ResolveCircle(float worldX, float worldY, float footZ, float radius, float stepHeight, out float resolvedX, out float resolvedY)
        {
            resolvedX = worldX;
            resolvedY = worldY;
            if (_cells.Count == 0) return false;

            double x = worldX, y = worldY;
            bool isHit = false;
            for (int i = 0; i < PUSH_COUNT; i++)
            {
                double deepest = 1.0e-4, moveX = 0.0, moveY = 0.0;
                List<RampartSolid> solids = FindCell(x, y);
                if (solids == null) break;
                foreach (RampartSolid solid in solids)
                {
                    if (solid.GetNearest(x, y, out double nearX, out double nearY) >= radius) continue;
                    if (solid.GetTop(nearX, nearY) <= footZ + stepHeight) continue;       // 딛고 올라선다
                    double push = solid.GetPush(x, y, radius, out double pushX, out double pushY);
                    if (push <= deepest) continue;
                    deepest = push;
                    moveX = pushX * push;
                    moveY = pushY * push;
                }
                if (moveX == 0.0 && moveY == 0.0) break;
                x += moveX;
                y += moveY;
                isHit = true;
            }
            if (!isHit) return false;
            resolvedX = (float)x;
            resolvedY = (float)y;
            return true;
        }

        /// <summary>그 자리가 성벽 속이거나 겉면에서 margin 안쪽인가</summary>
        public bool IsInside(float worldX, float worldY, float worldZ, float margin)
        {
            return FindAt(worldX, worldY, worldZ, margin) != null;
        }

        /// <summary>시선이 처음 닿는 성벽과 구간. 땅에 먼저 닿거나 없으면 false</summary>
        /// <param name="ground">월드 (x, y) 의 땅의 높이</param>
        public bool Pick(OpenGL.Vertex3f from, OpenGL.Vertex3f forward, float reach, Func<float, float, float?> ground, out Rampart rampart, out int leg)
        {
            const float STEP = 0.25f;       // 시선을 따라 살피는 간격 (m). 여장보다 얇다
            rampart = null;
            leg = -1;
            for (float t = 0.0f; t < reach; t += STEP)
            {
                float x = from.x + forward.x * t, y = from.y + forward.y * t, z = from.z + forward.z * t;
                RampartSolid solid = FindAt(x, y, z, 0.05f);
                if (solid != null)
                {
                    rampart = solid.Owner;
                    leg = solid.Leg;
                    return true;
                }
                float? height = ground(x, y);
                if (!height.HasValue || z < height.Value) return false;
            }
            return false;
        }

        /// <summary>그 자리에서 distance 안에 성벽이 있는가</summary>
        /// <param name="exceptOwner">보지 않을 성벽의, 아래 두 구간만 뺀다</param>
        /// <param name="exceptLeg">보지 않을 구간. 없으면 -1</param>
        /// <param name="exceptOther">보지 않을 다른 구간. 없으면 -1</param>
        public bool IsNear(double worldX, double worldY, float distance, Rampart exceptOwner, int exceptLeg, int exceptOther)
        {
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    List<RampartSolid> solids = FindCell(worldX + dx * distance, worldY + dy * distance);
                    if (solids == null) continue;
                    foreach (RampartSolid solid in solids)
                    {
                        if (solid.Owner == exceptOwner && (solid.Leg == exceptLeg || solid.Leg == exceptOther)) continue;
                        if (solid.GetNearest(worldX, worldY, out _, out _) < distance) return true;
                    }
                }
            }
            return false;
        }

        /// <summary>집과 논밭을 놓을 자리에서 distance 안에 성벽이 있는가. 낮은 성벽은 나중에 도성까지 올릴 수 있게 그 폭만큼 본다</summary>
        public bool IsNearKeep(double worldX, double worldY, float distance)
        {
            const float STEP_MOST = CELL;       // 칸을 건너뛰지 않는 가장 큰 간격 (m)
            float most = distance + RampartProfile.Palisade.KeepWiden, step = Math.Min(STEP_MOST, most);
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    List<RampartSolid> solids = FindCell(worldX + dx * step, worldY + dy * step);
                    if (solids == null) continue;
                    foreach (RampartSolid solid in solids)
                        if (solid.GetNearest(worldX, worldY, out _, out _) < distance + solid.Owner.Profile.KeepWiden) return true;
                }
            }
            return false;
        }

        /// <summary>성벽과 치성, 계단이 차지한 자리를 모은다.</summary>
        /// <param name="output">더할 목록. 비우지 않는다</param>
        /// <param name="isReserved">낮은 성벽도 도성의 폭으로 잡는가 (집과 논밭을 놓을 때)</param>
        internal void CollectAreas(List<Footprint> output, bool isReserved = false)
        {
            foreach (RampartShape shape in _shapes)
            {
                RampartProfile profile = isReserved ? RampartProfile.Capital : shape.Rampart.Profile;
                float foot = profile.AreaOuter, inner = profile.AreaInner;
                for (int i = 0; i < shape.Rampart.PointCount; i++)
                {
                    // 나무 문의 두 옆
                    RampartPoint point = shape.Rampart.GetPoint(i);
                    if (!RampartShape.IsWoodGate(point)) continue;
                    float half = (KoreaVillage.Rampart.WOOD_GATE_HALF - RampartShape.WOOD_GATE_OPENING) * 0.5f, away = RampartShape.WOOD_GATE_OPENING + half;
                    for (int side = -1; side <= 1; side += 2)
                        output.Add(new Footprint(point.X + (double)point.GateX * away * side, point.Y + (double)point.GateY * away * side,
                            half * 2.0f, shape.Rampart.Profile.Outer - shape.Rampart.Profile.Inner, (float)Math.Atan2(point.GateY, point.GateX)));
                }
                foreach (RampartRun run in shape.Runs)
                {
                    run.AtStraight(run.Length * 0.5f, (foot + inner) * 0.5f, out double x, out double y);
                    output.Add(new Footprint(x, y, run.Length, foot - inner, (float)Math.Atan2(run.DirY, run.DirX)));
                }
                foreach (RampartBastion bastion in shape.Bastions)
                {
                    bastion.At(0.0f, RampartShape.BASTION_FRONT * 0.5f, out double x, out double y);
                    bastion.Turn(1.0f, 0.0f, out float alongX, out float alongY);
                    output.Add(new Footprint(x, y, RampartShape.BASTION_HALF * 2.0f, RampartShape.BASTION_FRONT, (float)Math.Atan2(alongY, alongX)));
                }
            }
        }

        /// <summary>성벽과 치성, 계단이 차지한 자리를 덧붙인다. 성문은 구조물이 맡는다 (길 찾기)</summary>
        public void CollectObstacles(List<GroundRect> output)
        {
            List<Footprint> areas = new List<Footprint>();
            CollectAreas(areas);
            foreach (Footprint area in areas)
                output.Add(new GroundRect
                {
                    X = (float)area.X,
                    Y = (float)area.Y,
                    Cos = (float)Math.Cos(area.Yaw),
                    Sin = (float)Math.Sin(area.Yaw),
                    HalfX = area.HalfX,
                    HalfY = area.HalfY
                });
        }

        private RampartSolid FindAt(float worldX, float worldY, float worldZ, float margin)
        {
            List<RampartSolid> solids = FindCell(worldX, worldY);
            if (solids == null) return null;
            foreach (RampartSolid solid in solids)
                if (solid.GetNearest(worldX, worldY, out double x, out double y) <= margin && worldZ < solid.GetTop(x, y) + margin) return solid;
            return null;
        }

        /// <summary>칸에 담는다. 반지름과 margin 만큼 넉넉히 담아, 찾을 때 칸 하나만 본다</summary>
        private void AddToCells(RampartSolid solid)
        {
            const double REACH = 1.0;       // 넉넉히 두는 거리 (m)
            for (int cy = ToCell(solid.MinY - REACH); cy <= ToCell(solid.MaxY + REACH); cy++)
            {
                for (int cx = ToCell(solid.MinX - REACH); cx <= ToCell(solid.MaxX + REACH); cx++)
                {
                    if (!_cells.TryGetValue((cx, cy), out List<RampartSolid> solids)) _cells[(cx, cy)] = solids = new List<RampartSolid>();
                    solids.Add(solid);
                }
            }
        }

        private List<RampartSolid> FindCell(double x, double y)
        {
            return _cells.TryGetValue((ToCell(x), ToCell(y)), out List<RampartSolid> solids) ? solids : null;
        }

        private static int ToCell(double value) => (int)Math.Floor(value / CELL);
    }
}
