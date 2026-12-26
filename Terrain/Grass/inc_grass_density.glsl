//? #version 450 core

#ifndef INC_GRASS_DENSITY_GLSL
#define INC_GRASS_DENSITY_GLSL

#include "./../GpuShader/inc_terrain_params.glsl"   // uHeight0~4, uSlopeBlendEdge0/1
#include "./../GpuShader/inc_feature_masks.glsl"    // FeatureMasks
#include "./../Grass/inc_grass_noise.glsl"      // GNoise()

// ══════════════════════════════════════════════════════════════
//  풀 밀도 — 컴퓨트(grass_gen.comp)와 지형 프래그먼트(terrain_near.frag)가 공유한다
//
//  같은 위치에서 두 곳이 같은 밀도를 계산해야
//    · 가까이선 풀잎 사이 빈틈이 풀밭 색으로 채워져 빽빽해 보이고
//    · 멀리선 풀잎이 사라져도 풀밭 모양(군락, 길가 빈 띠, 절벽 경계)이 그대로 이어진다.
//  그래서 파라미터는 개별 유니폼이 아니라 UBO 하나(GrassMaskBlock)로 넘긴다.
//  C# : GrassMaskBlock (BINDING 과 이 파일의 binding 을 맞출 것)
//  ※ 이 binding 은 UBO 공간이다. SSBO 의 binding 5 (terrain_mid.frag 의 NormalMapHandles) 와는
//    별개의 바인딩 공간이라 충돌하지 않는다.
//
//  사용처
//    grass_gen.comp    : 풀잎 생성 밀도
//    grass.frag        : 뿌리 색 상속 (gGrassGround)
//    terrain_near.frag : 풀밭 지면색 (피처 = 존 피처맵)
//    terrain_mid.frag  : 풀밭 지면색 (피처 = mid 타일 SDF)
//
//  밀도 = 고정 밀도(바다·군락·고도 레이어·경사) × 피처 밀도(도로·수면·강변)
//  거리 솎아내기는 풀잎 전용이라 여기 넣지 않는다.
// ══════════════════════════════════════════════════════════════

layout(std140, binding = 5) uniform GrassMaskBlock
{
    vec4 gGrassLayerW;   // 지면 레이어 0~3 별 풀 밀도
    vec4 gGrassMaskA;    // x 레이어4 밀도, y 최소 고도(바다), z 경사 시프트, w 강변 제거 강도
    vec4 gGrassMaskB;    // x 소로 위 비율, y 군락 주파수(1/m), z 군락 강도, w 피처 경계 지터(m)
    vec4 gGrassGround;   // rgb 풀밭 지면색, a 근거리 지면 칠 강도
    vec4 gGrassRange;    // x 풀잎 최대 거리(m), y 높이 축소 시작 비율, z 원거리 지면 칠 강도, w 지면 칠 on(1)/off(0)
    vec4 gGrassFade;     // x 지면 칠을 빼기 시작하는 거리(m), y 완전히 빠지는 거리(m), zw 거리 기준 중심 xy (캐릭터)
};

// ── 풀 거리 ──────────────────────────────────────────────────
// 거리 기준 중심(캐릭터)과 카메라 중 가까운 쪽까지의 XY 거리.
// 풀잎(grass_gen.comp)과 풀밭 지면색(GrassGroundCover 의 xyDist)이 같은 식을 써야 경계가 어긋나지 않는다.
float GrassDistXY(vec2 xy, vec2 cameraXY)
{
    return min(distance(xy, gGrassFade.zw), distance(xy, cameraXY));
}

// ── 군락 노이즈 ──────────────────────────────────────────────
float GrassClumpDensity(vec2 xy)
{
    vec2  p = xy * gGrassMaskB.y;
    float n = GNoise(p) * 0.7 + GNoise(p * 3.1 + 17.3) * 0.3;
    return mix(1.0, smoothstep(0.30, 0.65, n), gGrassMaskB.z);
}

// ── 고도 레이어 ──────────────────────────────────────────────
// GroundColor() 와 같은 구간 분할 → 그 높이에서 보이는 지면 레이어의 풀 밀도를 섞는다
float GrassLayerDensity(float h)
{
    float w0 = gGrassLayerW.x, w1 = gGrassLayerW.y, w2 = gGrassLayerW.z,
          w3 = gGrassLayerW.w, w4 = gGrassMaskA.x;
    if (h < uHeight0) return w0;
    if (h < uHeight1) return mix(w0, w1, (h - uHeight0) / (uHeight1 - uHeight0));
    if (h < uHeight2) return mix(w1, w2, (h - uHeight1) / (uHeight2 - uHeight1));
    if (h < uHeight3) return mix(w2, w3, (h - uHeight2) / (uHeight3 - uHeight2));
    return mix(w3, w4, clamp((h - uHeight3) / (uHeight4 - uHeight3), 0.0, 1.0));
}

