#version 460 core
#extension GL_ARB_bindless_texture : require

layout(location = 0) in vec2 position;  // 0~1 로컬 UV

// SSBO
struct AABB {
    vec4  Min;
    vec4  Max;
    int   heightMapIndex;
    int   tileX;
    int   tileY;
    int   padding;
};
layout(std430, binding=0) readonly buffer AABBBuffer    { AABB aabbs[]; };
layout(std430, binding=1) readonly buffer VisibleBuffer { int visibleIndices[]; };
layout(std430, binding=4) readonly buffer HeightHandles { uvec2 handles[]; };

// UBO (기존 카메라 UBO 재사용)
layout(std140, binding=0) uniform CameraUBO {
    mat4 uView;
    mat4 uProj;
    mat4 uViewProj;
    vec3 uCamPos;
};

uniform float uTileSize;
uniform float uHeightScale;

out VS_OUT {
    vec2  texCoord;
    float height;
    int   tileIdx;
} vs_out;

void main()
{
    int tileIdx = visibleIndices[gl_InstanceID];
    AABB aabb   = aabbs[tileIdx];

    // 타일 월드 원점
    float worldX = float(aabb.tileX) * uTileSize;
    float worldY = float(aabb.tileY) * uTileSize;

    // 로컬 UV → 월드 XY
    vec2 worldXY = vec2(worldX, worldY) + position * uTileSize;

    // Bindless 높이맵 샘플링
    sampler2D heightMap = sampler2D(handles[tileIdx]);
    float h = texture(heightMap, position).r * uHeightScale;

    vs_out.texCoord = position;
    vs_out.height   = h;
    vs_out.tileIdx  = tileIdx;

    gl_Position = vec4(worldXY.x, worldXY.y, h, 1.0);
}