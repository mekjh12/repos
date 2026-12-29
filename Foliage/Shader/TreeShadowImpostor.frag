#version 430 core

// =====================================================================
//  TreeShadowImpostor.frag — 섀도맵 깊이 전용 (먼 나무, 해를 향해 세운 판)
//  TreeImpostor.frag 와 같은 알파 식 → 화면의 나무와 그림자의 모양이 같다.
//  색·법선은 쓰지 않는다. 정점 셰이더는 TreeImpostor.vert 를 함께 쓴다.
// =====================================================================

in vec4 vUV01;
in vec4 vUV23;
flat in ivec4 vFrame01;
flat in ivec4 vFrame23;
flat in vec4  vWeights;
flat in int   vLayer;
flat in float vAlphaCutoff;

layout(binding = 2) uniform sampler2DArray uImpAlbedo;        // 텍스처 유닛 2: 기본색 + 덮임 (BC3)

uniform int   uYawCount;
uniform int   uPitchCount;
uniform float uMipAlphaScale;

vec2 AtlasUV(ivec2 frame, vec2 localUV)
{
    return (vec2(frame) + clamp(localUV, 0.0, 1.0)) / vec2(float(uYawCount), float(uPitchCount));
}

// 칸 하나의 덮임. 칸 밖은 0 이다
float GetCover(ivec2 frame, vec2 localUV)
{
    float a = texture(uImpAlbedo, vec3(AtlasUV(frame, localUV), float(vLayer))).a;
    return all(greaterThanEqual(localUV, vec2(0.0))) && all(lessThanEqual(localUV, vec2(1.0))) ? a : 0.0;
}

void main()
{
    if (vLayer < 0) discard;

    float a = GetCover(vFrame01.xy, vUV01.xy) * vWeights.x
            + GetCover(vFrame01.zw, vUV01.zw) * vWeights.y
            + GetCover(vFrame23.xy, vUV23.xy) * vWeights.z
            + GetCover(vFrame23.zw, vUV23.zw) * vWeights.w;
    float mip = textureQueryLod(uImpAlbedo, AtlasUV(vFrame01.xy, vUV01.xy)).x;
    if (a * (1.0 + max(mip, 0.0) * uMipAlphaScale) < vAlphaCutoff) discard;
}