// ── 경사 ─────────────────────────────────────────────────────
// TerrainBaseColor() 의 바위 블렌딩과 같은 식 → 바위가 보이는 곳에서 정확히 풀이 사라진다
float GrassSlopeDensity(vec3 n)
{
    float slope = 1.0 - clamp(n.z, 0.0, 1.0);
    float s     = gGrassMaskA.z;
    return 1.0 - smoothstep(uSlopeBlendEdge0 - s, uSlopeBlendEdge1 - s, slope);
}

// ── 피처 (도로·수면·강변) ───────────────────────────────────
// 각 값 0~1. 지형 프래그먼트는 바이리니어 마스크를, 컴퓨트는 비트 디코드 값을 넘긴다.
float GrassFeatureDensity(float water, float motorway, float road, float path, float bank)
{
    return (1.0 - water) * (1.0 - motorway) * (1.0 - road)
         * mix(1.0, gGrassMaskB.x, path)
         * (1.0 - gGrassMaskA.w * bank);
}

float GrassFeatureDensity(FeatureMasks m)
{
    return GrassFeatureDensity(m.water, m.motorway, m.road, m.path, m.riverBank);
}

// 피처맵 R8ui 비트 → 밀도. inc_feature_near.glsl 의 DecodeFeatBits 와 같은 디코딩.
//   WATER_DIST[7:4] WATER[3] ROAD[2:1] (3 고속도로, 2 주요도로, 1 소로)
float GrassFeatureDensityBits(uint b)
{
    bool  w    = (b & 0x08u) != 0u;
    uint  g    = (b >> 1u) & 0x03u;
    uint  d    = (b >> 4u) & 0x0Fu;
    float bank = (!w && d > 0u) ? (1.0 - clamp(float(d) / 10.0, 0.0, 1.0)) : 0.0;
    return GrassFeatureDensity(w ? 1.0 : 0.0,
                               g == 3u ? 1.0 : 0.0,
                               g == 2u ? 1.0 : 0.0,
                               g == 1u ? 1.0 : 0.0,
                               bank);
}

// ── 고정 밀도 (피처 제외) ───────────────────────────────────
float GrassStaticDensity(vec2 xy, float z, vec3 n)
{
    if (z < gGrassMaskA.y) return 0.0;   // 바다
    return GrassClumpDensity(xy) * GrassLayerDensity(z) * GrassSlopeDensity(n);
}

// ══════════════════════════════════════════════════════════════
//  지형 프래그먼트용 — 풀밭 지면색
// ══════════════════════════════════════════════════════════════

// 지면이 풀밭 색으로 덮이는 정도 (0~1)
// xyDist : GrassDistXY(xy, cameraPos.xy) (풀잎 높이 축소와 같은 기준)
// fade   : 호출부 전용 추가 가중치 (보통 1.0)
//          near·mid 가 같은 식으로 칠하므로 두 지형 경계에서 따로 줄일 필요가 없다.
float GrassGroundCover(vec2 xy, float z, vec3 n, FeatureMasks m, float xyDist, float fade)
{
    if (gGrassRange.w < 0.5 || fade <= 0.0) return 0.0;

    // 원거리 페이드 : 몇 km 밖 산비탈까지 칠하면 원거리 지형 텍스처 톤이 바뀌므로 서서히 뺀다
    float distFade = 1.0 - smoothstep(gGrassFade.x, gGrassFade.y, xyDist);
    if (distFade <= 0.0) return 0.0;

    float dens = GrassStaticDensity(xy, z, n);
    if (dens <= 0.0) return 0.0;
    dens *= GrassFeatureDensity(m);

    // 풀잎이 있는 동안은 근거리 강도, 풀잎이 가라앉는 구간에서 원거리 강도로 넘어간다
    float far      = smoothstep(gGrassRange.x * gGrassRange.y, gGrassRange.x, xyDist);
    float strength = mix(gGrassGround.a, gGrassRange.z, far);

    return dens * strength * distFade * fade;
}

// 텍스처 명암은 살리고 색만 풀밭 쪽으로 옮긴다
// ratio : 풀밭 색에 곱하는 무늬 (평균 1. inc_grass_turf.glsl). 무늬가 없으면 1
vec3 ApplyGrassGround(vec3 color, float cover, vec3 ratio)
{
    if (cover <= 0.0) return color;
    float lum  = dot(color, vec3(0.299, 0.587, 0.114));
    vec3  grass = gGrassGround.rgb * (0.5 + 1.4 * lum);   // 평균 지형 명도(≈0.35)에서 배율 ≈ 1
    return mix(color, grass * ratio, clamp(cover, 0.0, 1.0));
}

vec3 ApplyGrassGround(vec3 color, float cover)
{
    return ApplyGrassGround(color, cover, vec3(1.0));
}

#endif // INC_GRASS_DENSITY_GLSL