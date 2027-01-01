using System;
using System.Collections.Generic;

namespace Structures
{
    /// <summary>
    /// # 부재 놓기 (PiecePlacer)
    /// 부재를 놓을 높이와 기초 깊이를 정한다. 땅의 높이와, 자리가 겹치는 기존 조각을 본다
    ///
    /// ## 놓는 규칙
    /// `TryCreate` 가 놓일 자리를 계산하고 (미리보기에도 쓴다), `StructureStore.Add` 가 저장한다
    /// 1. 중앙과 네 모퉁이, 다섯 곳의 지형 높이를 읽는다. 한 곳이라도 없으면 놓지 않는다
    /// 2. 땅에 놓을 때의 윗면 = 가장 높은 값 + 종류의 `Rise`
    /// 3. 자리가 겹치는 기존 조각이 있으면 그 위에 놓는다 (아래 표). 바닥끼리는 맞닿기만 해도 겹친 것으로 본다
    /// 4. 기초가 있으면 가장 낮은 땅 - `FOUNDATION_DEPTH` 까지 내려간다
    ///
    /// | 놓는 것 | 겹친 것 | 윗면 | 살피는 높이 |
    /// |---|---|---|---|
    /// | 기단 | 땅에 닿은 기단 | 그 기단과 같은 높이 (이어 붙이기) | 기준 + `ON_FLOOR_REACH` |
    /// | 기단 | 위층 기단 | 그 기단과 같은 높이 | 기준 + `UPPER_REACH` |
    /// | 기단 | 기둥, 벽 | 그 윗면 + 두께 (위층) | 기준 + `UPPER_REACH` |
    /// | 마루 | 기단 | 기단 윗면 + 마루 높이 | 기준 + `ON_FLOOR_REACH` |
    /// | 마루 | 마루 | 같은 높이 | 기준 + `ON_FLOOR_REACH` |
    /// | 벽, 기둥 | 기단 | 기단 윗면 + 벽 높이 | 기준 + `ON_FLOOR_REACH` |
    /// | 벽, 기둥 | 벽 | 벽 윗면 + 벽 높이 | 기준 + `WALL_ON_WALL_REACH` |
    /// | 위에 쌓는 것 (`PieceKind.IsStacked`) | 공포는 벽과 기둥, 교창은 벽, 위토막은 기둥 | 가장 높은 것의 윗면 + 높이 | 기준 + `STACK_REACH` |
    /// | 난간 | 기단, 마루 | 가장 높은 것의 윗면 + 난간 높이 | 기준 + `ON_FLOOR_REACH` |
    /// | 살림 | 기단, 마루 | 가장 높은 것의 윗면 + 살림 높이 | 기준 + `ON_FLOOR_REACH` |
    /// | 돌계단 | 높은 쪽에 맞닿은 기단 (건물의 것도) | 그 기단과 같은 높이 | 기준 + `STAIR_REACH` |
    /// | 돌계단 | 맞닿은 돌계단 | 아래로, 옆으로, 위로 이어지는 높이 | 기준 + `STAIR_REACH` |
    /// | 지붕 | 기둥, 벽 | 가장 높은 것의 윗면 + 지붕 높이 | 기준 + `ROOF_REACH` |
    /// | 바위 | - | 땅에만 박힌다 (`TryCreateRock`) | - |
    ///
    /// - 벽과 기둥은 마루를 못 본 체한다. 마루를 먼저 깔아도 기둥 높이가 달라지지 않게 하려는 것이다. 난간은 마루 위에 선다
    /// - 지붕은 받치는 것이 없으면 놓을 수 없다
    /// - 기준은 놓는 사람의 발과 그 자리 땅 중 높은 쪽이다. 살피는 높이보다 높은 조각은 없는 것으로 본다
    /// - 두께가 다른 바닥(기단, 월대, 박석)은 옆에 있어도 높이를 맞추지 않고, 겹쳐 놓으면 그 위에 올린다
    /// - 옆 기단에 이을 때는 비탈에 조금 묻히더라도 높이를 맞춘다. 가장 높은 땅이 옆 기단의 윗면까지 올라오면 땅을 따른다
    /// - 땅에 닿은 기단이 여러 높이로 겹치면(쌓아 둔 곳의 옆) 기준에 가장 가까운 높이에 잇는다
    /// - 쌓기(`isStacking`)이면 바닥에 잇지 않고 겹친 바닥 가운데 가장 높은 것 위에 두께만큼 올린다. 맞닿기만 한 바닥에는 쌓지 않는다
    /// - 기단은 땅에 깔 수도, 위층으로 얹을 수도 있으면 겨눈 높이(기준 + `aimHeight`)에 가까운 쪽을 쓴다
    /// > 옆 조각에 자리와 방향을 맞추는 일은 `PieceSnapper` 가 한다
    ///
    /// ## 놓으면 안 되는 자리 (`FindConflict`)
    /// - 역할이 같은 조각과 높이가 겹치고, 자리가 절반 넘게 겹친다. 벽, 난간, 지붕은 나란할 때만 본다 (직각으로 만나는 것은 괜찮다)
    /// - 건물의 부재와 자리가 겹친다. 건물을 고치려면 먼저 풀어야 한다. 돌계단은 기단의 변에 선 기둥이나 벽과 겹쳐도 된다
    ///
    /// ---
    /// > 지형 데이터는 바꾸지 않는다
    /// ! 높이 함수는 정밀한 존 높이여야 한다 (`TerrainStreamingManager2.SampleZoneHeight`). `SampleHeight` 는 존이 없으면 32 m 간격 높이를 돌려준다
    /// ! 다섯 곳만 보므로 2 m 보다 큰 조각은 사이의 굴곡을 놓칠 수 있다
    /// </summary>
    public sealed class PiecePlacer
    {
        public const float FOUNDATION_DEPTH = 0.1f;      // 기초가 가장 낮은 땅보다 더 내려가는 깊이 (m)
        private const float UPPER_REACH = 2.9f;          // 천장을 얹을 때 살피는 높이: 벽 한 층과 그 위의 천장까지 (m)
        private const float ON_FLOOR_REACH = 2.0f;       // 바닥 위에 세우거나 바닥에 이을 때 살피는 높이. 천장보다 낮아야 한다 (m)
        private const float ROOF_REACH = 3.5f;           // 지붕을 얹을 때 기둥과 벽을 살피는 높이 (m)
        private const float STAIR_REACH = 4.0f;          // 돌계단이 닿을 기단을 살피는 높이. 비탈에 놓은 집의 기초(3 m)보다 높아야 한다 (m)
        private const float WALL_ON_WALL_REACH = 0.4f;   // 벽을 놓을 때 벽을 살피는 높이. 발밑의 벽 위에만 쌓는다 (m)
        private const float STACK_REACH = 9.0f;          // 위에 쌓는 부재(`PieceKind.IsStacked`)가 벽과 기둥의 꼭대기를 살피는 높이 (m)
        private const float SAME_LEVEL_RANGE = 1.0f;     // 이 안의 높이 차이는 같은 층으로 본다 (m)
        private const float MIN_OVERLAP = 0.01f;         // 이보다 많이 겹쳐야 겹친 것으로 본다. 맞닿기만 한 것은 뺀다 (m)
        private const float FLOOR_JOIN_GAP = 0.02f;      // 바닥끼리는 이만큼 떨어져 있어도 이어진 것으로 본다 (m)
        private const float JOIN_CLEARANCE = 0.03f;      // 옆 기단에 맞출 때 가장 높은 땅보다 이만큼은 높아야 한다 (m)
        private const float PARALLEL_COS = 0.966f;       // 방향 차이의 코사인이 이보다 크면 나란한 것으로 본다 (15도)
        private const float EDGE_RANGE = 0.05f;          // 벽과 기둥의 중심이 기단의 변에서 이만큼 벗어나도 기단 위로 본다 (m)

