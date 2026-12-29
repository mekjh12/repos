#version 430 core
// ══════════════════════════════════════════════════════════════
//  FogTrace.frag — 픽셀마다 안개를 지나고 남는 빛 (절반 해상도)
//
//  R = 남는 빛의 비율, G = 읽은 자리의 선형 깊이. 깊이는 FogBlend.frag 가 물체의 가장자리를 맞출 때 쓴다
//  텍셀 (x, y) 는 전체 화면의 픽셀 (2x, 2y) 를 본다
// ══════════════════════════════════════════════════════════════
#include "inc_fog.glsl"

uniform sampler2D gDepth;                   // G-버퍼의 선형 깊이
uniform vec2 uScreenSize = vec2(1920.0, 1080.0);        // 전체 화면의 크기 (픽셀)

layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
    vec4 cameraPos;
} camera;

out vec2 fragColor;

const int   STEPS = 8;                      // 깔린 안개를 나누는 걸음 수
const float DEPTH_SCALE = 100000.0;         // inc_gbuffer.glsl 의 GBUF_DEPTH_SCALE

void main()
{
    ivec2 pixel = min(ivec2(gl_FragCoord.xy) * 2, ivec2(uScreenSize) - 1);
    float depth = texelFetch(gDepth, pixel, 0).r;
    vec2  ndc   = (vec2(pixel) + 0.5) / uScreenSize * 2.0 - 1.0;
    vec3  relative = transpose(mat3(camera.view)) * (vec3(ndc.x / camera.proj[0][0], ndc.y / camera.proj[1][1], 1.0) * (depth * DEPTH_SCALE));

    fragColor = vec2(GetFogTransmittance(relative, camera.cameraPos.xyz, STEPS), depth);
}
