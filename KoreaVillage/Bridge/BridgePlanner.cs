using System;
using System.Collections.Generic;
using Landscape;
using Structures;

namespace KoreaVillage
{
    /// <summary>
    /// # 다리 짜기 (BridgePlanner)
    /// 강가에서 건널 쪽을 정하면 이쪽 물가와 저쪽 물가를 찾아, 그 사이에 맞춘 조각들을 만든다. 놓는 것은 부르는 쪽이 한다
    ///
    /// ## 물가 찾기
    /// 강의 지도(`RiverMap`)를 건널 쪽으로 따라가며 물이 시작하는 곳과 끝나는 곳을 찾는다. `ISLAND` 보다 좁은 모래톱은 물로 본다
    ///
    /// ## 종류
    /// | 종류 | 조각 | 놓을 수 있는 물 |
    /// |---|---|---|
    /// | 징검다리 | 디딤돌을 `STONE_PITCH` 마다. 윗면은 수면 위 `STONE_RISE` | 깊이 `STONE_DEPTH` 까지. 여울이나 작은 내 |
    /// | 섶다리 | 상판을 한 칸(2.4 m)마다, 이음매마다 다리. 가운데는 수면 위 `BRUSH_RISE` | 깊이 약 5 m 까지 |
    /// | 나루터 | 이쪽 물가에서 배를 댈 수 있는 곳까지 널판길. 윗면은 수면 위 `LANDING_RISE` | 길이 `LANDING_LENGTH` 까지 |
    ///
    /// ## 높이
    /// - 조각은 모두 수평이다. 섶다리는 상판마다 높이를 `MAX_STEP` 안에서 달리하여 강가의 땅으로 내려온다. 캐릭터가 한 번에 오르는 높이보다 낮다
    /// - 강가가 낮거나 가파르면 한 칸씩 뭍으로 더 이어 본다
    ///
    /// ---
    /// > 다리는 낱개 조각으로 저장한다. 하나를 찍어 이어진 것을 모두 찾을 수 있다 (`CollectBridge`)
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class BridgePlanner
    {
        private const float SCAN = 0.5f;                // 물을 살피는 간격 (m)
        private const float START_REACH = 25.0f;        // 서 있는 곳에서 물가까지 가장 먼 거리 (m)
        private const float ISLAND = 3.0f;              // 이보다 좁은 뭍은 지나친다 (m)
        private const float MAX_STEP = 0.30f;           // 이웃한 상판의 높이 차이 (m)
        private const float MAX_CLIMB = 0.38f;          // 땅에서 다리로 한 번에 오르는 높이 (m). 캐릭터의 턱 높이(0.4)보다 낮게

        private const int BANK_EXTRA = 4;               // 강가가 낮거나 가파를 때 뭍으로 더 이어 보는 횟수

        private const float STONES_LENGTH = 60.0f;      // 징검다리의 가장 긴 길이 (m)
        private const float STONE_PITCH = 0.66f;        // 디딤돌 사이의 간격 (m). 디딤돌의 폭보다 좁아야 발이 빠지지 않는다
        private const float STONE_RISE = 0.22f;         // 디딤돌의 윗면이 수면 위로 나온 높이 (m)
        private const float STONE_MARGIN = 0.25f;       // 물가에서 뭍으로 이어지는 길이 (m)
        private const float STONE_DEPTH = 1.25f;        // 디딤돌을 놓을 수 있는 가장 깊은 물 (m)

        private const float BRUSH_LENGTH = 220.0f;      // 섶다리의 가장 긴 길이 (m)
        private const float BRUSH_RISE = 0.80f;         // 섶다리의 윗면이 수면 위로 나온 높이 (m)
        private const float BRUSH_ARCH = 0.20f;         // 가운데가 더 솟은 높이 (m)
        private const float BRUSH_MARGIN = 1.3f;        // 물가에서 뭍으로 이어지는 길이 (m)
        private const float LEG_BURIED = 0.35f;         // 다리가 강바닥에 박힌 깊이 (m)

        private const float LANDING_RISE = 0.30f;       // 나루터의 윗면이 수면 위로 나온 높이 (m). 나룻배의 이물 뱃전과 같다
        private const float LANDING_LENGTH = 24.0f;     // 나루터의 가장 긴 길이 (m)
        private const float LANDING_MARGIN = 1.0f;      // 물가에서 뭍으로 이어지는 길이 (m)
        private const float LANDING_DEPTH = 0.5f;       // 배를 대지 못할 때, 끝의 물이 적어도 이만큼 깊은 곳까지 놓는다 (m)
        private const float DOCK_GAP = 0.15f;           // 나루터의 끝과 배의 이물 사이 (m)

        private const float LINK = 2.9f;                // 같은 다리로 보는 조각 사이의 거리 (m)
        private const int SEED = 91;                    // 난수의 씨앗

        private readonly StructureStore _store;                         // 구조물 저장소
        private readonly Func<float, float, float?> _height;            // 땅의 높이. 없으면 null
        private readonly List<Piece> _near = new List<Piece>();         // 둘레의 조각 (재사용)
        private readonly List<Building> _buildings = new List<Building>();      // 둘레의 건물 (재사용)

        /// <summary>강의 지도. 아직 없으면 null</summary>
        public RiverMap Map { get; set; }

        /// <summary>배. 나루터에 배를 댈 자리를 찾고, 다리가 배에 걸리는지 본다. 없으면 null</summary>
        public BoatField Boats { get; set; }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        /// <param name="height">월드 (x, y) 의 땅 높이. 없으면 null</param>
        public BridgePlanner(StructureStore store, Func<float, float, float?> height)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _height = height ?? throw new ArgumentNullException(nameof(height));
        }

