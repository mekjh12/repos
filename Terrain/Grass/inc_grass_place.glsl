//? #version 450 core
// ══════════════════════════════════════════════════════════════
//  inc_grass_place.glsl — 어디에 어떤 풀밭이 있는가. 포기를 심는 셰이더와 지형 셰이더가 함께 쓴다
//
//  같은 자리에서 같은 값이 나와야, 포기가 사라지는 100 m 밖에서도 억새밭이 땅의 색으로 이어진다
//    plant_place.comp                    : 억새와 잡초를 심는 자리
//    terrain_near.frag, terrain_mid.frag : 억새밭의 땅색
//    plant.frag                          : 뿌리가 물려받는 땅색
//  ! 값은 이 파일의 기본값만 바꾼다. 한 셰이더에만 유니폼으로 다른 값을 올리면 풀과 땅색이 어긋난다
// ══════════════════════════════════════════════════════════════
#ifndef INC_GRASS_PLACE_GLSL
#define INC_GRASS_PLACE_GLSL

#include "./../Grass/inc_grass_noise.glsl"      // GNoise()

uniform float uFieldScale   = 0.0065;       // 억새밭 무늬의 주파수 (1/m). 작을수록 밭이 크다
uniform float uFieldAmount  = 0.62;         // 이보다 큰 무늬에서 밭이 된다. 작을수록 밭이 많다
uniform float uFieldHill    = 0.06;         // 완만한 비탈에서 밭이 더 잘 생기는 정도

uniform vec3  uFieldNear  = vec3(1.34, 1.00, 1.30);     // 가까운 억새밭의 땅. 풀밭 색에 곱한다 (포기 사이로 보이는 마른 풀)
uniform vec3  uFieldFar   = vec3(1.75, 1.10, 2.35);     // 포기가 사라진 먼 억새밭의 땅. 잎과 이삭을 멀리서 본 색이다
uniform vec2  uFieldBlend = vec2(40.0, 100.0);          // 가까운 색에서 먼 색으로 넘어가는 거리 (m). 포기가 가라앉는 거리에 맞춘다

// 억새밭인 정도 (0 ~ 1). tangent = 땅의 기울기 (올라간 높이 / 간 거리)
float GetFieldShare(vec2 xy, float tangent)
{
    float hill  = smoothstep(0.05, 0.25, tangent) * (1.0 - smoothstep(0.70, 1.0, tangent));
    float broad = GNoise(xy * uFieldScale + 3.1) * 0.65 + hill * uFieldHill;
    if (broad + 0.35 <= uFieldAmount - 0.03) return 0.0;        // 잔 무늬가 가장 커도 밭이 되지 않는다
    return smoothstep(uFieldAmount - 0.03, uFieldAmount + 0.05, broad + GNoise(xy * uFieldScale * 3.4 + 7.9) * 0.35);
}

// 풀밭 색에 곱하는 값. 밭이 아니면 1. eyeDistance = 카메라까지의 거리 (m)
vec3 GetFieldTint(float field, vec2 xy, float eyeDistance)
{
    if (field <= 0.0) return vec3(1.0);

    float far    = smoothstep(uFieldBlend.x, uFieldBlend.y, eyeDistance);
    float mottle = far > 0.0 ? 1.0 + (GNoise(xy * 0.16 + 1.7) - 0.5) * 0.36 * far : 1.0;       // 모여 난 곳과 성긴 곳의 얼룩 (평균 1)
    return mix(vec3(1.0), mix(uFieldNear, uFieldFar, far) * mottle, field);
}

#endif