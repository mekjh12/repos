#version 430 core

// =====================================================================
//  TreeShadowLeaf.frag — 섀도맵 깊이 전용 (잎, 알파 테스트)
//  TreeWindInstanced.frag 와 같은 알파 식 (밉 보정 포함) → 화면의 잎 모양과 그림자 모양이 같다.
//  색·법선은 쓰지 않는다.
// =====================================================================

in vec2 vTexCoord;
flat in int   vLayer;
flat in float vAlphaCutoff;

layout(binding = 1) uniform sampler2DArray uLeafTex;   // 텍스처 유닛 1

uniform float uMipAlphaScale;

void main()
{
    if (vLayer < 0) return;   // 텍스처 없음 → 화면 패스와 같이 알파 1 (그림)

    float a   = texture(uLeafTex, vec3(vTexCoord, float(vLayer))).a;
    float mip = textureQueryLod(uLeafTex, vTexCoord).x;
    a *= 1.0 + max(mip, 0.0) * uMipAlphaScale;
    if (a < vAlphaCutoff) discard;
}