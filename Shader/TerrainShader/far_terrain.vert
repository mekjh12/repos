#version 450 core

layout(location = 0) in vec3 position;  // x, y, 0 (월드좌표)
layout(location = 1) in vec2 texCoord;  // u, v

layout(std140, binding = 0) uniform CameraBlock {
    mat4 view; mat4 proj; mat4 vp; vec4 cameraPos;
} camera;

uniform sampler2D uHeightMap;
uniform float heightScale;      // ← 이름을 기존과 동일하게
uniform mat4 model;             // ← 이름을 기존과 동일하게

out vec2 vUv;
out vec4 fragPos;
out float viewDepth;
out vec3 viewPosOut;

void main()
{
    float height = texture(uHeightMap, texCoord).r;

    vec4 p = vec4(position, 1.0);
    p.z = heightScale * height;  // ← 기존 TES와 동일한 방식

    fragPos  = model * p;
    vec4 viewPos = camera.view * fragPos;
    viewDepth    = viewPos.z;
    viewPosOut   = viewPos.xyz;
    vUv          = texCoord;

    gl_Position = camera.vp * fragPos;
}