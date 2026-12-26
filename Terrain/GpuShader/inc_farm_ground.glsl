// ══════════════════════════════════════════════════════════════
//  inc_farm_ground.glsl — 논밭의 땅 (논바닥, 둑, 밭이랑)
//
//  논밭 그림(FarmGround.DrawPicture, 0.5 m 간격)을 지형과 풀이 함께 읽는다
//    R = 가장 가까운 둘레까지의 거리 (0 ~ FARM_EDGE_RANGE m),  G = 논,  B = 밭 (윗배미에서 내려온 비탈은 둘 다 0),  A = 이랑의 방향(5 비트)과 땅빛(3 비트)
//    - 둑에는 풀이 난다. 그래서 둑의 색은 따로 칠하지 않고, 풀밭 색을 그대로 남긴다
//    - R, G, B 는 밉이 있어 멀어지면 저절로 고른 색이 된다. A 는 언제나 첫 밉에서 가장 가까운 텍셀을 읽는다
//
//  지금은 가을걷이가 끝난 땅이다. 작물은 이 위에 따로 심는다
// ══════════════════════════════════════════════════════════════
#ifndef INC_FARM_GROUND_GLSL
#define INC_FARM_GROUND_GLSL

#include "./../Grass/inc_grass_noise.glsl"      // GNoise()

uniform uvec2 uFarmHandle;                      // 존 논밭 그림 (없으면 0)
uniform float uPaddyRidge   = 0.42;             // 논둑 폭의 절반 (m)
uniform float uFieldRidge   = 0.30;             // 밭둑 폭의 절반 (m)
uniform float uRidgeShade   = 0.38;             // 논둑의 안쪽과 발치를 어둡게 하는 세기
uniform float uStubbleGap   = 0.26;             // 벼 그루터기 줄의 간격 (m)
uniform float uFurrowGap    = 0.80;             // 밭이랑의 간격 (m)
uniform float uFurrowNormal = 0.55;             // 밭이랑의 요철이 법선을 기울이는 세기

const float FARM_EDGE_RANGE = 4.0;              // 그림에 적은 가장 먼 거리 (m). FarmGround.EDGE_RANGE 와 같게
const float FARM_PIXELS     = 513.0;            // 그림 한 변의 텍셀 수. FarmGround.PICTURE_PIXELS 와 같게

const vec3 PADDY_MUD      = vec3(0.315, 0.262, 0.190);  // 물을 뺀 논바닥
const vec3 PADDY_STUBBLE  = vec3(0.530, 0.455, 0.290);  // 벼 그루터기
const vec3 FIELD_TOP      = vec3(0.400, 0.320, 0.228);  // 볕에 마른 이랑의 등
const vec3 FIELD_FURROW   = vec3(0.262, 0.203, 0.145);  // 축축한 고랑

// 논밭 한 점
struct FarmPoint
{
    float cover;    // 흙이 드러난 정도 (0 ~ 1). 둑과 논밭의 밖은 0
    vec3  color;    // 흙색
    vec2  slope;    // 이랑이 법선의 xy 에 더하는 값
};

// 존 안의 자리(0 ~ 1) -> 그림의 UV (코너 정렬)
vec2 FarmUV(vec2 zoneUV)
{
    return zoneUV * ((FARM_PIXELS - 1.0) / FARM_PIXELS) + 0.5 / FARM_PIXELS;
}

// 흙이 드러난 정도. pic = 그림의 값, soft = 한 화소의 크기 (m)
float FarmSoil(vec4 pic, vec2 xy, float soft)
{
    float inside = clamp(pic.g + pic.b, 0.0, 1.0);
    if (inside <= 0.0) return 0.0;
    float half_ = (uPaddyRidge * pic.g + uFieldRidge * pic.b) / inside;
    float edge  = pic.r * FARM_EDGE_RANGE + (GNoise(xy * 1.9 + 4.1) - 0.5) * 0.22;       // 풀이 들쭉날쭉 먹어 들어온다
    float blur  = max(0.10, soft);
    return smoothstep(half_ - blur, half_ + blur, edge) * smoothstep(0.25, 0.75, inside);
}

