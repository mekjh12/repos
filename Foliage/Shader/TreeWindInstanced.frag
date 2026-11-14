#version 430 core

// =====================================================================
//  TreeWindInstanced.frag — 숲 잎 버킷 (알파 테스트)
//
//  - 블렌딩 없이 알파 테스트 + 깊이 쓰기 → 정렬 불필요
//  - 밉 레벨이 올라갈수록 알파를 키워서, 멀리 있는 잎이 사라지지 않게 보정
//  - MSAA 가 있으면 Alpha-to-Coverage: 컷오프 경계를 1픽셀 폭으로 날카롭게 만든 뒤
//    알파를 커버리지로 넘겨 가장자리를 부드럽게
//  - 조명은 TreeWind.frag 와 동일
// =====================================================================

in vec3  vWorldNormal;
in vec3  vWorldPos;
in vec2  vTexCoord;
flat in int   vLayer;
flat in float vAlphaCutoff;
flat in vec4  vTint;            // LOD 디버그 색 (a = 0 이면 원래 색)

layout(binding = 1) uniform sampler2DArray uLeafTex;   // 텍스처 유닛 1

uniform vec3  uSunDir;
uniform int   uAlphaToCoverage;    // 1 = A2C 사용 (MSAA 필요)
uniform float uMipAlphaScale;      // 밉 레벨 하나당 알파 증가율

out vec4 fragColor;

void main()
{
    vec3 N = normalize(vWorldNormal);
    if (!gl_FrontFacing) N = -N;          // 잎 뒷면도 올바르게 조명
    vec3 L = normalize(uSunDir);

    float diff  = max(dot(N, L), 0.0);
    float light = 0.25 + diff * 0.75;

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
    baseColor = mix(baseColor, vTint.rgb, vTint.a);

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
