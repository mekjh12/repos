//? #version 450 core

#ifndef INC_NOISE
#define INC_NOISE

// ValueNoise - 2D 값 노이즈
// 4개 격자 꼭짓점의 해시값을 smoothstep 보간하여 [0,1] 스칼라 반환
float ValueNoise(vec2 p)
{
    vec2 i = floor(p);   // 격자 셀 정수 좌표
    vec2 f = fract(p);   // 셀 내 로컬 좌표 [0,1]

    // 각 꼭짓점 해시 (sin×매직넘버 후 fract → 의사난수)
    float a = fract(sin(dot(i,              vec2(127.1, 311.7))) * 43758.5453); // (0,0)
    float b = fract(sin(dot(i + vec2(1, 0), vec2(127.1, 311.7))) * 43758.5453); // (1,0)
    float c = fract(sin(dot(i + vec2(0, 1), vec2(127.1, 311.7))) * 43758.5453); // (0,1)
    float d = fract(sin(dot(i + vec2(1, 1), vec2(127.1, 311.7))) * 43758.5453); // (1,1)

    vec2 u = f * f * (3.0 - 2.0 * f);  // smoothstep : 격자 경계 이음매 제거

    // X 보간 후 Y 보간 (쌍선형)
    return mix(mix(a, b, u.x),
               mix(c, d, u.x), u.y);
}

float hash21(vec2 p)
{
    return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453123);
}

/// 2D 값 노이즈 (Hermite 보간).
float noise2d(vec2 p)
{
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash21(i),                  hash21(i + vec2(1.0, 0.0)), f.x),
               mix(hash21(i + vec2(0.0, 1.0)), hash21(i + vec2(1.0, 1.0)), f.x), f.y);
}

// ── 2옥타브 fbm (중심 0, 범위 약 ±0.5) ────────────────────────
// fineRatio : 고주파 옥타브 비중 (0 = 큰 굴곡만, 0.5 권장 상한)
float Fbm2Signed(vec2 p, float fineRatio)
{
    float lo = noise2d(p)                           - 0.5;
    float hi = noise2d(p * 4.13 + vec2(37.2, 11.7)) - 0.5;
    return mix(lo, hi, clamp(fineRatio, 0.0, 1.0));
}

#endif // INC_NOISE