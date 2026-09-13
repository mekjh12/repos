using Common;
using Common.Abstractions;
using Model3d;
using OpenGL;
using System;

namespace Terrain
{
    public partial class TerrainRenderer
    {


        #region 메시 생성 영역
        private void xCreateRiverMesh(int patchGridSize = 32)
        {
            RawModel3d riverPlane = Loader3d.LoadPlaneNxN(patchGridSize / 2,
                (int)((1024 + 32) / patchGridSize));
            _riverVao = riverPlane.VAO;
            _riverIbo = riverPlane.IBO;
            _riverCount = riverPlane.IndexCount;
        }

        private void xCreateTerrainMesh(int resHigh = 32, int resLow = 2)
        {
            // 영역 크기 계산
            int tileSize = Constants.TERRAIN_TILE_SIZE;

            // 기본 평면 메시 생성 (//.LoadPlaneNxN(resLow / 2, tileSize / resLow);)
            RawModel3d planeNxN = Loader3d.LoadPlaneNxN(resHigh / 2, tileSize / resHigh);
            _vao = planeNxN.VAO;
            _ibo = planeNxN.IBO;
            _count = planeNxN.IndexCount;

            // 저해상도 적응형 평면 메시 생성 (엣지만 고해상도)
            for (int i = 0; i < 5; i++)
            {
                xCreateAdaptivePlane(i, resHigh, resLow);
            }

            _worldMatrix = Matrix4x4f.Identity;
        }

        private void xCreateAdaptivePlane(int index, int resHigh = 32, int resLow = 2)
        {
            int tileSize = Constants.TERRAIN_TILE_SIZE;

            bool[] edgeFlags = new bool[4];

            if (index == 0) edgeFlags = new bool[] { false, false, false, false };
            if (index == 1) edgeFlags = new bool[] { false, false, true, false };
            if (index == 2) edgeFlags = new bool[] { false, false, false, true };
            if (index == 3) edgeFlags = new bool[] { true, false, false, false };
            if (index == 4) edgeFlags = new bool[] { false, true, false, false };

            // 저해상도 적응형 평면 메시 생성 (엣지만 고해상도)
            RawModel3d adaptivePlane = Loader3d.LoadAdaptivePlane(
                innerN: resLow / 2,              // 내부는 저해상도 (예: 32/4 = 8)
                edgeN: resHigh / 2,              // 엣지는 고해상도 (예: 128/4 = 32)
                unitSize: tileSize / resLow,    // 고해상도와 동일한 unitSize 사용
                edgeFlags: edgeFlags // 모든 엣지 세분화
            );

            _vao1[index] = adaptivePlane.VAO;
            _ibo1[index] = adaptivePlane.IBO;
            _count1[index] = adaptivePlane.IndexCount;
        }
        #endregion
    }
}
