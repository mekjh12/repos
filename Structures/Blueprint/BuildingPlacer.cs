using System;
using System.Collections.Generic;

namespace Structures
{
    /// <summary>
    /// # 건물 놓기 (BuildingPlacer)
    /// 도면을 놓을 높이와 기초 깊이를 정하고, 놓아도 되는 자리인지 살핀다
    ///
    /// ## 놓는 규칙
    /// 1. 땅에 닿는 부재마다 다섯 곳의 지형 높이를 읽는다. 한 곳이라도 없으면 놓지 않는다
    /// 2. 부재가 하나도 묻히지 않는 가장 낮은 높이에 집 전체를 수평으로 놓는다
    /// 3. 기초는 가장 낮은 땅 - `PiecePlacer.FOUNDATION_DEPTH` 까지 내려간다
    ///
    /// ## 놓을 수 없는 자리
    /// - 기초가 `MAX_FOUNDATION` 보다 높아지는 비탈
    /// - 놓인 조각이나 다른 건물과 겹치는 자리. 건물은 전체를 감싸는 사각형으로 본다
    ///
    /// > 비탈이 심하면 터를 닦고 놓는다. 닦기 전의 미리보기는 `TryCreateOnLevel` 이 만든다. 땅을 고르는 일은 지형(`ZoneStreamer.ApplyPad`)이 한다
    /// </summary>
    public sealed class BuildingPlacer
    {
        public const float MAX_FOUNDATION = 3.0f;       // 기초의 최대 높이 (m). 가장 낮은 땅에서 집이 앉는 높이까지
        private const float MIN_OVERLAP = 0.01f;        // 이보다 많이 겹쳐야 겹친 것으로 본다. 맞닿기만 한 것은 뺀다 (m)

        private readonly StructureStore _store;                                 // 구조물 저장소
        private readonly PiecePlacer _piecePlacer;                              // 부재 자리의 땅 높이 읽기
        private readonly List<Piece> _near = new List<Piece>(64);               // 둘레의 조각 (재사용)
        private readonly List<Building> _nearBuildings = new List<Building>();  // 둘레의 건물 (재사용)

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        /// <param name="piecePlacer">부재 놓기</param>
        public BuildingPlacer(StructureStore store, PiecePlacer piecePlacer)
        {
            if (store == null) throw new ArgumentNullException(nameof(store));
            if (piecePlacer == null) throw new ArgumentNullException(nameof(piecePlacer));

            _store = store;
            _piecePlacer = piecePlacer;
        }

        /// <summary>
        /// 놓일 건물을 계산한다. 저장하지는 않는다 (미리보기, 또는 `StructureStore.AddBuilding` 으로 저장).
        /// </summary>
        /// <param name="blueprint">도면</param>
        /// <param name="worldX">중심 X (월드)</param>
        /// <param name="worldY">중심 Y (월드)</param>
        /// <param name="yaw">수직축 회전 (라디안)</param>
        /// <param name="building">놓일 건물. 놓으면 안 되는 자리여도 보여 줄 수 있게 채운다. 지형 높이가 없으면 null</param>
        /// <param name="problem">놓을 수 없는 까닭. 놓을 수 있으면 null</param>
        /// <returns>놓을 수 있으면 true</returns>
        public bool TryCreate(Blueprint blueprint, double worldX, double worldY, float yaw, out Building building, out string problem)
        {
            return TryCreate(blueprint, worldX, worldY, yaw, null, out building, out problem);
        }

        /// <summary>
        /// 땅을 groundZ 높이로 고른 뒤에 놓일 건물을 계산한다. 땅은 아직 고르지 않았어도 된다. 저장하지는 않는다.
        /// </summary>
        /// <param name="blueprint">도면</param>
        /// <param name="worldX">중심 X (월드)</param>
        /// <param name="worldY">중심 Y (월드)</param>
        /// <param name="yaw">수직축 회전 (라디안)</param>
        /// <param name="groundZ">고른 땅의 높이 (월드)</param>
        /// <param name="building">놓일 건물. 놓으면 안 되는 자리여도 보여 줄 수 있게 채운다</param>
        /// <param name="problem">놓을 수 없는 까닭. 놓을 수 있으면 null</param>
        /// <returns>놓을 수 있으면 true</returns>
        public bool TryCreateOnLevel(Blueprint blueprint, double worldX, double worldY, float yaw, float groundZ, out Building building, out string problem)
        {
            return TryCreate(blueprint, worldX, worldY, yaw, groundZ, out building, out problem);
        }

