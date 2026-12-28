//? #version 450 core
#extension GL_ARB_bindless_texture : require

// ══════════════════════════════════════════════════════════════
//  inc_shore.glsl — 강가의 자갈밭과 갈대밭
//
//  물가를 따라 갈대밭과 자갈밭이 번갈아 이어진다. 같은 무늬를 두 곳이 읽으므로 땅의 자갈과 심은 강돌, 갈대가 서로 맞는다
//    terrain_near.frag : 자갈의 색과 요철을 땅에 입힌다 (정밀한 땅, 약 900 m 까지)
//    plant_place.comp  : 자갈밭에 강돌을 놓고, 그 밖의 물가에 갈대를 심는다
//  자갈의 그림은 GravelTexture.cs 가 만든다 (H_GRAVEL)
// ══════════════════════════════════════════════════════════════
#ifndef INC_SHORE_GLSL
#define INC_SHORE_GLSL

#include "./../Grass/inc_grass_noise.glsl"      // GNoise()

const vec2 SHORE_GRAVEL = vec2(2.5, 7.0);       // 물에서 이 거리까지 온전히 자갈이고, 여기서 끝난다 (m)

/// 물가의 무늬 (0 ~ 1). 작으면 자갈밭, 크면 갈대밭이다
float GetShorePattern(vec2 xy)
{
    return GNoise(xy * 0.050 + 70.1) * 0.75 + GNoise(xy * 0.33 + 25.7) * 0.25;
}

/// 자갈이 덮는 정도 (0 ~ 1). shore = 물에서의 거리 (m, 물속은 0)
/// 갈대밭 쪽에도 물가를 따라 성긴 자갈이 조금 남는다
float GetGravelCover(float shore, vec2 xy)
{
    if (shore >= SHORE_GRAVEL.y + 1.5) return 0.0;
    float edge = GNoise(xy * 0.55 + 3.9) * 3.0 - 1.5;           // 자갈밭의 바깥 선을 구불거리게 한다
    float bare = 1.0 - smoothstep(0.42, 0.54, GetShorePattern(xy));
    return (1.0 - smoothstep(SHORE_GRAVEL.x, SHORE_GRAVEL.y, shore + edge)) * mix(0.30, 1.0, bare);
}

#endif // INC_SHORE_GLSL
