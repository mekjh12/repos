#version 450 core
layout(location = 0) in vec3 position;

// 카메라 UBO
layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
    vec4 cameraPos;
} camera;

uniform mat4       model;
uniform float      uWaterOffset = 0.3;
uniform sampler2D  heightTextureMap;
uniform usampler2D gFeatureMap;

const uint WATER_BIT      = 0x08u;  // bit3  ← FEATURE_RIVER
const uint WATER_DIST_MASK= 0xF0u;  // bit4~7

out vec2  vUv;
out vec4  fragPos;
out float viewDepth;

void main()
{
    vUv = position.xy;

    float terrainZ   = texture(heightTextureMap, vUv).r;
    float waterZ     = position.z + uWaterOffset;
    float waterDepth = waterZ - terrainZ;
    waterZ           = waterZ + uWaterOffset * waterDepth;

    // 강 픽셀 여부 확인
    bool isRiver = (texture(gFeatureMap, vUv).r & WATER_BIT) != 0u;

    // 강이 아닌 버텍스는 지형 높이로 클램프
    // → 공유 버텍스가 항상 같은 높이 → 틈 없음
    if (!isRiver) waterZ = terrainZ;

    vec4 worldPos = model * vec4(position.xy, waterZ, 1.0);
    fragPos       = worldPos;
    viewDepth     = (camera.view * worldPos).z;
    gl_Position   = camera.vp * worldPos;
}