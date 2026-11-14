#version 430 core

// =====================================================================
//  TreeImpostor.frag — 숲 LOD3 임포스터
//
//  4칸을 이중선형 가중치로 섞는다. 색·법선은 알파로 가중 평균 (투명 부분의 색이 섞이지 않게).
//  칸 밖(uv < 0 또는 > 1)은 그 칸의 기여를 0 으로.
//  법선 = 모델 공간 → 인스턴스 Z회전 → 월드. 조명 공식은 숲 셰이더와 같다.
//  알파: 잎 셰이더와 같이 밉 알파 보정 + 알파 테스트 / Alpha-to-Coverage.
// =====================================================================

in vec4 vUV01;
in vec4 vUV23;
flat in ivec4 vFrame01;
flat in ivec4 vFrame23;
flat in vec4  vWeights;
flat in int   vLayer;
flat in vec2  vRot;
flat in float vAlphaCutoff;
flat in vec4  vTint;

layout(binding = 2) uniform sampler2DArray uImpAlbedo;        // 텍스처 유닛 2: 기본색 + 덮임
layout(binding = 3) uniform sampler2DArray uImpNormalDepth;   // 텍스처 유닛 3: 법선 + 깊이

uniform int   uYawCount;
uniform int   uPitchCount;
uniform vec3  uSunDir;
uniform int   uAlphaToCoverage;
uniform float uMipAlphaScale;

out vec4 fragColor;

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
    vec3  n   = texture(uImpNormalDepth, uvw).rgb * 2.0 - 1.0;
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

    vec3 baseColor = colorSum / alphaSum;
    baseColor = mix(baseColor, vTint.rgb, vTint.a);

    // ── 조명: 모델 공간 법선 → 월드 (Z회전) ──────────────────
    vec3 nM = normalSum / alphaSum;
    vec3 N  = vec3(vRot.x * nM.x - vRot.y * nM.y,
                   vRot.y * nM.x + vRot.x * nM.y,
                   nM.z);
    N = dot(N, N) > 1e-8 ? normalize(N) : vec3(0.0, 0.0, 1.0);
    float diff  = max(dot(N, normalize(uSunDir)), 0.0);
    float light = 0.25 + diff * 0.75;

    if (uAlphaToCoverage == 1)
    {
        alpha = (alpha - vAlphaCutoff) / max(fwidth(alpha), 1e-4) + 0.5;
        if (alpha <= 0.0) discard;
        fragColor = vec4(baseColor * light, clamp(alpha, 0.0, 1.0));
    }
    else
    {
        if (alpha < vAlphaCutoff) discard;
        fragColor = vec4(baseColor * light, 1.0);
    }
}