        /// <summary>
        /// 서 있는 곳에서 건널 쪽으로 다리를 짠다.
        /// </summary>
        /// <param name="kind">종류</param>
        /// <param name="x">서 있는 자리 X (월드)</param>
        /// <param name="y">서 있는 자리 Y (월드)</param>
        /// <param name="dirX">건널 쪽 X (길이 1)</param>
        /// <param name="dirY">건널 쪽 Y (길이 1)</param>
        /// <param name="plan">놓을 다리. 짤 수 없으면 null</param>
        /// <param name="problem">짤 수 없는 까닭. 짰으면 null</param>
        public bool TryPlan(BridgeKind kind, float x, float y, float dirX, float dirY, out BridgePlan plan, out string problem)
        {
            plan = null;
            if (Map == null)
            {
                problem = "강의 지도를 읽는 중";
                return false;
            }
            if (kind == BridgeKind.Landing) return TryPlanLanding(x, y, dirX, dirY, out plan, out problem);
            float longest = kind == BridgeKind.Stones ? STONES_LENGTH : BRUSH_LENGTH;
            if (!TryFindBanks(x, y, dirX, dirY, longest, out float near, out float far, out problem)) return false;

            Line line = new Line { X = x, Y = y, DirX = dirX, DirY = dirY };
            string first = null;        // 처음 걸린 까닭. 뭍으로 더 이어 본 뒤의 것보다 알아듣기 쉽다
            for (int extra = 0; extra <= BANK_EXTRA; extra++)
            {
                problem = kind == BridgeKind.Stones
                    ? PlanStones(line, near - STONE_MARGIN - extra * SCAN, far + STONE_MARGIN + extra * SCAN, out plan)
                    : PlanBrush(line, near - BRUSH_MARGIN - extra * SCAN * 2.0f, far + BRUSH_MARGIN + extra * SCAN * 2.0f, out plan);
                if (problem == null) break;
                first = first ?? problem;
            }
            if (problem != null) problem = first;
            if (problem == null) problem = FindConflict(plan);
            if (problem != null) plan = null;
            return problem == null;
        }

        /// <summary>조각 하나에서 이어진 다리의 조각을 모두 모은다. 다리의 조각이 아니면 비어 있다.</summary>
        public void CollectBridge(Piece start, List<Piece> output)
        {
            output.Clear();
            if (start == null || start.Kind.Role != PieceRole.Bridge) return;

            BridgeKind family = BridgePlan.GetKind(start.Kind);
            HashSet<Piece> visited = new HashSet<Piece> { start };
            output.Add(start);
            for (int i = 0; i < output.Count; i++)
            {
                double x = output[i].ZoneX * (double)_store.ZoneSize + output[i].LocalX, y = output[i].ZoneY * (double)_store.ZoneSize + output[i].LocalY;
                _store.CollectNear(x, y, LINK, LINK, _near);
                for (int k = 0; k < _near.Count; k++)
                {
                    Piece other = _near[k];
                    if (other.Kind.Role != PieceRole.Bridge || BridgePlan.GetKind(other.Kind) != family) continue;

                    double dx = other.ZoneX * (double)_store.ZoneSize + other.LocalX - x, dy = other.ZoneY * (double)_store.ZoneSize + other.LocalY - y;
                    if (dx * dx + dy * dy <= LINK * LINK && visited.Add(other)) output.Add(other);
                }
            }
        }

