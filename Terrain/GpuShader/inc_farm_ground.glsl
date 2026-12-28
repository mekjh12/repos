//? #version 450 core
//? #extension GL_ARB_bindless_texture : require
// ══════════════════════════════════════════════════════════════
//  inc_farm_ground.glsl — 논밭의 땅 (논바닥, 둑, 밭이랑)
//
//  논밭 그림(FarmGround.DrawPicture, 0.5 m 간격)을 지형과 풀이 함께 읽는다
//    R = 가장 가까운 둘레까지의 거리 (0 ~ FARM_EDGE_RANGE m),  G = 논,  B = 밭 (윗배미에서 내려온 비탈은 둘 다 0),  A = 이랑의 방향(5 비트)과 땅빛(3 비트)
//    - 둑에는 풀이 난다. 그래서 둑의 색은 따로 칠하지 않고, 풀밭 색을 그대로 남긴다
//    - 그루터기와 이랑은 미리 그린 무늬(FarmSoilTexture)를 배미의 방향으로 돌려 한 번 읽는다
//    - R, G, B 는 밉이 있어 멀어지면 저절로 고른 색이 된다. A 는 언제나 첫 밉에서 가장 가까운 텍셀을 읽는다
//
//  논의 모습은 절기를 따른다 (inc_crop.glsl). 벼가 서 있으면 그루터기를 지우고, 심은 벼가 사라지는 먼 곳은 벼의 색으로 칠한다
//  밭도 같다. 작물이 선 이랑은 멀어지면 작물의 색이 되고, 거둔 밭은 맨 이랑이다
// ══════════════════════════════════════════════════════════════
#ifndef INC_FARM_GROUND_GLSL
#define INC_FARM_GROUND_GLSL

#include "./../Grass/inc_grass_noise.glsl"      // GNoise()
#include "./../Plant/inc_crop.glsl"             // GetRiceStage(), GetFieldStage() — 작물의 때와 색

uniform uvec2 uFarmHandle;                      // 존 논밭 그림 (없으면 0)
uniform uvec2 uFarmSoilHandle;                  // 흙 무늬 (그루터기의 줄, 밭이랑). FarmSoilTexture
uniform float uPaddyRidge   = 0.42;             // 논둑 폭의 절반 (m)
uniform float uFieldRidge   = 0.30;             // 밭둑 폭의 절반 (m)
uniform float uRidgeShade   = 0.38;             // 논둑의 안쪽과 발치를 어둡게 하는 세기
uniform vec2  uCropBlend    = vec2(5.0, 45.0); // 땅을 작물의 색으로 칠하기 시작하는 거리와 다 칠하는 거리 (m). PlantLayer.CROP 의 솎는 거리에 맞춘다
uniform float uCropShade    = 0.80;             // 먼 논의 밝기. 벼 사이의 그늘이 섞인 만큼 잎의 색보다 어둡다
uniform float uFieldShade   = 0.92;             // 먼 밭작물의 밝기
uniform float uFurrowNormal = 0.55;             // 밭이랑의 요철이 법선을 기울이는 세기

const float FARM_EDGE_RANGE = 4.0;              // 그림에 적은 가장 먼 거리 (m). FarmGround.EDGE_RANGE 와 같게
const float FARM_PIXELS     = 513.0;            // 그림 한 변의 텍셀 수. FarmGround.PICTURE_PIXELS 와 같게

const float FARM_SOIL_SIZE  = 4.0;              // 흙 무늬 한 변의 길이 (m). FarmSoilTexture.SIZE_METERS 와 같게
const float FARM_FURROW     = 0.80;             // 밭이랑의 간격 (m). 흙 무늬에 그려진 간격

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

// 배미의 모습 번호 (이랑의 방향 5 비트, 땅빛 3 비트). 섞이면 안 되므로 가장 가까운 텍셀을 읽는다
int FetchFarmLook(vec2 zoneUV)
{
    ivec2 texel = ivec2(clamp(zoneUV * (FARM_PIXELS - 1.0) + 0.5, vec2(0.0), vec2(FARM_PIXELS - 1.0)));
    return int(texelFetch(sampler2D(uFarmHandle), texel, 0).a * 255.0 + 0.5);
}

// 흙이 드러난 정도. pic = 그림의 값, soft = 한 화소의 크기 (m)
float FarmSoil(vec4 pic, vec2 xy, float soft)
{
    float inside = clamp(pic.g + pic.b, 0.0, 1.0);
    if (inside <= 0.0) return 0.0;
    float half_ = (uPaddyRidge * pic.g + uFieldRidge * pic.b) / inside;
    float edge  = pic.r * FARM_EDGE_RANGE;
    float blur  = max(0.10, soft);
    if (edge < half_ + blur + 0.11) edge += (GNoise(xy * 1.9 + 4.1) - 0.5) * 0.22;       // 풀이 들쭉날쭉 먹어 들어온다. 둑에서 먼 곳은 계산하지 않는다
    return smoothstep(half_ - blur, half_ + blur, edge) * smoothstep(0.25, 0.75, inside);
}