// pic = 그림의 값 (분기 밖에서 읽은 것), zoneUV = 존 안의 자리, xy = 월드 위치, soft = 한 화소의 크기 (m)
FarmPoint GetFarmPoint(vec4 pic, vec2 zoneUV, vec2 xy, float soft)
{
    FarmPoint p = FarmPoint(0.0, vec3(0.0), vec2(0.0));
    p.cover = FarmSoil(pic, xy, soft);
    if (p.cover <= 0.0) return p;

    ivec2 texel = ivec2(clamp(zoneUV * (FARM_PIXELS - 1.0) + 0.5, vec2(0.0), vec2(FARM_PIXELS - 1.0)));
    int   look  = int(texelFetch(sampler2D(uFarmHandle), texel, 0).a * 255.0 + 0.5);
    float angle = float(look >> 3) * (3.14159265 / 32.0);
    float tone  = float(look & 7) / 7.0;                            // 배미마다의 땅빛
    vec2  along = vec2(cos(angle), sin(angle));
    float cross_ = dot(xy, vec2(-along.y, along.x));                // 줄을 가로지르는 자리 (m)
    float patches = GNoise(xy * 0.23 + 8.7) * 0.6 + GNoise(xy * 1.1 + 2.9) * 0.4;       // 축축한 곳과 마른 곳
    float grain   = (GNoise(xy * 19.0) * 0.6 + GNoise(xy * 43.0 + 5.3) * 0.4 - 0.5) * (1.0 - smoothstep(0.02, 0.12, soft));

    // 논 : 젖은 흙에 그루터기의 줄. 한 줄이 한 화소보다 가늘어지면 고른 색이 된다
    vec2  place  = vec2(cross_ + (GNoise(xy * 0.7 + 1.3) - 0.5) * 0.20, dot(xy, along)) / uStubbleGap;
    vec2  hill   = floor(place);
    float luck   = fract(sin(dot(mod(hill, 289.0), vec2(12.9898, 78.233))) * 43758.5453);      // 포기마다 다른 값
    vec2  spot   = place - hill - 0.5 - (vec2(luck, fract(luck * 57.0)) - 0.5) * 0.35;
    float fine   = 1.0 - smoothstep(0.12, 0.45, soft / uStubbleGap);
    float stub   = smoothstep(0.25, 0.11, length(spot) + (GNoise(xy * 53.0) - 0.5) * 0.18) * step(0.08, luck) * (0.55 + 0.75 * GNoise(xy * 120.0));
    float straw  = smoothstep(0.62, 0.80, GNoise(vec2(dot(xy, along) * 5.0, cross_ * 38.0) + 17.0));       // 흩어진 볏짚
    float edge   = pic.r * FARM_EDGE_RANGE;
    float level_ = smoothstep(1.0, 1.4, edge);                      // 그루터기는 논바닥에만 있다. 둑의 비탈에는 없다
    float dryness = mix(0.19, clamp(stub * (0.7 + 0.3 * luck) + straw * 0.35, 0.0, 1.0), fine) * mix(0.25, 1.0, level_);
    vec3  paddy  = PADDY_MUD * (0.78 + 0.46 * patches) * (1.0 + grain * 0.6);
    paddy *= 1.0 - 0.30 * fine * smoothstep(0.38, 0.18, length(spot)) * (1.0 - stub) * level_;  // 그루터기 밑의 그늘
    paddy = mix(paddy, PADDY_STUBBLE * (0.85 + 0.3 * tone), dryness * (0.65 + 0.35 * patches));

    float foot = 1.0 - smoothstep(uPaddyRidge, 1.9, edge);
    paddy *= 1.0 - uRidgeShade * foot;                              // 둑의 안쪽 비탈과 발치는 축축하고 그늘이 진다

    // 밭 : 이랑의 등은 마르고 고랑은 어둡다
    float phase  = (cross_ + (GNoise(xy * 0.35 + 6.1) - 0.5) * 0.35) * 6.2831853 / uFurrowGap;
    float show   = 1.0 - smoothstep(0.25, 0.6, soft / uFurrowGap);
    float clod   = (GNoise(xy * 7.3 + 31.0) - 0.5) * (1.0 - smoothstep(0.05, 0.25, soft));                // 흙덩이
    float ridge  = 0.5 + 0.5 * cos(phase) * show + clod * 0.45;
    vec3  field  = mix(FIELD_FURROW, FIELD_TOP, mix(0.62, smoothstep(0.1, 0.8, ridge), show)) * (0.84 + 0.32 * patches) * (1.0 + grain * 0.7 + clod * 0.35);

    float isField = pic.b / max(pic.g + pic.b, 1.0e-3);
    p.color = mix(paddy, field, isField) * (0.90 + 0.20 * tone);
    p.slope = vec2(-along.y, along.x) * sin(phase) * show * uFurrowNormal * isField;      // 등에서 고랑 쪽으로 기운다
    return p;
}

#endif