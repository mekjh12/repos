// terrain_gpu.vert
#version 430 core
#extension GL_ARB_bindless_texture : require

layout(location = 0) in vec3 aPos;  // 0~1 범위 (쿼드 패치 정점)

struct AABB {
    vec4 Min;
    vec4 Max;
    int heightMapIndex;
    int tileX;
    int tileY;
    int padding;
};

layout(std430, binding = 0) readonly buffer AABBBuffer         { AABB aabbs[];          };
layout(std430, binding = 1) readonly buffer VisibleIndexBuffer { uint visibleIndices[]; };
layout(std430, binding = 4) readonly buffer HeightMapHandles   { uvec2 heightHandles[]; };

out VS_OUT {
    vec3  wMin;     // 타일 AABB 최솟값 (월드)
    vec3  wMax;     // 타일 AABB 최댓값 (월드)
    vec2  uv;       // 패치 정점 UV (0~1)
    uvec2 handle;   // Bindless 높이맵 핸들 (TES 전용)
    uint  tileIdx;  // 타일 인덱스 — FS가 법선/피처 핸들을 조회할 때 사용
    int   tileX;    // 타일 X 좌표
    int   tileY;    // 타일 Y 좌표
} vs_out;

void main()
{
    uint realIdx = visibleIndices[gl_InstanceID];

    vs_out.wMin    = aabbs[realIdx].Min.xyz;
    vs_out.wMax    = aabbs[realIdx].Max.xyz;
    vs_out.uv      = aPos.xy;
    vs_out.handle  = heightHandles[realIdx];
    vs_out.tileIdx = realIdx;
    vs_out.tileX   = aabbs[realIdx].tileX;
    vs_out.tileY   = aabbs[realIdx].tileY;

    gl_Position = vec4(aPos.xy, 0.0, 1.0);
}