        private readonly StructureStore _store;                         // 구조물 저장소
        private readonly Func<float, float, float?> _heightQuery;       // 월드 (x, y) 의 지형 높이 (없으면 null)
        private readonly List<Piece> _near = new List<Piece>(32);       // 놓을 자리 둘레의 조각 (재사용)
        private readonly List<Building> _nearBuildings = new List<Building>();  // 놓을 자리 둘레의 건물 (재사용)
        private readonly List<float> _upperTops = new List<float>(16);  // 바닥을 얹을 수 있는 위층 높이 (재사용)

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        /// <param name="heightQuery">월드 (x, y) 의 지형 높이. 없으면 null 을 돌려준다</param>
        public PiecePlacer(StructureStore store, Func<float, float, float?> heightQuery)
        {
            if (store == null) throw new ArgumentNullException(nameof(store));
            if (heightQuery == null) throw new ArgumentNullException(nameof(heightQuery));

            _store = store;
            _heightQuery = heightQuery;
        }

        /// <summary>
        /// 놓일 조각을 계산한다. 저장하지는 않는다 (미리보기, 또는 `StructureStore.Add` 로 저장).
        /// </summary>
        /// <param name="kind">종류</param>
        /// <param name="worldX">중심 X (월드)</param>
        /// <param name="worldY">중심 Y (월드)</param>
        /// <param name="yaw">수직축 회전 (라디안)</param>
        /// <param name="footZ">놓는 사람의 발 높이. 어느 층에 놓을지 정하는 데 쓴다</param>
        /// <param name="aimHeight">겨눈 높이 (발 기준, m). 바닥을 지금 층에 깔지 천장으로 얹을지 정한다. 0 이면 지금 층</param>
        /// <param name="isStacking">겹친 바닥과 같은 높이로 잇지 않고 그 위에 쌓는가 (바닥에만 쓴다)</param>
        /// <param name="piece">놓일 조각. 놓을 수 없으면 null</param>
        /// <returns>놓을 수 있으면 true. 다섯 곳 중 지형 높이가 없는 곳이 있거나, 지붕이나 공포를 받칠 것이 없으면 false</returns>
        public bool TryCreate(PieceKind kind, double worldX, double worldY, float yaw, float footZ, float aimHeight, bool isStacking,
            out Piece piece)
        {
            if (kind == null) throw new ArgumentNullException(nameof(kind));

            piece = null;
            if (!ProbeGround(kind, worldX, worldY, yaw, out float lowest, out float highest)) return false;

            float topZ = highest + kind.Rise;
            bool isGrounded = true;
            float referenceZ = Math.Max(footZ, highest);

            new Footprint(worldX, worldY, kind.Width, kind.Depth, yaw).GetExtent(out float extentX, out float extentY);
            _store.CollectNear(worldX, worldY, extentX + FLOOR_JOIN_GAP, extentY + FLOOR_JOIN_GAP, _near);
            switch (kind.Role)
            {
                case PieceRole.Floor:
                    LayFloor(kind, worldX, worldY, yaw, referenceZ, referenceZ + aimHeight, isStacking, ref topZ, ref isGrounded);
                    break;
                case PieceRole.Deck:
                    LayDeck(kind, worldX, worldY, yaw, referenceZ, isStacking, ref topZ, ref isGrounded);
                    break;
                case PieceRole.Roof:
                    if (!TryRaiseRoof(kind, worldX, worldY, yaw, referenceZ, out topZ)) return false;
                    isGrounded = false;
                    break;
                case PieceRole.Stair:
                    _store.AppendBuildingFloors(worldX, worldY, extentX + FLOOR_JOIN_GAP, extentY + FLOOR_JOIN_GAP, _near);
                    LeadStairs(kind, worldX, worldY, yaw, referenceZ, ref topZ);
                    break;
                default:
                    StandWall(kind, worldX, worldY, yaw, referenceZ, ref topZ, ref isGrounded);
                    if (kind.IsCap && isGrounded) return false;     // 공포는 기둥이나 벽 위에만 얹힌다
                    break;
            }

            float bottomZ = topZ - kind.Thickness;
            if (isGrounded) bottomZ = Math.Min(bottomZ, lowest - FOUNDATION_DEPTH);

            int zoneX = _store.ToZone(worldX);
            int zoneY = _store.ToZone(worldY);
            piece = new Piece(kind, zoneX, zoneY,
                (float)(worldX - zoneX * (double)_store.ZoneSize), (float)(worldY - zoneY * (double)_store.ZoneSize), topZ, bottomZ, yaw, isGrounded);
            return true;
        }

