#version 430 core

// =====================================================================
//  TreeWindInstanced.frag — 숲 잎 버킷 (알파 테스트) → G버퍼
//
//  - 블렌딩 없이 알파 테스트 + 깊이 쓰기 → 정렬 불필요
//  - 밉 레벨이 올라갈수록 알파를 키워서, 멀리 있는 잎이 사라지지 않게 보정
//  - 잎 뒷면은 법선을 뒤집어 쓴다 (양면 잎)
//  - 그 법선을 수관 구형 노말(수관 중심 → 잎)과 섞는다: 앞/뒷면과 무관하게 수관이 덩어리로 음영지게
//  - 해 반대쪽은 확산 투과만큼 노말을 해 쪽으로 돌린다 (ApplyLeafTransmission)
//  - 조명은 디퍼드 셰이더가 한다. 레이아웃은 TreeWindInstancedBark.frag 설명 참고.
//  - 셰이딩 모델 GM_FOLIAGE, 모델별 값(B) = 투과 세기 → 디퍼드가 역광 투과광을 더한다 (풀과 같은 규칙)
//  - Alpha-to-Coverage 는 쓰지 않는다: G버퍼가 MSAA 가 아니다.
//  - 블렌딩은 꺼져 있어야 한다 (법선 버퍼 A = 셰이딩 모델이라 섞이면 깨진다).
// =====================================================================

#include "./../../Shader/DeferredShader/inc_gbuffer.glsl"
#include "inc_crown_light.glsl"

in vec3  vWorldNormal;
in vec3  vWorldPos;
in vec3  vCrownVec;             // (월드 위치 − 수관 중심) / 수관 반지름
in vec2  vTexCoord;
flat in int   vLayer;
flat in float vAlphaCutoff;
flat in vec4  vTint;            // LOD 디버그 색 (a = 0 이면 원래 색)

layout(binding = 1) uniform sampler2DArray uLeafTex;   // 텍스처 유닛 1

uniform float uMipAlphaScale;      // 밉 레벨 하나당 알파 증가율
uniform vec3  uSunDir;                  // 해를 향하는 방향 (디퍼드 lighting.lightDirection 과 같은 값)
uniform mat4 uView;                     // 뷰 행렬 (선형 깊이용, 엔진 뷰는 +Z 전방)

const float CROWN_NORMAL_BLEND = 0.7;  // 0 = 잎 면 노말만, 1 = 수관 구형 노말만
const float LEAF_TRANSLUCENCY = 0.6;   // 투과 세기 → 법선 버퍼 B (디퍼드의 식생 역광 투과광)
const float CROWN_AO_MIN = 0.95;   // ← 추가 (튜닝 가능)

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

void main()
{
    vec3  baseColor;
    float alpha;
    if (vLayer >= 0)
    {
        vec4 texel = texture(uLeafTex, vec3(vTexCoord, float(vLayer)));
        float mip  = textureQueryLod(uLeafTex, vTexCoord).x;
        baseColor  = texel.rgb;
        alpha      = texel.a * (1.0 + max(mip, 0.0) * uMipAlphaScale);
    }
    else
    {
        baseColor = vec3(0.18, 0.52, 0.12);   // 텍스처 없을 때 단색
        alpha     = 1.0;
    }
    if (alpha < vAlphaCutoff) discard;

    // 변경: 첫 번째 tint 적용 삭제 (AO 뒤의 두 번째 tint 만 사용)
    // 수관 내부 AO
    float ao = mix(CROWN_AO_MIN, 1.0, clamp(length(vCrownVec), 0.0, 1.0));
    baseColor *= ao;                // ← 추가 (tint 적용 전)

    baseColor = mix(baseColor, vTint.rgb, vTint.a);

    vec3 N = normalize(vWorldNormal);
    if (!gl_FrontFacing) N = -N;          // 잎 뒷면 → 보이는 면 기준

    // 수관 구형 노말과 섞기 (중심 근처는 방향이 불안정하니 위쪽으로 대체)
    float cl = length(vCrownVec);
    vec3  Ns = cl > 1e-3 ? vCrownVec / cl : vec3(0.0, 0.0, 1.0);
    vec3  Nm = mix(N, Ns, CROWN_NORMAL_BLEND);
    float ml = length(Nm);
    N = ml > 1e-3 ? Nm / ml : Ns;         // 둘이 정반대면 구형 노말

    float crownLight = GetCrownLight(N, normalize(uSunDir));               // 섀도맵에 나무가 없는 거리에서 디퍼드가 쓴다
    N = ApplyLeafTransmission(N, normalize(uSunDir), LEAF_TRANSLUCENCY);

    gAlbedo = vec4(baseColor, crownLight);
    gNormal = GBufPackNormal(N, GM_FOLIAGE, LEAF_TRANSLUCENCY);
    gDepth  = clamp(GBufEncodeDepth((uView * vec4(vWorldPos, 1.0)).z), 0.0, 1.0);
}