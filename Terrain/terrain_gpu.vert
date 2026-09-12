// terrain_gpu.vert
#version 430 core
#extension GL_ARB_bindless_texture : require
// Bindless 핸들은 ulong(64비트) — uvec2(uint 32비트×2)로 표현
// GL_ARB_gpu_shader_int64 없이도 sampler2D 캐스팅 가능

layout(location = 0) in vec3 aPos;  // 0~1 범위 (쿼드 패치 정점)

struct AABB {
    vec4 Min;           // xyz = 타일 월드 최솟값, w = padding
    vec4 Max;           // xyz = 타일 월드 최댓값, w = padding
    int heightMapIndex;
    int tileX;
    int tileY;
    int padding;
};

layout(std430, binding = 0) readonly buffer AABBBuffer         { AABB aabbs[]; };
layout(std430, binding = 1) readonly buffer VisibleIndexBuffer { uint visibleIndices[]; };
layout(std430, binding = 4) readonly buffer HeightMapHandles   { uvec2 handles[]; };

// TCS로 전달
out VS_OUT {
    vec3 wMin;      // 타일 AABB 최솟값 (월드)
    vec3 wMax;      // 타일 AABB 최댓값 (월드)
    vec2 uv;        // 패치 정점 UV (0~1)
    uvec2 handle;   // Bindless 높이맵 핸들
} vs_out;

void main()
{
    uint realIdx = visibleIndices[gl_InstanceID];

    vec3 wMin = aabbs[realIdx].Min.xyz;
    vec3 wMax = aabbs[realIdx].Max.xyz;

    vs_out.wMin   = wMin;
    vs_out.wMax   = wMax;
    vs_out.uv     = aPos.xy;
    vs_out.handle = handles[realIdx];

    gl_Position = vec4(aPos.xy, 0.0, 1.0);
}