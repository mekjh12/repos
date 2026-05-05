using OpenGL;
using System;

namespace Terrain
{
    public struct TileData
    {
        public uint HeightMapTextureId;
        public Matrix4x4f WorldMatrix;
        public Vertex2f AabbHeight;
    }

    public struct TerrainDepthRenderData
    {
        public uint VAO;
        public uint IBO;
        public int Count;

        // 실제 데이터가 구조체 메모리에 직접 박힙니다. (Value Type Inline)
        public TileData Tile0;
        public TileData Tile1;
        public TileData Tile2;
        public TileData Tile3;
        public TileData Tile4;
        public TileData Tile5;
        public TileData Tile6;
        public TileData Tile7;
        public TileData Tile8;

        public int ActiveTileCount;

        // 외부에서 배열처럼 루프를 돌릴 수 있게 해주는 인덱서
        // 외부에서 배열처럼 루프를 돌릴 수 있게 해주는 인덱서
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
