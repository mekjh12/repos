using System.Collections.Generic;
using Structures;

namespace KoreaVillage
{
    /// <summary>다리의 종류</summary>
    public enum BridgeKind
    {
        Stones,     // 징검다리. 얕은 물에 돌을 띄엄띄엄 놓는다
        Brush       // 섶다리. 나무 다리를 박고 통나무와 솔가지, 흙을 얹는다
    }

    /// <summary>
    /// # 놓을 다리 하나 (BridgePlan)
    /// `BridgePlanner` 가 정한 조각들과 양 끝. 조각은 아직 저장소에 넣지 않은 것이다
    /// </summary>
    public sealed class BridgePlan
    {
        /// <summary>종류</summary>
        public BridgeKind Kind { get; }

        /// <summary>조각들. 이쪽 끝부터 차례대로이고, 섶다리는 상판이 앞, 다리가 뒤이다</summary>
        public IReadOnlyList<Piece> Pieces { get; }

        /// <summary>양 끝 사이의 거리 (m)</summary>
        public float Length { get; }

        /// <summary>
        /// 생성자
        /// </summary>
        public BridgePlan(BridgeKind kind, IReadOnlyList<Piece> pieces, float length)
        {
            Kind = kind;
            Pieces = pieces;
            Length = length;
        }

        /// <summary>종류의 이름</summary>
        public static string GetName(BridgeKind kind) => kind == BridgeKind.Stones ? "징검다리" : "섶다리";
    }
}