        /// <summary>
        /// 놓일 바위를 계산한다. 저장하지는 않는다. 바위는 땅에만 박히고, 다른 조각 위에는 얹히지 않는다.
        /// </summary>
        /// <param name="kind">바위 종류</param>
        /// <param name="worldX">중심 X (월드)</param>
        /// <param name="worldY">중심 Y (월드)</param>
        /// <param name="yaw">수직축 회전 (라디안)</param>
        /// <param name="scalePercent">크기 (%)</param>
        /// <param name="rock">놓일 바위. 놓을 수 없으면 null</param>
        /// <returns>놓을 수 있으면 true. 지형 높이가 없거나 땅이 너무 가파르면 false</returns>
        public bool TryCreateRock(PieceKind kind, double worldX, double worldY, float yaw, int scalePercent, out Piece rock)
        {
            if (kind == null) throw new ArgumentNullException(nameof(kind));

            scalePercent = Math.Max(PieceKind.ROCK_SCALE_MIN, Math.Min(PieceKind.ROCK_SCALE_MAX, scalePercent));
            rock = null;
            if (!RockPlanner.TryFindTop(kind, scalePercent, worldX, worldY, yaw, _heightQuery, out float topZ, out float tiltX, out float tiltY)) return false;

            int zoneX = _store.ToZone(worldX), zoneY = _store.ToZone(worldY);
            rock = new Piece(kind, zoneX, zoneY, (float)(worldX - zoneX * (double)_store.ZoneSize), (float)(worldY - zoneY * (double)_store.ZoneSize),
                topZ, topZ - kind.Thickness * scalePercent * 0.01f, yaw, true, scalePercent, tiltX, tiltY);
            return true;
        }

