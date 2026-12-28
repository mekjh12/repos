// ══════════════════════════════════════════════════════════════
//  inc_yard_ground.glsl — 마당과 고샅의 다져진 흙바닥
//
//  마당 마스크(ZoneStreamer.YardMask.cs, 1 m 간격)를 지형과 풀이 같은 식으로 읽는다
//    - 가장자리를 노이즈로 흔들어, 1 m 격자가 아니라 풀이 들쭉날쭉 먹어 들어온 것처럼 보이게 한다
//    - 지형(terrain_near.frag)은 이 값만큼 흙색으로 덮고, 풀(plant_place.comp)은 이 값만큼 나지 않는다
// ══════════════════════════════════════════════════════════════
#ifndef INC_YARD_GROUND_GLSL
#define INC_YARD_GROUND_GLSL

#include "./../Grass/inc_grass_noise.glsl"      // GNoise()

const vec3  YARD_SOIL_LIGHT = vec3(0.48, 0.39, 0.28);   // 볕에 마른, 많이 밟은 흙
const vec3  YARD_SOIL_DARK  = vec3(0.41, 0.33, 0.235);   // 덜 밟은 흙
const float YARD_DETAIL_FAR = 40.0;                     // 잔 무늬가 사라지는 거리 (m)

// 흙이 드러난 정도 (0~1). mask = 마스크 값, xy = 월드 위치
float YardWeight(float mask, vec2 xy)
{
    if (mask <= 0.0) return 0.0;
    if (mask >= 0.88) return 1.0;       // 노이즈가 가장 작아도 아래의 값이 1 이다
    float edge = GNoise(xy * 0.45 + 2.3) * 0.5 + GNoise(xy * 1.7 + 7.7) * 0.3 + GNoise(xy * 6.1 + 13.1) * 0.2 - 0.5;
    return smoothstep(0.30, 0.70, mask + edge * 1.5 * (1.0 - mask * mask));     // 마당 안쪽(1)은 흔들지 않는다
}

// 흙색. xyDist = 카메라까지의 거리 (m)
vec3 YardSoilColor(vec2 xy, float xyDist)
{
    float patches = GNoise(xy * 0.17 + 3.1) * 0.6 + GNoise(xy.yx * 0.71 + 11.9) * 0.4;      // 밟은 곳과 덜 밟은 곳
    vec3  color   = mix(YARD_SOIL_DARK, YARD_SOIL_LIGHT, smoothstep(0.1, 0.9, patches));

    float detail = 1.0 - smoothstep(YARD_DETAIL_FAR * 0.4, YARD_DETAIL_FAR, xyDist);
    if (detail <= 0.0) return color;
    float grain  = GNoise(xy * 27.0) * 0.6 + GNoise(xy * 61.0 + 5.3) * 0.4 - 0.5;       // 모래알
    float pebble = smoothstep(0.84, 0.94, GNoise(xy * 13.0 + 29.0));                    // 잔돌
    color *= 1.0 + grain * 0.35 * detail;
    return mix(color, vec3(0.55, 0.52, 0.47), pebble * 0.45 * detail);
}

#endif