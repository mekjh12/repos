#version 430 core
// ══════════════════════════════════════════════════════════════
//  FarWater.frag — 먼 물의 색
//
//  땅 셰이더가 물이라고 표시한 픽셀(GM_WATER, inc_water_surface.glsl)만 칠한다
//  가까운 강(River.frag)과 같은 식(inc_water.glsl)을 쓰되, 두 가지를 줄인다
//    잔물결 : 이 거리에서는 한 픽셀보다 잘아 평평한 수면과 같다
//    물 밑  : 화면을 베끼지 않는다. 깊은 물의 색을 얕을수록 옅게 덮는다
// ══════════════════════════════════════════════════════════════
#include "./../../Shader/DeferredShader/inc_gbuffer.glsl"      // GM_WATER, GBufUnpackNormal()
#include "./../../Shader/DeferredShader/inc_water.glsl"        // 물의 색, 공기 원근

uniform sampler2D gAlbedo;                  // G-버퍼의 알베도 (A = 물이 덮는 정도)
uniform sampler2D gNormal;                  // G-버퍼의 법선, 모델별 값(깊이), 셰이딩 모델
uniform sampler2D gDepth;                   // G-버퍼의 선형 깊이
uniform vec2 uScreenSize = vec2(1920.0, 1080.0);        // 그리는 화면의 크기 (픽셀)

layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
    vec4 cameraPos;
} camera;

out vec4 fragColor;

const float DEEP_PATH = 100.0;              // 바닥이 보이지 않는 길이 (m)

void main()
{
    ivec2 pixel = ivec2(gl_FragCoord.xy);
    vec3  normal;
    int   model;
    float param;
    GBufUnpackNormal(texelFetch(gNormal, pixel, 0), normal, model, param);
    if (model != GM_WATER) discard;

    // 카메라 상대 자리 (m)
    float viewZ = GBufDecodeDepth(texelFetch(gDepth, pixel, 0).r);
    vec2  ndc   = gl_FragCoord.xy / uScreenSize * 2.0 - 1.0;
    vec3  relative = transpose(mat3(camera.view)) * (vec3(ndc.x / camera.proj[0][0], ndc.y / camera.proj[1][1], 1.0) * viewZ);
    vec3  toEye = normalize(-relative);
    toEye.z = max(toEye.z, 0.02);           // 먼 땅은 거칠어 수면보다 높이 솟은 곳이 있다. 그 너머도 물로 그린다

    waterSunReach = GetSunReach(camera.cameraPos.xyz + relative);

    float path   = GetWaterPath(param * GBUF_WATER_DEPTH, min(toEye.z, 1.0));
    float mirror = GetWaterMirror(toEye.z);
    vec3  dir    = normalize(vec3(-toEye.xy, toEye.z + 0.02));      // 평평한 수면에 비친 방향. River.frag 와 같다
    vec3  color  = MixWater(GetWaterBody(vec3(0.0), DEEP_PATH), GetMirrored(gl_FragCoord.xy / uScreenSize, gl_FragCoord.xy / uScreenSize, dir), mirror, dir);
    color = ApplyAir(color, relative, camera.cameraPos.z);

    float hidden = 1.0 - exp(-WATER_ABSORB.g * path);               // 바닥이 가려지는 정도
    fragColor = vec4(color, texelFetch(gAlbedo, pixel, 0).a * mix(hidden, 1.0, mirror));
}