        /// <summary>건너는 줄. 자리는 서 있는 곳에서 잰 거리로 나타낸다</summary>
        private struct Line
        {
            public float X;         // 서 있는 자리 X (월드)
            public float Y;         // 서 있는 자리 Y (월드)
            public float DirX;      // 건널 쪽 X
            public float DirY;      // 건널 쪽 Y

            public float Yaw => (float)Math.Atan2(DirY, DirX);

            public float GetX(float t, float side = 0.0f) => X + DirX * t - DirY * side;

            public float GetY(float t, float side = 0.0f) => Y + DirY * t + DirX * side;
        }

        /// <summary>이쪽 물가까지의 거리를 찾는다. 물속에 서 있으면 뒤쪽의 물가를 찾는다.</summary>
        private bool TryFindNearBank(float x, float y, float dirX, float dirY, out float near)
        {
            near = 0.0f;
            if (IsWater(x, y))
            {
                while (IsWater(x + dirX * near, y + dirY * near))
                {
                    near -= SCAN;
                    if (near < -START_REACH) return false;
                }
                near += SCAN;
            }
            else
            {
                while (!IsWater(x + dirX * near, y + dirY * near))
                {
                    near += SCAN;
                    if (near > START_REACH) return false;
                }
            }
            return true;
        }

        /// <summary>이쪽 물가와 저쪽 물가까지의 거리를 찾는다. 물속에 서 있으면 뒤쪽의 물가를 찾는다.</summary>
        private bool TryFindBanks(float x, float y, float dirX, float dirY, float longest, out float near, out float far, out string problem)
        {
            far = 0.0f;
            problem = "앞에 강이 없음. 강가에 서서 건널 쪽을 봐야 한다";
            if (!TryFindNearBank(x, y, dirX, dirY, out near)) return false;

            float dry = 0.0f;
            for (float t = near; ; t += SCAN)
            {
                if (IsWater(x + dirX * t, y + dirY * t))
                {
                    dry = 0.0f;
                    far = t + SCAN;
                }
                else dry += SCAN;
                if (dry >= ISLAND) break;
                if (t - near <= longest) continue;

                problem = $"강이 너무 넓음. {longest:F0} m 까지 놓을 수 있다";
                return false;
            }
            problem = null;
            return true;
        }

        private bool IsWater(float x, float y)
        {
            return Map.TrySample(x, y, _store.ZoneSize, out _, out _, out float shore) && shore < 0.0f;
        }

        /// <summary>징검다리. 짤 수 없으면 까닭을 돌려준다</summary>
        private string PlanStones(Line line, float near, float far, out BridgePlan plan)
        {
            plan = null;
            int count = Math.Max(2, (int)Math.Ceiling((far - near) / STONE_PITCH) + 1);
            List<Piece> pieces = new List<Piece>(count);
            float before = 0.0f;
            for (int i = 0; i < count; i++)
            {
                float t = near + (far - near) * i / (count - 1), side = (GetDice(i, 0) - 0.5f) * 0.10f;
                float x = line.GetX(t, side), y = line.GetY(t, side);
                float? ground = _height(x, y);
                if (!ground.HasValue) return "지형을 읽는 중";

                float top = ground.Value + 0.05f;
                if (Map.TrySample(x, y, _store.ZoneSize, out float level, out _, out _))
                {
                    if (level - ground.Value > STONE_DEPTH) return $"물이 깊음 ({level - ground.Value:F1} m). {STONE_DEPTH:F1} m 보다 얕은 여울을 찾거나 섶다리를 놓는다";
                    top = Math.Max(top, level + STONE_RISE + (GetDice(i, 1) - 0.5f) * 0.05f);
                }
                if (i == 0 || i == count - 1)
                {
                    float outward = i == 0 ? -1.0f : 1.0f, edge = KoreaPieces.SteppingStone.Width * 0.5f;
                    float bank = Math.Min(GetEdgeGround(line, t + outward * (edge + 0.05f), ground.Value), GetEdgeGround(line, t + outward * (edge + 0.35f), ground.Value));
                    if (top - bank > MAX_CLIMB) return "강가가 너무 낮음";
                }
                if (i > 0 && Math.Abs(top - before) > MAX_CLIMB) return "강가가 너무 가파름";

                before = top;
                float turn = (GetDice(i, 2) - 0.5f) * 0.30f + (GetDice(i, 3) < 0.5f ? (float)Math.PI : 0.0f);      // 돌마다 조금 돌리고, 반은 뒤집어 놓는다
                pieces.Add(Create(KoreaPieces.SteppingStone, x, y, top, ground.Value - 0.15f, line.Yaw + turn, true));
            }
            plan = new BridgePlan(BridgeKind.Stones, pieces, far - near);
            return null;
        }

