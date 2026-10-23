#version 450 core
#extension GL_ARB_bindless_texture : require

struct AABB {
    vec4 Min;
    vec4 Max;
    int heightMapIndex;
    int tileX;
    int tileY;
    int padding;
};

layout(location = 0) in vec3 aPos;  // 0~1 범위 (쿼드 패치 정점)

layout(std430, binding = 0) readonly buffer AABBBuffer         { AABB aabbs[];          };
layout(std430, binding = 1) readonly buffer VisibleIndexBuffer { uint visibleIndices[]; };
layout(std430, binding = 4) readonly buffer HeightMapHandles   { uvec2 heightHandles[]; };

out VS_OUT {
    vec3  worldMin;     // 타일 AABB 최솟값 (월드)
    vec3  worldMax;     // 타일 AABB 최댓값 (월드)
    vec2  patchUV;      // 패치 정점 UV (0~1)
    uvec2 hmHandle;     // Bindless 높이맵 핸들 (TES 전용)
    uint  tileIndex;    // 타일 인덱스 — FS가 법선/피처 핸들을 조회할 때 사용
    int   tileX;        // 타일 X
    int   tileY;        // 타일 Y
} vs_out;

void main()
{
    uint realIdx = visibleIndices[gl_InstanceID];

    vs_out.worldMin  = aabbs[realIdx].Min.xyz;
    vs_out.worldMax  = aabbs[realIdx].Max.xyz;
    vs_out.patchUV   = aPos.xy;
    vs_out.hmHandle  = heightHandles[realIdx];
    vs_out.tileIndex = realIdx;
    vs_out.tileX     = aabbs[realIdx].tileX;
    vs_out.tileY     = aabbs[realIdx].tileY;

    gl_Position = vec4(aPos.xy, 0.0, 1.0);
}
