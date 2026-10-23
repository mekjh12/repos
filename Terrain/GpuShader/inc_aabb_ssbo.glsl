//? #version 450 core

#ifndef INC_AABB_SSBO_GLSL
#define INC_AABB_SSBO_GLSL

// binding=7: 셀 Min/Max 피라미드 (타일별 17×17 격자, minH/maxH 쌍) - 피라미드빌더로 생성된 데이터
layout(std430, binding = 7) readonly buffer CellMinMax { float cellData[]; };

// 셀 SSBO에서 4꼭짓점 min/max 높이 읽기
// 위쪽 패딩을 최소화하여 평지 셀의 박스가 지평선 위까지 덮는 것을 방지
// 아래쪽 패딩은 화면 아래(= occluder 쪽)로 확장되므로 컬링률 영향 작음
const float CELL_PAD_DOWN = 10.0;  // 아래쪽 패딩 (단위: 월드 미터)
const float CELL_PAD_UP   = 2.0;   // 위쪽 패딩: 높이맵 정밀도 오차 + TES 추가 변위량만 허용
                                    // 오컬링(구멍)이 생기면 값을 올릴 것

vec2 GetCellMinMax(int layerIndex, int cx, int cy)
{
    cx = clamp(cx, 0, 15);
    cy = clamp(cy, 0, 15);
    float minH =  1e38, maxH = -1e38;
    for (int dy = 0; dy <= 1; dy++)
        for (int dx = 0; dx <= 1; dx++)
        {
            int idx = layerIndex * 17 * 17 * 2
                    + (cy + dy) * 17 * 2
                    + (cx + dx) * 2;
            minH = min(minH, cellData[idx]);
            maxH = max(maxH, cellData[idx + 1]);
        }
    return vec2(minH - CELL_PAD_DOWN, maxH + CELL_PAD_UP);
}

#endif