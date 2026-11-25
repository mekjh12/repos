#version 430 core

// =====================================================================
//  TreeWindInstancedBark.frag — 숲 줄기 버킷 (불투명) → G버퍼
//  discard 가 없으므로 early-Z 가 그대로 동작한다.
//  조명은 디퍼드 셰이더(DeferredShadingShader)가 한다. 여기서는 표면 정보만 쓴다.
//
//  G버퍼 레이아웃 (inc_gbuffer.glsl, GlWindow.GBuffer 와 같은 순서)
//    location 0 : RGBA8   rgb 기본색, a 예비
//    location 1 : RGB10A2 팔면체 법선 + 모델별 값 + 셰이딩 모델
//                         줄기 = GM_OPAQUE / 잎·임포스터 = GM_FOLIAGE (B = 투과 세기)
//    location 2 : R32F    선형 깊이 = 뷰 공간 Z / GBUF_DEPTH_SCALE (지형·풀과 같은 규칙)
//                         클리어 값 1.0 = 하늘
//  ※ 월드 위치와 Structure 는 쓰지 않는다 (위치는 깊이로 복원).
// =====================================================================

#include "./../../Shader/DeferredShader/inc_gbuffer.glsl"

in vec3  vWorldNormal;
in vec3  vWorldPos;
in vec3  vCrownVec;             // (월드 위치 − 수관 중심) / 수관 반지름 (vert가 항상 출력)
in float vHeight01;             // rest-pose 높이 [0,1] (뿌리 AO용)
in vec2  vTexCoord;
flat in int   vLayer;
flat in float vAlphaCutoff;
flat in vec4  vTint;            // LOD 디버그 색 (a = 0 이면 원래 색)

layout(binding = 0) uniform sampler2DArray uBarkTex;   // 텍스처 유닛 0

uniform mat4 uView;             // 뷰 행렬 (선형 깊이용, 엔진 뷰는 +Z 전방)

layout(location = 0) out vec4  gAlbedo;
layout(location = 1) out vec4  gNormal;
layout(location = 2) out float gDepth;

void main()
{
    vec3 N = normalize(vWorldNormal);
    if (!gl_FrontFacing) N = -N;

    vec3 baseColor = (vLayer >= 0)
        ? texture(uBarkTex, vec3(vTexCoord, float(vLayer))).rgb
        : vec3(0.45, 0.30, 0.15);                   // 텍스처 없을 때 단색

    // ── 수관 내부 AO (가지가 잎 덮개 안쪽에 있을수록 어둡게) ──
    //   수관 반지름 바깥(len > 1)은 AO 없음. 중심에서 최솟값 0.5.
    float crownAo = mix(0.50, 1.0, clamp(length(vCrownVec), 0.0, 1.0));

    // ── 뿌리 AO (줄기 밑동을 살짝 어둡게) ───────────────────
    //   height 0~0.12 구간에서 0.65 → 1.0 으로 올라옴
    float baseAo  = mix(0.65, 1.0, smoothstep(0.0, 0.12, vHeight01));

    baseColor *= crownAo * baseAo;

    baseColor = mix(baseColor, vTint.rgb, vTint.a);

    gAlbedo = vec4(baseColor, 1.0);
    gNormal = GBufPackNormal(N, GM_OPAQUE, 0.0);
    gDepth  = clamp(GBufEncodeDepth((uView * vec4(vWorldPos, 1.0)).z), 0.0, 1.0);
}