        /// <summary>
        /// 놓으면 안 되는 자리인지 살핀다. `TryCreate` 나 `PieceSnapper` 가 만든 조각을 저장하기 전에 부른다.
        /// </summary>
        /// <param name="piece">놓을 조각</param>
        /// <returns>놓을 수 없는 까닭. 놓을 수 있으면 null</returns>
        public string FindConflict(Piece piece)
        {
            if (piece == null) throw new ArgumentNullException(nameof(piece));

            Footprint area = Footprint.Of(piece, _store.ZoneSize);
            area.GetExtent(out float extentX, out float extentY);

            _store.CollectNear(area.X, area.Y, extentX, extentY, _near);
            for (int i = 0; i < _near.Count; i++)
                if (IsSameSpot(piece, area, _near[i])) return $"같은 자리에 이미 있음 ({_near[i].Kind.Name})";

            _store.CollectBuildingsNear(area.X, area.Y, extentX, extentY, _nearBuildings);
            for (int i = 0; i < _nearBuildings.Count; i++)
                if (IsInBuilding(piece, _nearBuildings[i])) return $"건물과 겹침 ({_nearBuildings[i].Blueprint.Name}). 고치려면 먼저 풀어야 한다";

            return null;
        }

        /// <summary>중앙과 네 모퉁이의 지형 높이를 읽어 가장 낮은 값과 높은 값을 구한다. 높이가 없는 곳이 있으면 false.</summary>
        internal bool ProbeGround(PieceKind kind, double worldX, double worldY, float yaw, out float lowest, out float highest)
        {
            lowest = float.MaxValue;
            highest = float.MinValue;

            float cos = (float)Math.Cos(yaw);
            float sin = (float)Math.Sin(yaw);

            for (int i = 0; i < 5; i++)
            {
                // 0 은 중앙, 1~4 는 네 모퉁이
                float x = i == 0 ? 0.0f : ((i & 1) == 0 ? -0.5f : 0.5f) * kind.Width;
                float y = i == 0 ? 0.0f : (i <= 2 ? -0.5f : 0.5f) * kind.Depth;

                float? height = _heightQuery((float)(worldX + x * cos - y * sin), (float)(worldY + x * sin + y * cos));
                if (!height.HasValue) return false;

                lowest = Math.Min(lowest, height.Value);
                highest = Math.Max(highest, height.Value);
            }
            return true;
        }

