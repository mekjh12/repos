using System;
using System.Collections.Generic;

namespace Structures
{
    /// <summary>
    /// # 도면 (Blueprint)
    /// 부재를 모아 만든 건물 한 채의 모양. 같은 도면으로 놓은 건물(`Building`)이 모두 이 하나를 함께 쓴다
    ///
    /// ## 좌표
    /// 부재를 한 변 `SPACE_SIZE` 인 존 하나(0, 0)에 담는다. 놓인 조각과 형식이 같아 충돌과 겨누기 코드를 그대로 쓴다
    /// - 도면의 원점은 존의 가운데(`ORIGIN`, `ORIGIN`)이고, 모든 부재를 감싸는 사각형의 중심이다
    /// - 높이 0 은 집이 앉는 땅이다. 기단 윗면은 0.3 이 된다
    /// - 땅에 닿는 부재(`IsGrounded`)의 `BottomZ` 는 `OPEN_BOTTOM` 이다. 실제 기초 바닥은 놓을 때 건물마다 정한다
    ///
    /// ---
    /// > 만든 뒤에는 바뀌지 않는다
    /// </summary>
    public sealed class Blueprint
    {
        public const float MAX_SIZE = 48.0f;            // 한 변의 최대 길이 (m)
        public const float MAX_RADIUS = 34.0f;          // 가장 큰 도면의 중심에서 모퉁이까지 (m). 둘레의 건물을 찾을 때 이만큼 넓게 살핀다

        internal const int SPACE_SIZE = 256;            // 부재를 담는 존 한 변 (m)
        internal const float ORIGIN = 128.0f;           // 그 존에서 도면의 원점 (x, y 모두)
        internal const float OPEN_BOTTOM = -1000.0f;    // 땅에 닿는 부재의 기초 바닥. 땅까지 막혀 있다는 뜻이다

        private readonly StructureStore _store = new StructureStore(SPACE_SIZE);    // 부재 (존 하나)

        private readonly int[] _models;             // 부재마다의 모델 번호 (`PieceModel`)
        private readonly bool[] _isTurned;          // 부재마다 180도 돌려 그리는가

        /// <summary>파일에 저장하는 번호 (1 부터)</summary>
        public int Id { get; }

        /// <summary>이름</summary>
        public string Name { get; }

        /// <summary>부재. 자리와 높이는 도면 기준이다</summary>
        public IReadOnlyList<Piece> Pieces { get; }

        /// <summary>회전 전 가로 (m, 처마는 뺀다)</summary>
        public float Width { get; }

        /// <summary>회전 전 세로 (m, 처마는 뺀다)</summary>
        public float Depth { get; }

        /// <summary>위에서 볼 때 중심에서 모퉁이까지 (m)</summary>
        public float Radius { get; }

        /// <summary>멀리서 그릴 때 쓰는, 나란한 부재를 이어 붙인 것 (도면 기준)</summary>
        internal IReadOnlyList<PieceRun> Runs { get; }

        /// <summary>도면 좌표에서의 충돌</summary>
        internal StructureCollision Collision { get; }

        /// <summary>도면 좌표에서의 겨누기. 땅은 보지 않는다</summary>
        internal PiecePicker Picker { get; }

        /// <summary>
        /// 생성자. `BlueprintCollector` 가 모을 때와 `BlueprintFile` 이 읽을 때만 만든다.
        /// </summary>
        /// <param name="id">번호</param>
        /// <param name="name">이름</param>
        /// <param name="pieces">부재 (하나 이상, 도면 기준)</param>
        internal Blueprint(int id, string name, IReadOnlyList<Piece> pieces)
        {
            Id = id;
            Name = name;
            Pieces = pieces;

            for (int i = 0; i < pieces.Count; i++)
            {
                Footprint area = Footprint.Of(pieces[i], SPACE_SIZE);
                area.GetExtent(out float extentX, out float extentY);
                Width = Math.Max(Width, 2.0f * (Math.Abs(pieces[i].LocalX - ORIGIN) + extentX));
                Depth = Math.Max(Depth, 2.0f * (Math.Abs(pieces[i].LocalY - ORIGIN) + extentY));
                _store.Add(pieces[i]);
            }
            Radius = (float)Math.Sqrt(Width * Width + Depth * Depth) * 0.5f;

            Runs = PieceRunMerger.Merge(pieces);
            _models = new int[pieces.Count];
            _isTurned = new bool[pieces.Count];
            for (int i = 0; i < pieces.Count; i++) _models[i] = PieceModel.Of(pieces[i], pieces, SPACE_SIZE, out _isTurned[i]);
            Collision = new StructureCollision(_store);
            Picker = new PiecePicker(_store, (x, y) => null);
        }

        /// <summary>부재를 그릴 모델 번호. 옆에 이어진 지붕에 따라 다르다 (`PieceModel`)</summary>
        /// <param name="index">`Pieces` 의 번호</param>
        /// <param name="isTurned">180도 돌려 그려야 하는가</param>
        internal int GetModel(int index, out bool isTurned)
        {
            isTurned = _isTurned[index];
            return _models[index];
        }

        /// <summary>번호와 이름을 새로 붙인 도면. 부재는 함께 쓴다.</summary>
        internal Blueprint WithId(int id, string name)
        {
            return new Blueprint(id, name, Pieces);
        }

        /// <summary>부재의 종류, 자리, 방향이 모두 같은가. 순서는 달라도 된다. 같은 집을 다시 저장했는지 알아보는 데 쓴다.</summary>
        internal bool HasSamePieces(Blueprint other)
        {
            const float TOLERANCE = 0.001f;    // 이 안의 차이는 같은 것으로 본다 (m, 라디안)

            if (other.Pieces.Count != Pieces.Count) return false;
            if (Math.Abs(other.Width - Width) > TOLERANCE * 2.0f || Math.Abs(other.Depth - Depth) > TOLERANCE * 2.0f) return false;

            bool[] isUsed = new bool[Pieces.Count];     // other 의 부재 가운데 이미 짝을 찾은 것
            for (int i = 0; i < Pieces.Count; i++)
            {
                int match = 0;
                while (match < isUsed.Length && (isUsed[match] || !IsSamePiece(Pieces[i], other.Pieces[match], TOLERANCE))) match++;
                if (match == isUsed.Length) return false;
                isUsed[match] = true;
            }
            return true;
        }

        /// <summary>도면 좌표에서 두 부재가 같은 것인가. (길이와 각도의 차이가 tolerance 안)</summary>
        internal static bool IsSamePiece(Piece a, Piece b, float tolerance)
        {
            return a.Kind == b.Kind && a.IsGrounded == b.IsGrounded
                && Math.Abs(a.LocalX - b.LocalX) <= tolerance && Math.Abs(a.LocalY - b.LocalY) <= tolerance
                && Math.Abs(a.TopZ - b.TopZ) <= tolerance && Math.Abs(Math.IEEERemainder(a.Yaw - (double)b.Yaw, Math.PI * 2.0)) <= tolerance;
        }
    }
}