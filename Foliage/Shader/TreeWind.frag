#version 330 core

in vec3  vWorldNormal;
in vec3  vWorldPos;
in float vIsLeaf;
in vec2  vTexCoord;

uniform vec3      uSunDir;   // 태양 방향 (단위벡터)
uniform sampler2D uTex;      // 줄기 or 잎 텍스처 (슬롯 0)
uniform int       uUseTex;   // 1 = 텍스처 사용, 0 = 단색 fallback

out vec4 fragColor;

void main()
{
    vec3 N = normalize(vWorldNormal);
    if (!gl_FrontFacing) N = -N;          // 잎 뒷면도 올바르게 조명
    vec3 L = normalize(uSunDir);

    float diff  = max(dot(N, L), 0.0);
    float light = 0.25 + diff * 0.75;

    // ── 베이스 컬러 ────────────────────────────────────────────
    vec4 baseColor;
    if (uUseTex == 1)
    {
        baseColor = texture(uTex, vTexCoord);
        // 잎 알파 컷아웃: 반투명 픽셀 버림
        if (vIsLeaf > 0.5 && baseColor.a < 0.15)
            discard;
    }
    else
    {
        // 텍스처 없을 때 단색 fallback
        vec3 trunkColor = vec3(0.45, 0.30, 0.15);
        vec3 leafColor  = vec3(0.18, 0.52, 0.12);
        baseColor = vec4(mix(trunkColor, leafColor, step(0.5, vIsLeaf)), 1.0);
    }

    fragColor = vec4(baseColor.rgb * light, baseColor.a);
}