        /// <summary>
        /// 돌계단의 윗면을 정한다. 높은 쪽(+y)에 맞닿은 기단이나 돌계단, 옆의 돌계단, 낮은 쪽의 돌계단 순으로 맞춘다.
        /// 맞닿은 것이 없으면 높은 쪽의 땅에서 내려온다.
        /// </summary>
        private void LeadStairs(PieceKind kind, double worldX, double worldY, float yaw, float referenceZ, ref float topZ)
        {
            const float LOOK_OUT = 0.1f;        // 변에서 이만큼 밖에 있는 것을 맞닿은 것으로 본다 (m)
            float halfX = kind.Width * 0.5f + LOOK_OUT;
            float halfY = kind.Depth * 0.5f + LOOK_OUT;
            float flight = kind.StepCount * kind.StairRise;
            float reach = Math.Max(STAIR_REACH, kind.Rise + STAIR_REACH * 0.5f);      // 높은 육축에 대는 긴 계단

            float? back = _heightQuery((float)(worldX - Math.Sin(yaw) * halfY), (float)(worldY + Math.Cos(yaw) * halfY));
            if (back.HasValue) topZ = back.Value + kind.StairRise;

            if (TryFindTop(worldX, worldY, yaw, 0.0f, halfY, PieceRole.Floor, referenceZ + reach, out float found)) topZ = found;
            else if (TryFindTop(worldX, worldY, yaw, 0.0f, halfY, PieceRole.Stair, referenceZ + reach + flight, out found)) topZ = found - flight;
            else if (TryFindTop(worldX, worldY, yaw, halfX, 0.0f, PieceRole.Stair, referenceZ + reach, out found)) topZ = found;
            else if (TryFindTop(worldX, worldY, yaw, -halfX, 0.0f, PieceRole.Stair, referenceZ + reach, out found)) topZ = found;
            else if (TryFindTop(worldX, worldY, yaw, 0.0f, -halfY, PieceRole.Stair, referenceZ + reach, out found)) topZ = found + flight;
        }

        /// <summary>놓을 자리에서 (x, y) 만큼 떨어진 점을 덮는, 이 역할의 조각 가운데 가장 높은 윗면. 없으면 false.</summary>
        private bool TryFindTop(double worldX, double worldY, float yaw, float x, float y, PieceRole role, float maxTopZ, out float topZ)
        {
            float pointX = (float)(worldX + x * Math.Cos(yaw) - y * Math.Sin(yaw));
            float pointY = (float)(worldY + x * Math.Sin(yaw) + y * Math.Cos(yaw));
            topZ = float.MinValue;
            for (int i = 0; i < _near.Count; i++)
            {
                Piece other = _near[i];
                if (other.Kind.Role != role || other.TopZ > maxTopZ || other.TopZ <= topZ) continue;
                if (role == PieceRole.Floor && !other.IsGrounded) continue;     // 위층 바닥에는 대지 않는다

                _store.ToPieceSpace(other, pointX, pointY, out float localX, out float localY);
                if (Math.Abs(localX) <= other.Kind.Width * 0.5f && Math.Abs(localY) <= other.Kind.Depth * 0.5f) topZ = other.TopZ;
            }
            return topZ != float.MinValue;
        }