        /// <summary>섶다리. 짤 수 없으면 까닭을 돌려준다</summary>
        private string PlanBrush(Line line, float from, float to, out BridgePlan plan)
        {
            const int PROBES = 5;       // 상판 하나에서 땅을 재는 곳의 수
            const float LOW = 0.32f;    // 물 위의 상판이 수면에서 적어도 떨어져 있는 높이 (m)

            plan = null;
            int count = Math.Max(2, (int)Math.Ceiling((to - from) / KoreaPieces.BridgeDeck.Width));
            float pitch = (to - from) / count;
            float[] lowest = new float[count];      // 상판이 이보다 낮으면 땅이나 물에 잠긴다
            float highest = float.MinValue;         // 물의 가장 높은 수면
            for (int i = 0; i < count; i++)
            {
                lowest[i] = float.MinValue;
                for (int k = 0; k < PROBES; k++)
                {
                    float t = from + (i + k / (PROBES - 1.0f)) * pitch, x = line.GetX(t), y = line.GetY(t);
                    float? ground = _height(x, y);
                    if (!ground.HasValue) return "지형을 읽는 중";
                    lowest[i] = Math.Max(lowest[i], ground.Value + 0.04f);
                    if (!Map.TrySample(x, y, _store.ZoneSize, out float level, out _, out float shore) || shore >= 0.0f) continue;
                    lowest[i] = Math.Max(lowest[i], level + LOW);
                    highest = Math.Max(highest, level);
                }
            }

            // 양 끝의 땅에서 한 칸에 MAX_STEP 씩 올라 가운데의 높이가 된다
            float startGround = GetEdgeGround(line, from - 0.2f, lowest[0]), endGround = GetEdgeGround(line, to + 0.2f, lowest[count - 1]);
            float[] tops = new float[count];
            for (int i = 0; i < count; i++)
            {
                float middle = highest + BRUSH_RISE + BRUSH_ARCH * (float)Math.Sin(Math.PI * (i + 0.5f) / count);
                float rising = Math.Min(startGround + MAX_STEP * (i + 0.6f), endGround + MAX_STEP * (count - 1 - i + 0.6f));
                tops[i] = Math.Max(lowest[i], Math.Min(middle, rising));
            }
            for (int i = 1; i < count; i++) tops[i] = Math.Max(tops[i], tops[i - 1] - MAX_STEP);
            for (int i = count - 2; i >= 0; i--) tops[i] = Math.Max(tops[i], tops[i + 1] - MAX_STEP);
            if (tops[0] - startGround > MAX_CLIMB || tops[count - 1] - endGround > MAX_CLIMB) return "강가가 너무 낮거나 가파름";

            List<Piece> pieces = new List<Piece>(count * 2 + 1);
            for (int i = 0; i < count; i++)
            {
                float t = from + (i + 0.5f) * pitch, top = tops[i] + (i % 2 == 0 ? 0.0f : 0.008f);       // 겹친 자리에서 윗면이 번갈아 보이지 않게 조금 어긋나게 한다
                pieces.Add(Create(KoreaPieces.BridgeDeck, line.GetX(t), line.GetY(t), top, top - KoreaPieces.BridgeDeck.Thickness,
                    line.Yaw + (GetDice(i, 4) < 0.5f ? (float)Math.PI : 0.0f), false));
            }
            for (int i = 0; i <= count; i++)
            {
                float t = from + i * pitch, x = line.GetX(t), y = line.GetY(t);
                float top = Math.Min(tops[Math.Max(0, i - 1)], tops[Math.Min(count - 1, i)]) - KoreaPieces.BridgeDeck.Thickness + 0.05f;
                float ground = GetEdgeGround(line, t, top);
                if (top - ground < 0.12f) continue;                 // 뭍에 얹힌 곳에는 다리가 없다
                if (top - ground > KoreaPieces.BridgeLeg.Thickness - LEG_BURIED) return $"물이 너무 깊음 ({top - ground:F1} m)";
                pieces.Add(Create(KoreaPieces.BridgeLeg, x, y, top, ground - LEG_BURIED, line.Yaw, true));
            }
            plan = new BridgePlan(BridgeKind.Brush, pieces, to - from);
            return null;
        }

