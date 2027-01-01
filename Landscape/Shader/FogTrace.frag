#version 430 core
// ══════════════════════════════════════════════════════════════
//  FogTrace.frag — 픽셀마다 안개를 지나고 남는 빛 (1/4 해상도)
//
//  R = 남는 빛의 비율, G = 읽은 자리의 선형 깊이. 깊이는 FogBlend.frag 가 물체의 가장자리를 맞출 때 쓴다
//  텍셀 (x, y) 는 전체 화면의 픽셀 (4x, 4y) 를 본다
//  거리는 그 둘레 2 × 2 픽셀 가운데 가장 가까운 것과 가장 먼 것을 바둑판처럼 번갈아 쓴다. 가지와 그 뒤의 들판이 둘 다 남는다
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

const int   SCALE = 4;                      // 화면보다 작은 비율. FogRenderer.TRACE_SCALE 과 같아야 한다
const int   STEPS = 8;                      // 깔린 안개를 나누는 걸음 수
const float DEPTH_SCALE = 100000.0;         // inc_gbuffer.glsl 의 GBUF_DEPTH_SCALE

void main()
{
    ivec2 cell  = ivec2(gl_FragCoord.xy);
    ivec2 pixel = min(cell * SCALE, ivec2(uScreenSize) - 2);
    vec4  four  = textureGather(gDepth, vec2(pixel + 1) / uScreenSize, 0);     // pixel 부터 2 × 2
    float depth = ((cell.x + cell.y) & 1) == 0 ? min(min(four.x, four.y), min(four.z, four.w)) : max(max(four.x, four.y), max(four.z, four.w));
    vec2  ndc   = (vec2(pixel) + 0.5) / uScreenSize * 2.0 - 1.0;
    vec3  relative = transpose(mat3(camera.view)) * (vec3(ndc.x / camera.proj[0][0], ndc.y / camera.proj[1][1], 1.0) * (depth * DEPTH_SCALE));

    fragColor = vec2(GetFogTransmittance(relative, camera.cameraPos.xyz, STEPS), depth);
}
