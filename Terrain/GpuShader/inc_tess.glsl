//? #version 450 core

#ifndef INC_TESS_GLSL
#define INC_TESS_GLSL

uniform float uTessMin;     //= 1.0;
uniform float uTessMax;     //= 8.0;
uniform float uTessDistMin; //= 4000.0;    // 이 거리 이내는 최대 레벨
uniform float uTessDistMax; //= 30000.0;   // 이 거리 이상은 최소 레벨


// 엣지 레벨: 엣지 양 끝점만으로 계산 → 인접 패치가 같은 값을 얻음 (균열 방지)
float EdgeLevel(vec2 a, vec2 b, vec3 camPos)
{
    float d   = distance((a + b) * 0.5, camPos.xy);
    float t   = clamp((d - uTessDistMin) / (uTessDistMax - uTessDistMin), 0.0, 1.0);
    float lvl = mix(uTessMax, uTessMin, t);
    return exp2(floor(log2(lvl) + 0.5));   // 2의 거듭제곱으로 스냅
}

// 거리 → 2의 거듭제곱으로 스냅
float snapToPow2(float t)
{
    if (t <=   1.0) return   1.0;
    if (t <=   2.0) return   2.0;
    if (t <=   4.0) return   4.0;
    if (t <=   8.0) return   8.0;
    if (t <=  16.0) return  16.0;
    if (t <=  32.0) return  32.0;
    if (t <=  64.0) return  64.0;
    if (t <= 128.0) return 128.0;
    return 256.0;
}

#endif
