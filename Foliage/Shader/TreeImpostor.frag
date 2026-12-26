#version 430 core

// =====================================================================
//  TreeImpostor.frag — 숲 LOD3 임포스터
//
//  4칸을 이중선형 가중치로 섞는다. 색·법선은 알파로 가중 평균 (투명 부분의 색이 섞이지 않게).
//  칸 밖(uv < 0 또는 > 1)은 그 칸의 기여를 0 으로.
//  법선 = 모델 공간 → 인스턴스 Z회전 → 월드.
//  알파: 잎 셰이더와 같이 밉 알파 보정 + 알파 테스트.
//  출력: G버퍼 (레이아웃은 TreeWindInstancedBark.frag 설명 참고). 조명은 디퍼드 셰이더.
//  셰이딩 모델 GM_FOLIAGE, 모델별 값(B) = 투과 세기 (잎 셰이더와 같은 값).
//  깊이(뷰 공간 Z / GBUF_DEPTH_SCALE)는 빌보드 평면 기준 (깊이 아틀라스로 보정하지 않음 — 필요하면 다음 단계).
// =====================================================================

#include "./../../Shader/DeferredShader/inc_gbuffer.glsl"
#include "inc_crown_light.glsl"

in vec4 vUV01;
in vec4 vUV23;
flat in ivec4 vFrame01;
flat in ivec4 vFrame23;
flat in vec4  vWeights;
flat in int   vLayer;
flat in vec2  vRot;
flat in float vAlphaCutoff;
flat in vec4  vTint;
in vec3       vWorldPos;

layout(binding = 2) uniform sampler2DArray uImpAlbedo;        // 텍스처 유닛 2: 기본색 + 덮임 (BC3)
layout(binding = 3) uniform sampler2DArray uImpNormal;        // 텍스처 유닛 3: 법선 (BC1)

uniform int   uYawCount;
uniform int   uPitchCount;
uniform float uMipAlphaScale;
uniform vec3  uSunDir;                  // 해를 향하는 방향 (디퍼드 lighting.lightDirection 과 같은 값)
uniform mat4 uView;                     // 뷰 행렬 (선형 깊이용, 엔진 뷰는 +Z 전방)

const float LEAF_TRANSLUCENCY = 0.6;   // 잎 셰이더와 같은 값 (법선 버퍼 B = 투과 세기)

// ── 잎 확산 투과 (디퍼드 셰이더는 그대로 두고 노말로 표현) ──────────
//  디퍼드 조명은 h(x) = ((x+1)/2)^2 (x = N·L). 해 반대쪽(x < 0)에서
//  목표 밝기 T = h(x) + k·투과율·(-x) 가 나오도록 x' = 2√T − 1 을 구하고,
//  방위(L 에 수직인 성분)는 유지한 채 N·L = x' 이 되게 노말을 해 쪽으로 돌린다.
//  해가 비추는 쪽(x ≥ 0)은 바뀌지 않는다. 결과: 디퍼드 출력 = 기존 조명 + 확산 투과 (정확히).
const float LEAF_DIFFUSE_TRANS = 0.3;   // k: 뒷면으로 빠져나오는 빛의 비율 (0 = 끔)

vec3 ApplyLeafTransmission(vec3 N, vec3 L, float trans)
{
    float x = dot(N, L);
    if (x >= 0.0) return N;

    float h  = (x + 1.0) * 0.5;
    h *= h;
    float T  = min(h + LEAF_DIFFUSE_TRANS * trans * (-x), 1.0);
    float x2 = 2.0 * sqrt(T) - 1.0;                     // h(x2) = T

    vec3  perp = N - x * L;                             // L 에 수직인 성분
    float pl   = length(perp);
    vec3  P    = pl > 1e-4 ? perp / pl
               : (abs(L.z) < 0.9 ? normalize(cross(L, vec3(0.0, 0.0, 1.0))) : vec3(1.0, 0.0, 0.0));
    return x2 * L + sqrt(max(1.0 - x2 * x2, 0.0)) * P;
}

layout(location = 0) out vec4  gAlbedo;
layout(location = 1) out vec4  gNormal;
layout(location = 2) out float gDepth;

vec2 AtlasUV(ivec2 frame, vec2 localUV)
{
    return (vec2(frame) + clamp(localUV, 0.0, 1.0)) / vec2(float(uYawCount), float(uPitchCount));
}

float InCell(vec2 uv)
{
    return (uv.x >= 0.0 && uv.x <= 1.0 && uv.y >= 0.0 && uv.y <= 1.0) ? 1.0 : 0.0;
}

void Accumulate(ivec2 frame, vec2 localUV, float w,
                inout vec3 colorSum, inout vec3 normalSum, inout float alphaSum)
{
    // 조건문 없이 항상 샘플 (텍스처 미분 = 밉 선택이 2×2 픽셀 묶음에서 어긋나지 않게)
    w *= InCell(localUV);

    vec3  uvw = vec3(AtlasUV(frame, localUV), float(vLayer));
    vec4  c   = texture(uImpAlbedo, uvw);
    vec3  n   = texture(uImpNormal, uvw).rgb * 2.0 - 1.0;
    float a   = c.a * w;

    colorSum  += c.rgb * a;
    normalSum += n * a;
    alphaSum  += a;
}

void main()
{
    if (vLayer < 0) discard;

    vec3  colorSum = vec3(0.0), normalSum = vec3(0.0);
    float alphaSum = 0.0;
    Accumulate(vFrame01.xy, vUV01.xy, vWeights.x, colorSum, normalSum, alphaSum);
    Accumulate(vFrame01.zw, vUV01.zw, vWeights.y, colorSum, normalSum, alphaSum);
    Accumulate(vFrame23.xy, vUV23.xy, vWeights.z, colorSum, normalSum, alphaSum);
    Accumulate(vFrame23.zw, vUV23.zw, vWeights.w, colorSum, normalSum, alphaSum);

    // ── 알파: 멀어질수록(밉 레벨↑) 키워서 사라지지 않게 (잎 셰이더와 같은 방식) ──
    float mip   = textureQueryLod(uImpAlbedo, AtlasUV(vFrame01.xy, vUV01.xy)).x;
    float alpha = alphaSum * (1.0 + max(mip, 0.0) * uMipAlphaScale);
    if (alphaSum <= 1e-4) discard;
    if (alpha < vAlphaCutoff) discard;

    vec3 baseColor = colorSum / alphaSum;
    baseColor = mix(baseColor, vTint.rgb, vTint.a);

    // ── 법선: 모델 공간 → 월드 (Z회전) ──────────────────────
    vec3 nM = normalSum / alphaSum;
    vec3 N  = vec3(vRot.x * nM.x - vRot.y * nM.y,
                   vRot.y * nM.x + vRot.x * nM.y,
                   nM.z);
    N = dot(N, N) > 1e-8 ? normalize(N) : vec3(0.0, 0.0, 1.0);
    float crownLight = GetCrownLight(N, normalize(uSunDir));               // 섀도맵에 나무가 없는 거리에서 디퍼드가 쓴다
    N = ApplyLeafTransmission(N, normalize(uSunDir), LEAF_TRANSLUCENCY);   // 잎 셰이더와 같은 투과

    gAlbedo = vec4(baseColor, crownLight);
    gNormal = GBufPackNormal(N, GM_FOLIAGE, LEAF_TRANSLUCENCY);
    gDepth  = clamp(GBufEncodeDepth((uView * vec4(vWorldPos, 1.0)).z), 0.0, 1.0);
}