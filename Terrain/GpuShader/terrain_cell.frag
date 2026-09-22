#version 430 core

layout(location = 0) out vec4 fragColor;

in GEOM_OUT {
    flat float debugValue;
    flat int   cellId;
} frag_in;

uniform float uAlpha = 0.4;

// 셀 ID → 고유 색상 (황금비 해시)
vec3 IdToColor(int id)
{
    float r = fract(float(id) * 0.6180339887);
    float g = fract(float(id) * 0.4142135623);
    float b = fract(float(id) * 0.7320508075);
    // 너무 어두워지지 않도록 최소 밝기 보장
    return clamp(vec3(r, g, b), 0.3, 1.0);
}

void main()
{
    float v = frag_in.debugValue;

    vec3 baseColor;

    // invalid / 미바인딩은 고정 색으로 표시
    if (v < -1.5)      baseColor = vec3(1.0, 0.0, 1.0);  // 마젠타 : HiZ 미바인딩
    else if (v < -0.5) baseColor = vec3(1.0, 0.0, 0.0);  // 빨강   : invalid
    else
    {
        // 정상 셀은 ID 기반 고유 색상에 HiZ 상태로 명암 조절
        vec3 idColor = IdToColor(frag_in.cellId);

        if (v < 0.5)        // HiZ 컬링 대상: 어둡게
            baseColor = idColor * 0.4;
        else if (v < 1.5)   // HiZ 통과: 원색
            baseColor = idColor;
        else                // HiZ OFF: 살짝 노란 틴트
            baseColor = mix(idColor, vec3(1.0, 1.0, 0.0), 0.3);
    }

    fragColor = vec4(baseColor, uAlpha);
}
