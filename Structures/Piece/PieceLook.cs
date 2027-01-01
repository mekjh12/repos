namespace Structures
{
    /// <summary>
    /// # 부재의 겉모양 값 (PieceLook)
    /// 그릴 때 종류마다 다른 값. `PieceKind.Look` 에 담긴다. 따로 정하지 않은 종류는 역할로 정한다 (`Of`)
    /// </summary>
    public sealed class PieceLook
    {
        private const float DETAIL = 0.06f;         // LOD0 에서 1 로 갈 때 없어지는 크기 (m). 수키와의 높이, 인방이 튀어나온 깊이
        private const float FRAME_DETAIL = 0.4f;    // 벽의 LOD1 -> 2 크기 (m). 벽의 뼈대
        private const float EDGE_DETAIL = 0.18f;    // 나머지의 LOD1 -> 2 크기 (m). 처마 두께와 주춧돌
        private const float FAR_DETAIL = 1.0f;      // LOD2 -> 3 크기 (m). 처마 두께, 용마루의 줄. 900 m 쯤에서 바꾸려고 정한 값이다

        private readonly float _detail0;            // LOD0 -> 1 크기 (m)
        private readonly float _detail1;            // LOD1 -> 2 크기 (m)
        private readonly float _detail2;            // LOD2 -> 3 크기 (m)

        /// <summary>기와를 얹은 담장과 토방</summary>
        public static readonly PieceLook YardWall = new PieceLook(KoreaPieceBuilder.LAYER_YARD_WALL, DETAIL, EDGE_DETAIL, FAR_DETAIL, isTextureWorldAligned: true);

        /// <summary>싸리울</summary>
        public static readonly PieceLook BrushFence = new PieceLook(KoreaPieceBuilder.LAYER_BRUSH, DETAIL, EDGE_DETAIL, FAR_DETAIL);

        /// <summary>사립문</summary>
        public static readonly PieceLook BrushGate = new PieceLook(KoreaPieceBuilder.LAYER_BRUSH, DETAIL, FRAME_DETAIL, FAR_DETAIL);

        /// <summary>몸체가 둥근 살림 (우물, 짚가리, 돌탑)</summary>
        public static readonly PieceLook RoundProp = new PieceLook(KoreaPieceBuilder.LAYER_FIELD_STONE, DETAIL, EDGE_DETAIL, FAR_DETAIL, isRound: true);

        private static readonly PieceLook WALL = new PieceLook(KoreaPieceBuilder.LAYER_STONE_BASE, DETAIL, FRAME_DETAIL, FAR_DETAIL);     // 벽
        private static readonly PieceLook PROP = new PieceLook(KoreaPieceBuilder.LAYER_FIELD_STONE, DETAIL, EDGE_DETAIL, FAR_DETAIL);     // 살림
        private static readonly PieceLook ROCK = new PieceLook(KoreaPieceBuilder.LAYER_STONE_BASE, 0.03f, 0.08f, 0.2f);                   // 바위. 겉면의 굴곡
        private static readonly PieceLook PLAIN = new PieceLook(KoreaPieceBuilder.LAYER_STONE_BASE, DETAIL, EDGE_DETAIL, FAR_DETAIL);     // 나머지

        /// <summary>땅까지 내려가는 기초에 입힐 재질 번호 (`KoreaPieceBuilder.MATERIALS`)</summary>
        public float FoundationLayer { get; }

        /// <summary>몸체가 둥근가. 기초도 둥글게 깔아 네모난 모서리가 밖으로 나오지 않게 한다</summary>
        public bool IsRound { get; }

        /// <summary>텍스처의 세로 기준이 월드 높이인가. 비탈에서 한 단씩 어긋나도 무늬가 이어져야 하는 것만 그렇다. 나머지는 조각의 윗면이 기준이다</summary>
        public bool IsTextureWorldAligned { get; }

        /// <summary>
        /// 생성자
        /// </summary>
        private PieceLook(float foundationLayer, float detail0, float detail1, float detail2, bool isRound = false, bool isTextureWorldAligned = false)
        {
            FoundationLayer = foundationLayer;
            _detail0 = detail0;
            _detail1 = detail1;
            _detail2 = detail2;
            IsRound = isRound;
            IsTextureWorldAligned = isTextureWorldAligned;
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
