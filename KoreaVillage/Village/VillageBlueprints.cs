using System;
using System.Collections.Generic;
using Structures;

namespace KoreaVillage
{
    /// <summary>마을에서 도면이 맡는 일</summary>
    internal enum HouseRole
    {
        None,           // 마을에 쓰지 않는다 (지붕이 없음)
        Manor,          // 대청이 있는 기와집 (안채, 사랑채, 본채)
        RowHouse,       // 대청이 없는 작은 기와집 (행랑채)
        Storehouse,     // 기와 곳간
        Shrine,         // 단 위에 앉은 기와집 (사당)
        Pavilion,       // 방이 없이 마루만 있는 집 (정자, 누각)
        Cottage,        // 초가 살림집
        Inn,            // 마루가 넓은 초가 (주막)
        Barn            // 방이 없는 초가 (헛간, 외양간)
    }

    /// <summary>
    /// # 마을에 쓰는 도면 (VillageBlueprints)
    /// 도면을 부재만 보고 맡을 일로 나눈다. 그래서 사용자가 지어 저장한 집도 저절로 마을에 나온다
    ///
    /// ## 나누는 방법
    /// 1. 지붕이 없으면 쓰지 않는다
    /// 2. 방으로 드는 문이 없으면: 마루가 있으면 정자, 초가이면 헛간
    /// 3. 초가: 마루가 있으면 주막, 없으면 살림집
    /// 4. 기와집: 마루가 있으면 안채나 사랑채, 바닥이 여러 층이면 사당, 작으면 곳간, 나머지는 행랑채
    /// </summary>
    internal sealed class VillageBlueprints
    {
        private const float STOREHOUSE_AREA = 30.0f;    // 이보다 좁은 기와집은 곳간으로 본다 (m2)

        private readonly Dictionary<HouseRole, List<Blueprint>> _byRole = new Dictionary<HouseRole, List<Blueprint>>();    // 맡은 일마다의 도면

        /// <summary>살림집이 하나라도 있는가</summary>
        public bool HasHouse => Has(HouseRole.Manor) || Has(HouseRole.RowHouse) || Has(HouseRole.Cottage);

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="blueprints">도면 목록</param>
        public VillageBlueprints(IReadOnlyList<Blueprint> blueprints)
        {
            for (int i = 0; i < blueprints.Count; i++)
            {
                HouseRole role = Classify(blueprints[i]);
                if (!_byRole.TryGetValue(role, out List<Blueprint> list)) _byRole.Add(role, list = new List<Blueprint>());
                list.Add(blueprints[i]);
            }
        }

        public bool Has(HouseRole role)
        {
            return _byRole.ContainsKey(role);
        }

        /// <summary>도면 하나를 고른다. 작은 집을 조금 더 자주 고른다. 없으면 null.</summary>
        /// <param name="maxWidth">가로가 이보다 넓은 것은 뺀다 (m)</param>
        public Blueprint Pick(HouseRole role, Random random, float maxWidth = float.MaxValue)
        {
            if (!_byRole.TryGetValue(role, out List<Blueprint> list)) return null;

            double total = 0.0;
            for (int i = 0; i < list.Count; i++) if (list[i].Width <= maxWidth) total += GetWeight(list[i]);

            double value = random.NextDouble() * total;
            Blueprint picked = null;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Width > maxWidth) continue;
                picked = list[i];
                value -= GetWeight(picked);
                if (value < 0.0) break;
            }
            return picked;
        }

        internal static HouseRole Classify(Blueprint blueprint)
        {
            int roofs = 0, decks = 0, doors = 0;
            bool isThatched = false;
            float lowest = float.MaxValue, highest = float.MinValue;       // 기단 윗면의 범위
            for (int i = 0; i < blueprint.Pieces.Count; i++)
            {
                Piece piece = blueprint.Pieces[i];
                if (KoreaPieces.IsPalace(piece.Kind)) return HouseRole.None;    // 궁의 부재가 든 도면은 마을에 쓰지 않는다
                bool isRoomDoor = piece.Kind == KoreaPieces.PaperDoor || piece.Kind == KoreaPieces.MudDoor;
                if (isRoomDoor && !HasWall(blueprint, piece, piece.LocalX, piece.LocalY)) doors++;
                if (piece.Kind.Role == PieceRole.Deck) decks++;
                if (piece.Kind.Role == PieceRole.Roof)
                {
                    roofs++;
                    isThatched |= piece.Kind.IsThatched;
                }
                if (piece.Kind.Role == PieceRole.Floor)
                {
                    lowest = Math.Min(lowest, piece.TopZ);
                    highest = Math.Max(highest, piece.TopZ);
                }
            }
            if (roofs == 0) return HouseRole.None;
            if (doors == 0) return decks > 0 ? HouseRole.Pavilion : isThatched ? HouseRole.Barn : HouseRole.Storehouse;
            if (isThatched) return decks > 0 ? HouseRole.Inn : HouseRole.Cottage;
            if (decks > 0) return HouseRole.Manor;
            if (highest - lowest > 0.1f) return HouseRole.Shrine;
            return blueprint.Width * blueprint.Depth < STOREHOUSE_AREA ? HouseRole.Storehouse : HouseRole.RowHouse;
        }

        /// <summary>도면의 (x, y) 에 door 가 아닌 벽이나 난간이 있어 지나갈 수 없는가</summary>
        internal static bool HasWall(Blueprint blueprint, Piece door, float x, float y)
        {
            const float BODY = 0.6f;        // 지나가는 사람의 폭 (m)
            const float MIN_OVERLAP = 0.01f;
            Footprint body = new Footprint(x, y, BODY, BODY, 0.0f);
            for (int i = 0; i < blueprint.Pieces.Count; i++)
            {
                Piece piece = blueprint.Pieces[i];
                if (piece == door || (piece.Kind.Role != PieceRole.Wall && piece.Kind.Role != PieceRole.Rail)) continue;
                if (body.IsOverlapping(Footprint.Of(piece, Blueprint.SPACE_SIZE), MIN_OVERLAP)) return true;
            }
            return false;
        }

        private static double GetWeight(Blueprint blueprint)
        {
            return 1.0 / (blueprint.Width + blueprint.Depth);
        }
    }
}