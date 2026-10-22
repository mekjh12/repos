#ifndef INC_CURVATURE_GLSL
#define INC_CURVATURE_GLSL

layout(std430, binding = 8)  readonly buffer CurvatureSSBO { uint  curvCells[]; };  // 곡률 분류 16×16 (49타일 × 64 uint)
layout(std430, binding = 11) readonly buffer VertexLod     { float vertLod[];   };  // 전역 정점 LOD 테이블 (113×113)

uniform int   uMinTileX;
uniform int   uMinTileY;

float VLod(int gx, int gy) { return vertLod[gy * 113 + gx]; }
uint GetCurvature(int tileX, int tileY, int cx, int cy)
{
    int dx = tileX - uMinTileX;
    int dy = tileY - uMinTileY;
    if (dx < 0 || dx > 6 || dy < 0 || dy > 6) return 0u;
    int cellIdx    = cy * 16 + cx;
    uint packedBit = curvCells[(dy * 7 + dx) * 64 + cellIdx / 4];
    return (packedBit >> uint((cellIdx % 4) * 8)) & 0xFFu;
}

#endif