        /// <summary>벽, 기둥, 난간, 살림의 윗면을 정한다. 겹치는 기단이나 발밑의 벽 위에 세울 때 더 높아지면 그 높이를 쓴다. 난간과 살림은 기단과 마루만 본다.</summary>
        /// <param name="referenceZ">살피는 높이의 기준 (발과 땅 중 높은 쪽)</param>
        private void StandWall(PieceKind kind, double worldX, double worldY, float yaw, float referenceZ,
            ref float topZ, ref bool isGrounded)
        {
            for (int i = 0; i < _near.Count; i++)
            {
                Piece other = _near[i];
                PieceRole on = other.Kind.Role;
                bool isOnDeck = kind.Role == PieceRole.Rail || kind.Role == PieceRole.Prop;
                bool isPlate = on == PieceRole.Floor || (on == PieceRole.Deck && isOnDeck);
                bool isWall = (on == PieceRole.Wall || on == PieceRole.Post) && !isOnDeck;
                if (!isPlate && !isWall) continue;

                if (isWall && other.Kind.IsCap) continue;      // 공포 위에는 지붕만 얹는다
                if (isWall && kind.IsStacked && !kind.IsCap && on != kind.Role) continue;  // 교창은 벽 위에, 기둥 위토막은 기둥 위에만
                if (kind.IsCap && isPlate) continue;

                float reach = isPlate ? ON_FLOOR_REACH : kind.IsStacked ? STACK_REACH : WALL_ON_WALL_REACH;

                if (other.TopZ > referenceZ + reach || other.TopZ + kind.Rise <= topZ) continue;
                if (!IsOverlapping(kind, worldX, worldY, yaw, other, MIN_OVERLAP)) continue;

                topZ = other.TopZ + kind.Rise;

                // 중심이 받치는 조각 위에 있으면 기초가 필요 없다. 끝만 걸쳤으면 나머지가 뜨지 않게 땅까지 채운다
                _store.ToPieceSpace(other, (float)worldX, (float)worldY, out float x, out float y);
                bool isCentered = Math.Abs(x) <= other.Kind.Width * 0.5f + EDGE_RANGE && Math.Abs(y) <= other.Kind.Depth * 0.5f + EDGE_RANGE;
                isGrounded = !isCentered && other.IsGrounded && !(kind.IsStacked && isWall);    // 위에 쌓은 것은 끝만 걸쳐도 땅까지 채우지 않는다
            }
        }

        /// <summary>
        /// 마루의 윗면을 정한다. 겹치는 기단 위에 올리고, 겹치거나 맞닿은 마루와는 높이를 맞춘다 (쌓기이면 그 위에 올린다).
        /// </summary>
        private void LayDeck(PieceKind kind, double worldX, double worldY, float yaw, float referenceZ, bool isStacking,
            ref float topZ, ref bool isGrounded)
        {
            for (int i = 0; i < _near.Count; i++)
            {
                Piece other = _near[i];
                bool isDeck = other.Kind.Role == PieceRole.Deck;
                if (!isDeck && other.Kind.Role != PieceRole.Floor) continue;
                if (other.TopZ > referenceZ + ON_FLOOR_REACH) continue;
                if (!IsOverlapping(kind, worldX, worldY, yaw, other, isDeck && !isStacking ? -FLOOR_JOIN_GAP : MIN_OVERLAP)) continue;

                float candidate = isDeck && !isStacking ? other.TopZ : other.TopZ + kind.Rise;
                if (candidate <= topZ) continue;

                topZ = candidate;
                isGrounded = isDeck && other.IsGrounded;   // 기단 위의 마루는 기단이 받친다
            }
        }

        /// <summary>지붕의 윗면을 정한다. 겹치는 기둥과 벽 가운데 가장 높은 것 위에 얹는다. 받치는 것이 없으면 false.</summary>
        private bool TryRaiseRoof(PieceKind kind, double worldX, double worldY, float yaw, float referenceZ, out float topZ)
        {
            topZ = float.MinValue;

            for (int i = 0; i < _near.Count; i++)
            {
                Piece other = _near[i];
                if (!other.Kind.IsCarrier || other.TopZ > referenceZ + ROOF_REACH) continue;
                if (other.TopZ + kind.Rise <= topZ) continue;
                if (!IsOverlapping(kind, worldX, worldY, yaw, other, MIN_OVERLAP)) continue;

                topZ = other.TopZ + kind.Rise;
            }
            return topZ != float.MinValue;
        }

