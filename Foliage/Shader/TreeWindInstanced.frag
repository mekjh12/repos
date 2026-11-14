#version 430 core

// =====================================================================
//  TreeWindInstanced.frag — 숲 잎 버킷 (알파 테스트) → G버퍼
//
//  - 블렌딩 없이 알파 테스트 + 깊이 쓰기 → 정렬 불필요
//  - 밉 레벨이 올라갈수록 알파를 키워서, 멀리 있는 잎이 사라지지 않게 보정
//  - 잎 뒷면은 법선을 뒤집어 쓴다 (양면 잎)
//  - 조명은 디퍼드 셰이더가 한다. 레이아웃은 TreeWindInstancedBark.frag 설명 참고.
//  - Alpha-to-Coverage 는 쓰지 않는다: MRT 에서 A2C 는 location 0 의 알파를 덮임으로 쓰는데
//    그 자리는 금속도라 맞지 않는다 (G버퍼도 MSAA 가 아니다).
// =====================================================================

in vec3  vWorldNormal;
in vec3  vWorldPos;
in vec2  vTexCoord;
flat in int   vLayer;
flat in float vAlphaCutoff;
flat in vec4  vTint;            // LOD 디버그 색 (a = 0 이면 원래 색)

layout(binding = 1) uniform sampler2DArray uLeafTex;   // 텍스처 유닛 1

uniform float uMipAlphaScale;      // 밉 레벨 하나당 알파 증가율
uniform mat4 uView;                     // 뷰 행렬 (선형 깊이용)
const float MAX_DEPTH = 10000.0;        // terrain_depth.frag 와 반드시 같은 값

const float LEAF_TRANSLUCENCY = 0.6;   // 법선 w = 2 + 투과율 (디퍼드의 식생 투과광, 지금은 꺼져 있음)

layout(location = 0) out vec4  gAlbedo;
layout(location = 1) out vec4  gPosition;
layout(location = 2) out vec4  gNormal;
layout(location = 3) out float gDepth;
layout(location = 4) out vec4  gStructure;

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

    baseColor = mix(baseColor, vTint.rgb, vTint.a);

    vec3 N = normalize(vWorldNormal);
    if (!gl_FrontFacing) N = -N;          // 잎 뒷면

    gAlbedo      = vec4(baseColor, 0.0);
    gPosition    = vec4(vWorldPos, 1.0);
    gNormal      = vec4(N, 2.0 + LEAF_TRANSLUCENCY);
    gDepth       = clamp((uView * vec4(vWorldPos, 1.0)).z / MAX_DEPTH, 0.0, 1.0);
    gStructure   = vec4(0.0);
}