// 논의 색 : 젖은 흙에 그루터기의 줄. 그루터기는 벤 논의 바닥에만 있다
//   soil = 흙 무늬, number = 배미의 땅빛 번호 (0 ~ 7), edge = 둘레까지의 거리 (m), patches = 축축한 정도의 얼룩 (0 ~ 1), eye = 카메라까지의 거리 (m)
//   먼 땅(inc_land_use.glsl)은 무늬와 얼룩에 평균을 넣어 부른다
vec3 GetPaddyColor(vec4 soil, int number, float edge, float patches, float eye)
{
    RiceStage stage = GetRiceStage(float(number), uCropTerm);
    float tone  = float(number) / 7.0;                              // 배미마다의 땅빛
    float level = smoothstep(1.0, 1.4, edge);
    vec3  mud   = PADDY_MUD * (0.78 + 0.46 * patches) * mix(1.0, soil.g * 2.0, 0.4 + 0.6 * level);
    vec3  color = mix(mud, PADDY_STUBBLE * (0.85 + 0.3 * tone), soil.r * mix(0.25, 1.0, level) * (0.65 + 0.35 * patches) * stage.stubble);
    color *= 1.0 - uRidgeShade * (1.0 - smoothstep(uPaddyRidge, 1.9, edge));        // 둑의 안쪽 비탈과 발치는 축축하고 그늘이 진다
    if (stage.cut >= 0.5) return color;

    // 벼 사이의 땅은 물기가 있고 그늘이 진다. 멀어지면 솎이고 사라지는 벼를 대신해 벼의 색이 된다
    float full = stage.spread * smoothstep(0.70, 1.10, edge);
    vec3  crop = mix(GetRiceLeafColor(stage.dry), GetRiceEarColor(stage.dry), 0.45 * stage.eared) * uCropShade * (0.86 + 0.30 * soil.r + 0.18 * (patches - 0.5));
    vec3  under = mix(color * mix(0.75, 0.45, full), crop * 0.42, 0.6 * full);      // 아랫잎이 가린 땅
    return mix(under, crop, full * smoothstep(uCropBlend.x, uCropBlend.y, eye));
}

// 밭의 색 : 이랑의 등은 마르고 고랑은 어둡다. 인자는 GetPaddyColor 와 같다
vec3 GetFieldColor(vec4 soil, int number, float edge, float patches, float eye)
{
    vec3 color = mix(FIELD_FURROW, FIELD_TOP, soil.b) * (0.84 + 0.32 * patches) * soil.a * 2.0;
    FieldStage stage = GetFieldStage(float(number), uCropTerm);
    if (stage.crop == 0u) return color;

    // 작물은 이랑의 등에 있다. 다 자라면 고랑까지 덮는다
    vec4  crop = GetFieldCropColor(stage);
    float full = crop.a * smoothstep(0.45, 0.85, edge) * mix(smoothstep(0.35, 0.80, soil.b), 1.0, crop.a * crop.a);
    color *= 1.0 - 0.45 * full;             // 잎의 그늘
    return mix(color, crop.rgb * uFieldShade * (0.88 + 0.24 * soil.b + 0.18 * (patches - 0.5)), full * smoothstep(uCropBlend.x, uCropBlend.y, eye));
}

// 논밭의 흙. cover = FarmSoil (0 보다 클 때만 부른다)
//   pic = 그림의 값, zoneUV = 존 안의 자리, xy = 월드 위치, dx, dy = 월드 위치의 화면 미분 (분기 밖에서 구한 것), soft = 한 화소의 크기 (m), eye = 카메라까지의 거리 (m)
FarmPoint GetFarmPoint(float cover, vec4 pic, vec2 zoneUV, vec2 xy, vec2 dx, vec2 dy, float soft, float eye)
{
    int   look  = FetchFarmLook(zoneUV);
    float angle = float(look >> 3) * (3.14159265 / 32.0);
    vec2  along = vec2(cos(angle), sin(angle)), across = vec2(-along.y, along.x);
    float broad = GNoise(xy * 0.23 + 8.7);
    float patches = broad * 0.6 + GNoise(xy * 1.1 + 2.9) * 0.4;     // 축축한 곳과 마른 곳

    // 무늬 : 이랑이 뻗은 쪽을 가로로 놓고 한 번 읽는다. 줄이 자로 그은 듯하지 않게 조금 굽힌다
    float side  = dot(xy, across) + (broad - 0.5) * 0.30;
    mat2  turn  = mat2(along.x, across.x, along.y, across.y);       // 월드 -> 이랑
    vec4  soil  = textureGrad(sampler2D(uFarmSoilHandle), vec2(dot(xy, along), side) / FARM_SOIL_SIZE, turn * dx / FARM_SOIL_SIZE, turn * dy / FARM_SOIL_SIZE);

    FarmPoint p = FarmPoint(cover, vec3(0.0), vec2(0.0));
    float edge = pic.r * FARM_EDGE_RANGE;
    if (pic.g >= pic.b) p.color = GetPaddyColor(soil, look & 7, edge, patches, eye);
    else
    {
        p.color = GetFieldColor(soil, look & 7, edge, patches, eye);
        float show = 1.0 - smoothstep(0.25, 0.6, soft / FARM_FURROW);
        if (show > 0.0) p.slope = across * sin(side * (6.2831853 / FARM_FURROW)) * show * uFurrowNormal;       // 등에서 고랑 쪽으로 기운다
    }
    p.color *= GetCropTone(float(look & 7));
    return p;
}

#endif