        /// <summary>
        /// 기단의 윗면을 정한다.
        /// 1. 아래층 높이: 땅과, 겹치는 땅바닥의 높이 중 높은 것. 땅바닥이 여럿이면 이을 때는 기준에 가장 가까운 것, 쌓을 때는 가장 높은 것
        /// 2. 위층 높이: 겹치는 벽의 꼭대기와 천장 중 겨눈 높이에 가장 가까운 것 (`SAME_LEVEL_RANGE` 안에 더 높은 것이 있으면 그것)
        /// 3. 둘 중 겨눈 높이에 가까운 쪽
        /// </summary>
        /// <param name="referenceZ">살피는 높이의 기준 (발과 땅 중 높은 쪽)</param>
        /// <param name="aimZ">겨눈 높이 (월드)</param>
        /// <param name="isStacking">겹친 바닥 위에 두께만큼 올리는가</param>
        private void LayFloor(PieceKind kind, double worldX, double worldY, float yaw, float referenceZ, float aimZ, bool isStacking,
            ref float topZ, ref bool isGrounded)
        {
            _upperTops.Clear();
            float joinedTopZ = float.MinValue;                  // 잇거나 쌓을 땅바닥에 맞춘 윗면 (MinValue = 없음)
            float raise = isStacking ? kind.Thickness : 0.0f;   // 겹친 바닥의 윗면에 더하는 높이
            float floorOverlap = isStacking ? MIN_OVERLAP : -FLOOR_JOIN_GAP;
            float coveredTopZ = float.MinValue;                 // 두께가 다른 바닥(월대 위의 기단)에 올린 윗면

            for (int i = 0; i < _near.Count; i++)
            {
                Piece other = _near[i];
                bool isFloor = other.Kind.Role == PieceRole.Floor;
                bool isGroundFloor = isFloor && other.IsGrounded;
                if (!isFloor && !other.Kind.IsCarrier) continue;   // 마루, 담장, 지붕 위에는 얹지 않는다

                // 두께가 다른 바닥은 옆에 잇지 않는다. 겹쳐 놓으면 그 위에 올린다
                bool isOtherStep = isFloor && other.Kind.Thickness != kind.Thickness;
                float joinReach = kind.Rise > UPPER_REACH ? kind.Rise + ON_FLOOR_REACH : ON_FLOOR_REACH;    // 키보다 높은 육축은 발밑에서도 옆의 것과 높이를 맞춘다
                if (other.TopZ > referenceZ + (isGroundFloor && !isStacking && !isOtherStep ? joinReach : UPPER_REACH)) continue;
                if (!IsOverlapping(kind, worldX, worldY, yaw, other, isOtherStep ? MIN_OVERLAP : isFloor ? floorOverlap : MIN_OVERLAP)) continue;

                if (isOtherStep && isGroundFloor)
                {
                    coveredTopZ = Math.Max(coveredTopZ, other.TopZ + kind.Thickness);
                    continue;
                }

                float candidate = other.TopZ + (isFloor ? raise : kind.Thickness);
                if (!isGroundFloor)
                {
                    _upperTops.Add(candidate);
                }
                else if (isStacking ? candidate > joinedTopZ : Math.Abs(candidate - referenceZ) < Math.Abs(joinedTopZ - referenceZ))
                {
                    joinedTopZ = candidate;
                }
            }
            // 땅이 뚫고 나오지 않는 한 옆 기단에 맞춘다 (조금 묻혀도 된다). 땅이 더 높으면 땅을 따른다
            if (joinedTopZ >= topZ - kind.Rise + JOIN_CLEARANCE) topZ = joinedTopZ;
            if (coveredTopZ > topZ) topZ = coveredTopZ;

            float nearest = float.MaxValue;
            for (int i = 0; i < _upperTops.Count; i++)
            {
                if (_upperTops[i] <= topZ) continue;   // 아래층보다 낮은 것은 위층이 아니다
                if (Math.Abs(_upperTops[i] - aimZ) < Math.Abs(nearest - aimZ)) nearest = _upperTops[i];
            }
            if (nearest == float.MaxValue || Math.Abs(topZ - aimZ) <= Math.Abs(nearest - aimZ)) return;

            topZ = nearest;
            for (int i = 0; i < _upperTops.Count; i++)
            {
                if (_upperTops[i] <= nearest + SAME_LEVEL_RANGE) topZ = Math.Max(topZ, _upperTops[i]);
            }
            isGrounded = false;   // 천장이므로 방 안을 기초로 채우지 않는다
        }

