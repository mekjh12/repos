//? #version 450 core
#extension GL_ARB_bindless_texture : require

#ifndef INC_CURVATURE_GLSL
#define INC_CURVATURE_GLSL

layout(std430, binding = 8)  readonly buffer CurvatureSSBO { uint  curvCells[]; };  // 곡률 분류 16×16 (49타일 × 64 uint)
layout(std430, binding = 11) readonly buffer VertexLod     { float vertLod[];   };  // 전역 정점 LOD 테이블 (113×113)

// 전역 정점 그리드(113×113)에서 LOD 값 반환
// gx, gy     : 전역 정점 좌표 (0~112)
// 반환값     : 해당 정점의 LOD 레벨 (float)
float GetVertexSnapLod(int gx, int gy) 
{ 
    return vertLod[gy * 113 + gx]; 
    // 113 = 7타일 × 16셀 + 1 (정점 수는 셀 수 + 1)
}

// 타일 상대 인덱스(relTileX, relTileY)와 셀 좌표(cx, cy)로 곡률 분류값(uint8) 반환
// relTileX, relTileY : uMinTile 기준 상대 인덱스 (0~6, 범위 초과 시 0 반환)
//                      ※ 호출 전에 절대 타일 좌표 - uMinTile 변환을 완료할 것
// cx, cy             : 타일 내 셀 좌표 (0~15)
// curvCells          : 49타일 × 256셀, 4바이트씩 패킹 → (relTileY*7+relTileX)*64 + cellIdx/4 워드
// 반환값             : 해당 셀의 곡률 분류 바이트 (0x00~0xFF)
uint GetCurvature(int relTileX, int relTileY, int cx, int cy)
{
    if (relTileX < 0 || relTileX > 6 || relTileY < 0 || relTileY > 6) return 0u;
    int cellIdx    = cy * 16 + cx;
    uint packedBit = curvCells[(relTileY * 7 + relTileX) * 64 + cellIdx / 4];
    return (packedBit >> uint((cellIdx % 4) * 8)) & 0xFFu;
}

#endif