        /// <summary>놓일 건물을 계산한다. levelZ 가 있으면 땅이 모두 그 높이인 것으로 본다.</summary>
        private bool TryCreate(Blueprint blueprint, double worldX, double worldY, float yaw, float? levelZ, out Building building, out string problem)
        {
            if (blueprint == null) throw new ArgumentNullException(nameof(blueprint));

            building = null;
            if (!ProbeGround(blueprint, worldX, worldY, yaw, levelZ, out float lowest, out float baseZ))
            {
                problem = "지형 높이가 없음";
                return false;
            }

            int zoneX = _store.ToZone(worldX);
            int zoneY = _store.ToZone(worldY);
            building = new Building(blueprint, zoneX, zoneY,
                (float)(worldX - zoneX * (double)_store.ZoneSize), (float)(worldY - zoneY * (double)_store.ZoneSize),
                baseZ, lowest - PiecePlacer.FOUNDATION_DEPTH, yaw);

            float foundation = baseZ - lowest;
            problem = foundation > MAX_FOUNDATION ? $"비탈이 심함. 기초가 {foundation:F1}m (최대 {MAX_FOUNDATION:F0}m)" : FindOverlap(building);
            return problem == null;
        }

        /// <summary>땅에 닿는 부재의 자리에서 가장 낮은 땅과, 집이 앉을 높이를 구한다. levelZ 가 있으면 땅을 읽지 않고 그 높이로 본다. 지형 높이가 없는 곳이 있으면 false.</summary>
        private bool ProbeGround(Blueprint blueprint, double worldX, double worldY, float yaw, float? levelZ, out float lowest, out float baseZ)
        {
            lowest = float.MaxValue;
            baseZ = float.MinValue;
            double cos = Math.Cos(yaw);
            double sin = Math.Sin(yaw);

            for (int i = 0; i < blueprint.Pieces.Count; i++)
            {
                Piece piece = blueprint.Pieces[i];
                if (!piece.IsGrounded) continue;

                double x = piece.LocalX - Blueprint.ORIGIN;
                double y = piece.LocalY - Blueprint.ORIGIN;
                float low = levelZ ?? 0.0f, high = low;
                if (!levelZ.HasValue && !_piecePlacer.ProbeGround(piece.Kind, worldX + x * cos - y * sin, worldY + x * sin + y * cos, yaw + piece.Yaw,
                    out low, out high)) return false;

                lowest = Math.Min(lowest, low);
                baseZ = Math.Max(baseZ, high + piece.Kind.Rise - piece.TopZ);   // 이 부재가 가장 높은 땅 위에 놓이는 높이
            }
            return lowest != float.MaxValue;
        }

        /// <summary>겹치는 조각이나 건물을 찾는다. 있으면 그 설명, 없으면 null.</summary>
        private string FindOverlap(Building building)
        {
            Footprint area = Footprint.Of(building, _store.ZoneSize);
            area.GetExtent(out float extentX, out float extentY);

            _store.CollectNear(area.X, area.Y, extentX, extentY, _near);
            for (int i = 0; i < _near.Count; i++)
                if (area.IsOverlapping(Footprint.Of(_near[i], _store.ZoneSize), MIN_OVERLAP)) return $"놓인 조각과 겹침 ({_near[i].Kind.Name})";

            _store.CollectBuildingsNear(area.X, area.Y, extentX, extentY, _nearBuildings);
            for (int i = 0; i < _nearBuildings.Count; i++)
                if (area.IsOverlapping(Footprint.Of(_nearBuildings[i], _store.ZoneSize), MIN_OVERLAP)) return "다른 건물과 겹침";

            return null;
        }
    }
}