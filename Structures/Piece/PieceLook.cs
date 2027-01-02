namespace Structures
{
    /// <summary>
    /// # 부재의 겉모양 값 (PieceLook)
    /// 그릴 때 종류마다 다른 값. `PieceKind.Look` 에 담긴다. 따로 정하지 않은 종류는 역할로 정한다 (`Of`)
    /// </summary>
    public sealed class PieceLook
    {
        public const float DETAIL = 0.06f;         // LOD0 에서 1 로 갈 때 없어지는 크기 (m). 수키와의 높이, 인방이 튀어나온 깊이
        public const float FRAME_DETAIL = 0.4f;    // 벽의 LOD1 -> 2 크기 (m). 벽의 뼈대
        public const float EDGE_DETAIL = 0.18f;    // 나머지의 LOD1 -> 2 크기 (m). 처마 두께와 주춧돌
        public const float FAR_DETAIL = 1.0f;      // LOD2 -> 3 크기 (m). 처마 두께, 용마루의 줄. 900 m 쯤에서 바꾸려고 정한 값이다

        private readonly float _detail0;            // LOD0 -> 1 크기 (m)
        private readonly float _detail1;            // LOD1 -> 2 크기 (m)
        private readonly float _detail2;            // LOD2 -> 3 크기 (m)

        private static readonly PieceLook WALL = new PieceLook(PieceMesher.LAYER_STONE_BASE, FRAME_DETAIL);     // 벽
        private static readonly PieceLook PROP = new PieceLook(PieceMesher.LAYER_FIELD_STONE);     // 살림
        private static readonly PieceLook ROCK = new PieceLook(PieceMesher.LAYER_STONE_BASE, 0.08f, detail0: 0.03f, detail2: 0.2f);                   // 바위. 겉면의 굴곡
        private static readonly PieceLook PLAIN = new PieceLook(PieceMesher.LAYER_STONE_BASE);     // 나머지

        /// <summary>땅까지 내려가는 기초에 입힐 재질 번호 (`PieceMesher.Materials`)</summary>
        public float FoundationLayer { get; }

        /// <summary>몸체가 둥근가. 기초도 둥글게 깔아 네모난 모서리가 밖으로 나오지 않게 한다</summary>
        public bool IsRound { get; }

        /// <summary>텍스처의 세로 기준이 월드 높이인가. 비탈에서 한 단씩 어긋나도 무늬가 이어져야 하는 것만 그렇다. 나머지는 조각의 윗면이 기준이다</summary>
        public bool IsTextureWorldAligned { get; }

        /// <summary>집 안에 있어 밖에서 보이지 않는가. 먼 존에서는 뺀다 (`PieceRunMerger`). 메시도 LOD 2 부터 비워 두면 멀어질 때 그리지 않는다</summary>
        public bool IsIndoor { get; }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="foundationLayer">기초에 입힐 재질 번호</param>
        /// <param name="detail1">LOD1 -> 2 크기 (m). 보통 `EDGE_DETAIL`, 벽의 뼈대는 `FRAME_DETAIL`</param>
        /// <param name="isRound">몸체가 둥근가</param>
        /// <param name="isTextureWorldAligned">텍스처의 세로 기준이 월드 높이인가</param>
        /// <param name="detail0">LOD0 -> 1 크기 (m)</param>
        /// <param name="detail2">LOD2 -> 3 크기 (m)</param>
        /// <param name="isIndoor">집 안에 있어 밖에서 보이지 않는가</param>
        public PieceLook(float foundationLayer, float detail1 = EDGE_DETAIL, bool isRound = false, bool isTextureWorldAligned = false,
            float detail0 = DETAIL, float detail2 = FAR_DETAIL, bool isIndoor = false)
        {
            FoundationLayer = foundationLayer;
            _detail0 = detail0;
            _detail1 = detail1;
            _detail2 = detail2;
            IsRound = isRound;
            IsTextureWorldAligned = isTextureWorldAligned;
            IsIndoor = isIndoor;
        }

        /// <summary>
        /// lod 에서 다음 LOD 로 갈 때 없어지는 세부의 크기 (m). 이것이 화면에서 몇 픽셀 안 되는 거리에서 바꾼다. 바위는 크기를 곱해 쓴다
        /// - 밝은 회벽 위의 어두운 나무는 1 픽셀이 안 되어도 눈에 띈다. 벽과 문은 LOD1 도 가벼우므로 실제 크기(0.18)보다 크게 잡아 오래 남긴다
        /// </summary>
        /// <param name="lod">지금 LOD (0 ~ 2)</param>
        public float GetLodDetail(int lod)
        {
            return lod == 0 ? _detail0 : lod == 1 ? _detail1 : _detail2;
        }

        /// <summary>따로 정하지 않은 종류의 값</summary>
        public static PieceLook Of(PieceRole role)
        {
            switch (role)
            {
                case PieceRole.Wall: return WALL;
                case PieceRole.Prop: return PROP;
                case PieceRole.Rock: return ROCK;
                default: return PLAIN;
            }
        }
    }
}