        /// <summary>같은 역할의 조각이 거의 같은 자리에 있는가 (`FindConflict` 의 첫째 규칙)</summary>
        private bool IsSameSpot(Piece piece, Footprint area, Piece other)
        {
            PieceRole role = piece.Kind.Role;
            if (other.Kind.Role != role) return false;
            if (role == PieceRole.Rock) return IsSameRock(piece, other);

            // 기초는 빼고 몸체끼리만 견준다. 쌓은 기단은 높이가 맞닿기만 하므로 괜찮다
            if (piece.TopZ - piece.Kind.Thickness > other.TopZ - MIN_OVERLAP || other.TopZ - other.Kind.Thickness > piece.TopZ - MIN_OVERLAP) return false;
            bool isSquare = piece.Kind.Width == piece.Kind.Depth && other.Kind.Width == other.Kind.Depth;
            if (!isSquare && Math.Abs(Math.Cos(piece.Yaw - other.Yaw)) < PARALLEL_COS) return false;

            Footprint otherArea = Footprint.Of(other, _store.ZoneSize);
            return area.IsOverlappingHalf(otherArea) && otherArea.IsOverlappingHalf(area);
        }

        /// <summary>두 바위의 가운데가 거의 같은 자리인가. 바위끼리는 겹쳐도 되지만 한 자리에 두 번 놓지는 않는다</summary>
        private bool IsSameRock(Piece rock, Piece other)
        {
            const float MIN_DISTANCE = 0.25f;      // 작은 바위의 반지름에 대한 비율
            _store.ToPieceSpace(other, rock.ZoneX * _store.ZoneSize + rock.LocalX, rock.ZoneY * _store.ZoneSize + rock.LocalY, out float x, out float y);
            float limit = Math.Min(rock.Radius, other.Radius) * MIN_DISTANCE;
            return x * x + y * y < limit * limit;
        }

        /// <summary>건물의 부재 가운데 자리가 겹치는 것이 있는가. 도면 좌표로 옮겨 견준다.</summary>
        private bool IsInBuilding(Piece piece, Building building)
        {
            float x = (piece.ZoneX - building.ZoneX) * _store.ZoneSize + piece.LocalX - building.LocalX;
            float y = (piece.ZoneY - building.ZoneY) * _store.ZoneSize + piece.LocalY - building.LocalY;
            building.RotateToBlueprint(ref x, ref y);
            Footprint area = new Footprint(x + Blueprint.ORIGIN, y + Blueprint.ORIGIN, piece.Width, piece.Depth, piece.Yaw - building.Yaw);

            // 돌계단은 기단의 윗면보다 낮다. 기단의 변에 선 기둥과 벽은 자리가 겹쳐도 위에 있으므로 뺀다
            bool isStair = piece.Kind.Role == PieceRole.Stair;
            IReadOnlyList<Piece> pieces = building.Blueprint.Pieces;
            for (int i = 0; i < pieces.Count; i++)
            {
                if (isStair && (pieces[i].Kind.Role == PieceRole.Post || pieces[i].Kind.Role == PieceRole.Wall)) continue;
                if (area.IsOverlapping(Footprint.Of(pieces[i], Blueprint.SPACE_SIZE), MIN_OVERLAP)) return true;
            }
            return false;
        }

        /// <summary>놓을 자리와 기존 조각의 사각형이 겹치는가</summary>
        /// <param name="minOverlap">이보다 많이 겹쳐야 true (m). 음수이면 그만큼 떨어져 있어도 true</param>
        private bool IsOverlapping(PieceKind kind, double worldX, double worldY, float yaw, Piece other, float minOverlap)
        {
            return new Footprint(worldX, worldY, kind.Width, kind.Depth, yaw).IsOverlapping(Footprint.Of(other, _store.ZoneSize), minOverlap);
        }
    }
}