// ══════════════════════════════════════════════════════════════
//  inc_grass_turf.glsl — 가까운 땅에 깔리는 풀 무늬
//
//  풀밭 색(inc_grass_density.glsl)이 칠해지는 곳에 잔풀의 그림을 입힌다. 포기 사이의 빈틈을 이것이 채운다
//    - 색 그림은 "평균에서 몇 배인가"를 담는다 (0.5 = 1배). 멀어져 밉이 거칠어지면 저절로 1배가 되어 풀밭 색만 남는다
//      그래서 중거리 지형과의 이음새나 거리의 경계가 생기지 않는다
//    - 높이로 섞는다. 풀이 옅은 곳에서는 낮은 틈부터 흙이 드러난다
//    - 크기와 방향이 다른 두 벌을 섞어 반복을 숨긴다
//
//  그림: Res/Grass/turf_color.png (RGB = 배율, A = 높이), turf_normal.png (R = +x, G = +y, B = 위). 그림의 위쪽이 +y
//  C#  : GrassTurfTexture, NearTerrainRenderer
// ══════════════════════════════════════════════════════════════
#ifndef INC_GRASS_TURF_GLSL
#define INC_GRASS_TURF_GLSL

#include "./../Grass/inc_grass_noise.glsl"      // GNoise()

uniform uvec2 uTurfColorHandle;             // 색과 높이. 0 이면 무늬를 그리지 않는다
uniform uvec2 uTurfNormalHandle;            // 법선
uniform float uTurfContrast = 0.85;         // 색 무늬의 세기 (0 = 색만, 1 = 그림 그대로)
uniform float uTurfNormalStrength = 0.8;    // 법선의 세기

// 자리는 존 안의 미터로 준다. 월드 좌표를 그대로 나누면 원점에서 먼 곳에서 float 가 모자라 무늬가 뭉개진다
// ! 존(256 m)의 경계에서 이어지려면 256 이 한 변의 정수 배여야 한다. 둘째 벌은 돌린 뒤에도 그래야 하므로 3:4:5 로 돌린다
const float TURF_SIZE_A  = 2.0;             // 첫째 벌의 한 변 (m)
const float TURF_SIZE_B  = 51.2 / 17.0;     // 둘째 벌의 한 변 (m, 약 3.01)
const vec2  TURF_TURN_B  = vec2(0.6, 0.8);  // 둘째 벌을 돌린 방향 (cos, sin)
const float TURF_FADE    = 38.0;            // 이 거리부터 무늬를 빼고 (m)
const float TURF_FAR     = 60.0;            // 여기서 읽기를 멈춘다. 그림이 이미 거의 고른 색이라 표가 나지 않는다
const float TURF_BLEND   = 1.5;             // 높이로 섞는 세기

// 풀 무늬 한 점
struct GrassTurf
{
    vec3  ratio;    // 풀밭 색에 곱하는 값 (평균 1)
    float height;   // 높이 (0 ~ 1, 평균 0.5)
    vec2  slope;    // 법선의 xy
};

GrassTurf FlatTurf()
{
    return GrassTurf(vec3(1.0), 0.5, vec2(0.0));
}

// 무늬를 얼마나 보일 것인가 (0 ~ 1). eyeDistance = 카메라까지의 거리 (m)
float GetTurfDetail(float eyeDistance)
{
    return uTurfColorHandle.x == 0u && uTurfColorHandle.y == 0u ? 0.0 : 1.0 - smoothstep(TURF_FADE, TURF_FAR, eyeDistance);
}

// place = 존 안의 자리 (m), xy = 월드 위치, dx, dy = place 의 화면 미분 (분기 밖에서 구한 것), detail = GetTurfDetail
GrassTurf SampleTurf(vec2 place, vec2 xy, vec2 dx, vec2 dy, float detail)
{
    sampler2D colorMap  = sampler2D(uTurfColorHandle);
    sampler2D normalMap = sampler2D(uTurfNormalHandle);

    // 그림의 위쪽(첫 줄)이 +y 이므로 v 를 뒤집는다
    const vec2 FLIP = vec2(1.0, -1.0);
    vec2 uvA = place * FLIP / TURF_SIZE_A;
    vec4 a   = textureGrad(colorMap, uvA, dx * FLIP / TURF_SIZE_A, dy * FLIP / TURF_SIZE_A);
    vec2 nA  = textureGrad(normalMap, uvA, dx * FLIP / TURF_SIZE_A, dy * FLIP / TURF_SIZE_A).xy * 2.0 - 1.0;

    mat2 turn = mat2(TURF_TURN_B.x, -TURF_TURN_B.y, TURF_TURN_B.y, TURF_TURN_B.x);      // 월드 -> 둘째 벌
    vec2 uvB  = (turn * place) * FLIP / TURF_SIZE_B + vec2(0.37, 0.71);
    vec2 dxB  = (turn * dx) * FLIP / TURF_SIZE_B;
    vec2 dyB  = (turn * dy) * FLIP / TURF_SIZE_B;
    vec4 b    = textureGrad(colorMap, uvB, dxB, dyB);
    vec2 nB   = (textureGrad(normalMap, uvB, dxB, dyB).xy * 2.0 - 1.0) * turn;          // 뒤에서 곱하면 거꾸로 돌린다

    // 얼룩마다 다른 벌이 나온다. 경계에서는 높은 쪽 잎이 앞선다
    float w = smoothstep(0.30, 0.70, GNoise(xy * 0.41 + 5.7));
    w = clamp(w + (b.a - a.a) * 4.0 * w * (1.0 - w), 0.0, 1.0);

    vec3 ratio = mix(a.rgb, b.rgb, w) * 2.0;
    float patchTone = (GNoise(xy * 0.23 + 9.1) * 0.6 + GNoise(xy * 0.71 + 3.3) * 0.4 - 0.5) * 2.0;   // 마른 곳과 푸른 곳 (평균 0)
    ratio *= 1.0 + patchTone * vec3(0.30, 0.06, 0.04);

    GrassTurf turf;
    turf.ratio  = mix(vec3(1.0), ratio, uTurfContrast * detail);
    turf.height = mix(0.5, mix(a.a, b.a, w), detail);
    turf.slope  = mix(nA, nB, w) * detail;
    return turf;
}

// 풀이 덮은 정도에 높이를 더한다. 높이가 평균이면 그대로이다
float BlendTurfCover(float cover, float height)
{
    return clamp(cover + (height - 0.5) * 2.0 * TURF_BLEND * min(cover, 1.0 - cover), 0.0, 1.0);
}

// 무늬의 기울기만큼 땅의 법선을 눕힌다. amount = 풀이 드러난 정도 (0 ~ 1)
vec3 ApplyTurfNormal(vec3 normal, vec2 slope, float amount)
{
    return normalize(normal + vec3(slope * uTurfNormalStrength * amount, 0.0));
}

#endif