        /// <summary>
        /// 나루터. 배를 댈 수 있는 가장 짧은 길이를 찾는다. 그런 곳이 없으면 물이 `LANDING_DEPTH` 보다 깊은 곳까지 놓는다
        /// </summary>
        private bool TryPlanLanding(float x, float y, float dirX, float dirY, out BridgePlan plan, out string problem)
        {
            plan = null;
            if (!TryFindNearBank(x, y, dirX, dirY, out float near))
            {
                problem = "앞에 강이 없음. 강가에 서서 강 쪽을 봐야 한다";
                return false;
            }

            Line line = new Line { X = x, Y = y, DirX = dirX, DirY = dirY };
            float pitch = KoreaPieces.LandingDeck.Width, dockYaw = line.Yaw + (float)Math.PI;
            BridgePlan deepEnough = null;       // 배를 대지는 못하지만 끝이 깊은 것
            problem = "강가가 너무 낮거나 가파름";
            string first = null;
            for (int extra = 0; extra <= BANK_EXTRA && plan == null; extra++)
            {
                float from = near - LANDING_MARGIN - extra * SCAN * 2.0f;
                for (int count = 2; count * pitch <= LANDING_LENGTH; count++)
                {
                    float to = from + count * pitch;
                    if (to < near + pitch) continue;                 // 적어도 한 칸은 물 위에 있다
                    float endX = line.GetX(to), endY = line.GetY(to);
                    if (!IsWater(endX, endY) || !Map.TrySample(endX, endY, _store.ZoneSize, out float level, out _, out _)) break;
                    float? endGround = _height(endX, endY);
                    if (!endGround.HasValue)
                    {
                        problem = "지형을 읽는 중";
                        return false;
                    }

                    string failure = PlanDeck(line, from, count, level + LANDING_RISE, out BridgePlan candidate);
                    if (failure != null)
                    {
                        first = first ?? failure;
                        break;
                    }
                    if (level - endGround.Value >= LANDING_DEPTH) deepEnough = deepEnough ?? candidate;

                    float dockX = line.GetX(to + DOCK_GAP + BoatKind.Ferry.Length * 0.5f), dockY = line.GetY(to + DOCK_GAP + BoatKind.Ferry.Length * 0.5f);
                    if (Boats == null || !Boats.IsDockable(new Boat(BoatKind.Ferry, dockX, dockY, level, dockYaw))) continue;

                    candidate.SetDock(dockX, dockY, dockYaw);
                    plan = candidate;
                    break;
                }
            }

            if (plan == null) plan = deepEnough;
            problem = plan != null ? FindConflict(plan) : first ?? "물이 얕거나 강이 좁아 나루터를 놓을 수 없음";
            if (problem != null) plan = null;
            return problem == null;
        }

