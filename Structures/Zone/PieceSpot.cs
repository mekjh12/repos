using System.Collections.Generic;

namespace Structures
{
    /// <summary>
    /// # 자리를 알리는 부재 하나 (PieceSpot)
    /// `PieceKind.HasSpot` 인 부재의 자리. 존의 조각과 건물에서 뽑아낸다 (`Collect`)
    /// 멀리서 부재를 그리지 않아도 그 자리에 무언가를 낼 수 있다 (굴뚝의 연기). 무엇을 낼지는 쓰는 쪽이 `Kind` 를 보고 정한다
    /// > 저장하지 않는다. 부재를 놓거나 지우면 저절로 따라간다
    /// </summary>
    internal struct PieceSpot
    {
        /// <summary>부재의 종류</summary>
        public PieceKind Kind;

        /// <summary>중심 X (존 원점 기준, m)</summary>
        public float LocalX;

        /// <summary>중심 Y (존 원점 기준, m)</summary>
        public float LocalY;

        /// <summary>윗면 높이 (월드, m)</summary>
        public float TopZ;

        /// <summary>자리마다의 난수 (0 ~ 1). 자리로 정하므로 언제나 같다</summary>
        public float Seed;

        /// <summary>마을 만들기가 놓은 것인가. 손으로 놓은 것, 건물의 것과 다르게 다룰 때 쓴다</summary>
        public bool IsGenerated;

        /// <summary>존의 알리는 자리를 모두 뽑는다. (어느 스레드에서나) 없으면 빈 목록.</summary>
        public static List<PieceSpot> Collect(StructureZone zone)
        {
            List<PieceSpot> spots = new List<PieceSpot>();
            for (int i = 0; i < zone.Pieces.Count; i++)
            {
                Piece piece = zone.Pieces[i];
                if (piece.Kind.HasSpot) spots.Add(Create(piece, piece.IsGenerated));
            }

            for (int i = 0; i < zone.Buildings.Count; i++)
            {
                Building building = zone.Buildings[i];
                IReadOnlyList<Piece> pieces = building.Blueprint.Pieces;
                for (int k = 0; k < pieces.Count; k++)
                    if (pieces[k].Kind.HasSpot) spots.Add(Create(building.ToPiece(k), false));
            }
            return spots;
        }

        private static PieceSpot Create(Piece piece, bool isGenerated)
        {
            return new PieceSpot
            {
                Kind = piece.Kind,
                LocalX = piece.LocalX,
                LocalY = piece.LocalY,
                TopZ = piece.TopZ,
                Seed = MakeSeed(piece),
                IsGenerated = isGenerated
            };
        }

        /// <summary>자리로 정하는 난수. 1 cm 단위의 자리를 섞는다.</summary>
        private static float MakeSeed(Piece piece)
        {
            unchecked
            {
                uint hash = (uint)(piece.ZoneX * 73856093) ^ (uint)(piece.ZoneY * 19349663)
                    ^ (uint)((int)(piece.LocalX * 100.0f) * 83492791) ^ (uint)((int)(piece.LocalY * 100.0f) * 49979687);
                hash = (hash ^ (hash >> 15)) * 2246822519u;
                hash = (hash ^ (hash >> 13)) * 3266489917u;
                return ((hash ^ (hash >> 16)) & 0xFFFF) / 65536.0f;
            }
        }
    }
}