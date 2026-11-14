#version 430 core

// =====================================================================
//  TreeWindInstancedBark.frag — 숲 줄기 버킷 (불투명)
//  discard 가 없으므로 early-Z 가 그대로 동작한다.
//  조명은 TreeWind.frag 와 동일.
// =====================================================================

in vec3  vWorldNormal;
in vec3  vWorldPos;
in vec2  vTexCoord;
flat in int   vLayer;
flat in float vAlphaCutoff;

layout(binding = 0) uniform sampler2DArray uBarkTex;   // 텍스처 유닛 0

uniform vec3 uSunDir;

out vec4 fragColor;

void main()
{
    vec3 N = normalize(vWorldNormal);
    if (!gl_FrontFacing) N = -N;
    vec3 L = normalize(uSunDir);

    float diff  = max(dot(N, L), 0.0);
    float light = 0.25 + diff * 0.75;

    vec3 baseColor = (vLayer >= 0)
        ? texture(uBarkTex, vec3(vTexCoord, float(vLayer))).rgb
        : vec3(0.45, 0.30, 0.15);                   // 텍스처 없을 때 단색

    fragColor = vec4(baseColor * light, 1.0);
}