        /// <summary>
        /// 널판길 하나를 만든다. 강가가 높으면 뭍에서부터 계단처럼 내려온다
        /// </summary>
        /// <param name="from">뭍 쪽 끝 (줄 위의 거리)</param>
        /// <param name="count">판의 수</param>
        /// <param name="deck">물 위의 윗면 높이</param>
        private string PlanDeck(Line line, float from, int count, float deck, out BridgePlan plan)
        {
            const int PROBES = 5;       // 판 하나에서 땅을 재는 곳의 수

            plan = null;
            float pitch = KoreaPieces.LandingDeck.Width, thickness = KoreaPieces.LandingDeck.Thickness;
            float[] tops = new float[count];
            for (int i = 0; i < count; i++)
            {
                tops[i] = deck;
                for (int k = 0; k < PROBES; k++)
                {
                    float t = from + (i + k / (PROBES - 1.0f)) * pitch;
                    float? ground = _height(line.GetX(t), line.GetY(t));
                    if (!ground.HasValue) return "지형을 읽는 중";
                    tops[i] = Math.Max(tops[i], ground.Value + 0.04f);
                }
            }
            for (int i = 1; i < count; i++) tops[i] = Math.Max(tops[i], tops[i - 1] - MAX_STEP);
            for (int i = count - 2; i >= 0; i--) tops[i] = Math.Max(tops[i], tops[i + 1] - MAX_STEP);
            float startGround = GetEdgeGround(line, from - 0.2f, tops[0]);
            if (tops[0] - startGround > MAX_CLIMB) return "강가가 너무 낮음";
            if (tops[count - 1] - deck > 0.01f) return "끝의 땅이 너무 높음";

            List<Piece> pieces = new List<Piece>(count * 2 + 1);
            for (int i = 0; i < count; i++)
            {
                float t = from + (i + 0.5f) * pitch, top = tops[i] + (i % 2 == 0 ? 0.0f : 0.006f);
                pieces.Add(Create(KoreaPieces.LandingDeck, line.GetX(t), line.GetY(t), top, top - thickness, line.Yaw, false));
            }
            for (int i = 0; i <= count; i++)
            {
                float t = from + i * pitch - (i == count ? 0.12f : 0.0f);      // 끝의 말뚝은 판 안쪽에 둔다
                float top = Math.Min(tops[Math.Max(0, i - 1)], tops[Math.Min(count - 1, i)]) - thickness;
                float ground = GetEdgeGround(line, t, top);
                if (top - ground < 0.05f) continue;                 // 뭍에 얹힌 곳에는 말뚝이 없다
                if (top - ground > KoreaPieces.LandingPile.Thickness - LEG_BURIED) return $"물이 너무 깊음 ({top - ground:F1} m)";
                pieces.Add(Create(KoreaPieces.LandingPile, line.GetX(t), line.GetY(t), top, ground - LEG_BURIED, line.Yaw, true));
            }
            plan = new BridgePlan(BridgeKind.Landing, pieces, count * pitch);
            return null;
        }

        /// <summary>줄 위의 한 자리의 땅. 없으면 otherwise</summary>
        private float GetEdgeGround(Line line, float t, float otherwise) => _height(line.GetX(t), line.GetY(t)) ?? otherwise;

        /// <summary>다리가 집이나 다른 조각에 걸리는가. 걸리지 않으면 null. 저절로 난 바위는 다리를 놓으면 비켜난다</summary>
        private string FindConflict(BridgePlan plan)
        {
            const float OVERLAP = 0.05f;        // 이만큼까지 겹친 것은 닿은 것으로 본다 (m)
            foreach (Piece piece in plan.Pieces)
            {
                Footprint area = Footprint.Of(piece, _store.ZoneSize);
                if (Boats != null && Boats.IsCovered(area.X, area.Y, piece.Depth * 0.5f)) return "배가 있음";
                _store.CollectNear(area.X, area.Y, piece.Radius, piece.Radius, _near);
                for (int i = 0; i < _near.Count; i++)
                    if (!_near[i].IsWild && _near[i].BottomZ < piece.TopZ + 1.8f && _near[i].HighestZ > piece.TopZ - 0.3f && area.IsOverlapping(Footprint.Of(_near[i], _store.ZoneSize), OVERLAP))
                        return _near[i].Kind.Role == PieceRole.Bridge ? "이미 놓은 다리에 걸림" : $"{_near[i].Kind.Name}에 걸림";

                _store.CollectBuildingsNear(area.X, area.Y, piece.Radius, piece.Radius, _buildings);
                for (int i = 0; i < _buildings.Count; i++)
                    if (area.IsOverlapping(Footprint.Of(_buildings[i], _store.ZoneSize), OVERLAP)) return $"{_buildings[i].Blueprint.Name}에 걸림";
            }
            return null;
        }

        private Piece Create(PieceKind kind, float x, float y, float topZ, float bottomZ, float yaw, bool isGrounded)
        {
            int size = _store.ZoneSize, zoneX = (int)Math.Floor(x / size), zoneY = (int)Math.Floor(y / size);
            return new Piece(kind, zoneX, zoneY, x - zoneX * (float)size, y - zoneY * (float)size, topZ, bottomZ, yaw, isGrounded);
        }

        /// <summary>다리와 조각마다 정해진 난수 (0 ~ 1). 겨누는 동안 돌이 뒤바뀌지 않게 서 있는 자리는 쓰지 않는다</summary>
        private static float GetDice(int index, int layer) => RockPlanner.Hash(index, 17, layer, SEED);
    }
}
