using Common.Abstractions;
using System.Collections.Generic;

namespace Landscape
{
    /// <summary>
    /// # 길 찾기를 부탁하는 것 (RoadPathRequest)
    /// 메인 스레드에서 채워 `RoadPathFinder` 에 넘긴다. 넘긴 뒤에는 고치지 않는다
    /// </summary>
    public sealed class RoadPathRequest
    {
        // ── 속성 ─────────────────────────────────────────────────────
        /// <summary>시작</summary>
        public RoadPoint Start { get; set; }

        /// <summary>끝. null 이면 가장 가까운 길까지 간다</summary>
        public RoadPoint? End { get; set; }

        /// <summary>시작할 때 나아갈 쪽 X. 정하지 않으면 X 와 Y 모두 0</summary>
        public double DirX { get; set; }

        /// <summary>시작할 때 나아갈 쪽 Y</summary>
        public double DirY { get; set; }

        /// <summary>놓을 종류. 오를 수 있는 기울기가 다르다</summary>
        public RoadKind Kind { get; set; }

        /// <summary>놓을 폭 (m)</summary>
        public float Width { get; set; }

        /// <summary>지날 수 없는 네모 (집, 담, 성벽)</summary>
        public List<GroundRect> Obstacles { get; } = new List<GroundRect>();

        /// <summary>지날 수 없는 네모에 뚫린 곳 (성문의 홍예)</summary>
        public List<GroundRect> Openings { get; } = new List<GroundRect>();

        /// <summary>물 위로 지날 수 있는 네모 (다리)</summary>
        public List<GroundRect> Bridges { get; } = new List<GroundRect>();

        /// <summary>논밭. null 이면 보지 않는다</summary>
        public IReservedLand Farms { get; set; }

        /// <summary>논밭을 지날 수 있는가. 지날 수 있어도 되도록 돌아간다</summary>
        public bool CanCrossFarm { get; set; }

        /// <summary>마을의 집들. 이 가운데 하나라도 길가에 있으면 찾지 않는다. null 이면 보지 않는다</summary>
        public List<RoadPoint> Houses { get; set; }

        /// <summary>지나갈 수는 있지만 닿아도 이어진 것으로 보지 않는 길 (도성의 길). 성문에서 찾을 때 쓴다</summary>
        public List<RoadSegment> Inner { get; } = new List<RoadSegment>();

        /// <summary>끝이 없을 때 살피는 거리 (m)</summary>
        public float Reach { get; set; } = 500.0f;
    }

    /// <summary>찾은 길</summary>
    public sealed class RoadPath
    {
        // ── 속성 ─────────────────────────────────────────────────────
        /// <summary>새로 놓을 곳. 이미 길이 있는 곳에서는 끊긴다</summary>
        public List<List<RoadPoint>> Pieces { get; } = new List<List<RoadPoint>>();

        /// <summary>새로 놓을 길이 (m)</summary>
        public double Length { get; set; }

        /// <summary>이미 있는 길로 가는 길이 (m)</summary>
        public double RoadLength { get; set; }

        /// <summary>다리가 없는 물을 건너는가</summary>
        public bool HasWater { get; set; }

        /// <summary>이미 길가에 있는가</summary>
        public bool IsConnected { get; set; }

        /// <summary>찾지 못했으면 그 까닭, 찾았으면 null</summary>
        public string Problem { get; set; }
    }
}
