using OpenGL;
using System;

namespace Terrain
{
    /// <summary>
    /// 개별 지형 타일의 렌더링 상태 및 변환 데이터를 정의하는 구조체입니다.
    /// </summary>
    public struct TileData
    {
        public uint HeightMapTextureId;     // 해당 타일에 매핑된 Height Map의 OpenGL 텍스처 ID
        public Matrix4x4f WorldMatrix;      // 타일의 월드 변환(위치, 회전, 스케일) 행렬
        public Vertex2f AABBHeight;         // 타일의 AABB(Axis-Aligned Bounding Box) 최소/최대 높이값 (x: MinZ, y: MaxZ)
    }

    /// <summary>
    /// 
    /// </summary>
    public struct TerrainDepthRenderData
    {
        public uint VAO;        //렌더링에 사용할 Vertex Array Object ID
        public uint IBO;        //렌더링에 사용할 Index Buffer Object ID
        public int Count;       //전체 인덱스의 총 개수

        // 중앙 및 인접 타일을 포함한 9개의 고정 데이터 슬롯
        public TileData Tile0;
        public TileData Tile1;
        public TileData Tile2;
        public TileData Tile3;
        public TileData Tile4;
        public TileData Tile5;
        public TileData Tile6;
        public TileData Tile7;
        public TileData Tile8;

        public int ActiveTileCount;//현재 실제로 데이터가 채워져 렌더링에 사용될 타일의 유효 개수

        /// <summary>
        /// 인덱스를 통해 각 타일 데이터 슬롯에 접근합니다. 타일 슬롯 인덱스 (0~8)
        /// </summary>
        public TileData this[int index]
        {
            get
            {
                switch (index)
                {
                    case 0: return Tile0;
                    case 1: return Tile1;
                    case 2: return Tile2;
                    case 3: return Tile3;
                    case 4: return Tile4;
                    case 5: return Tile5;
                    case 6: return Tile6;
                    case 7: return Tile7;
                    case 8: return Tile8;
                    default: throw new IndexOutOfRangeException();
                }
            }
            set
            {
                switch (index)
                {
                    case 0: Tile0 = value; break;
                    case 1: Tile1 = value; break;
                    case 2: Tile2 = value; break;
                    case 3: Tile3 = value; break;
                    case 4: Tile4 = value; break;
                    case 5: Tile5 = value; break;
                    case 6: Tile6 = value; break;
                    case 7: Tile7 = value; break;
                    case 8: Tile8 = value; break;
                    default: throw new IndexOutOfRangeException();
                }
            }
        }
    }
}