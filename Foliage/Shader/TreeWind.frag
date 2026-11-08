#version 330 core

in vec3  vWorldNormal;
in vec3  vWorldPos;
in float vIsLeaf;

uniform vec3 uSunDir;   // 태양 방향 (단위벡터)

out vec4 fragColor;

void main()
{
    vec3 N = normalize(vWorldNormal);
    if (!gl_FrontFacing) N = -N;          // 잎 뒷면도 올바르게 조명
    vec3 L = normalize(uSunDir);

    float diff  = max(dot(N, L), 0.0);
    float light = 0.25 + diff * 0.75;

    vec3 trunkColor = vec3(0.45, 0.30, 0.15);
    vec3 leafColor  = vec3(0.18, 0.52, 0.12);
    vec3 baseColor  = mix(trunkColor, leafColor, step(0.5, vIsLeaf));

    fragColor = vec4(baseColor * light, 1.0);
}
