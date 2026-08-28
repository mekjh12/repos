#version 450 core

// 카메라 UBO
layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;    mat4 proj;    mat4 vp;
    mat4 invVp;   vec4 cameraPos;
} camera;

uniform float uOversampleFactor = 1.3;

out vec2 vTexCoord;

void main()
{
    // 0~5 → 풀스크린 삼각형 2개
    vec2 pos;
    if      (gl_VertexID == 0) pos = vec2(-1.0, -1.0);
    else if (gl_VertexID == 1) pos = vec2( 1.0, -1.0);
    else if (gl_VertexID == 2) pos = vec2( 1.0,  1.0);
    else if (gl_VertexID == 3) pos = vec2(-1.0, -1.0);
    else if (gl_VertexID == 4) pos = vec2( 1.0,  1.0);
    else                       pos = vec2(-1.0,  1.0);

    vTexCoord = pos * 0.5 + 0.5;

    gl_Position = vec4(pos, 0.9999, 1.0);
}
