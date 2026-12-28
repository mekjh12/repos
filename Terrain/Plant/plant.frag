#version 450 core
#extension GL_ARB_bindless_texture : require

#include "./../GpuShader/inc_camera.glsl"
#include "./../../Shader/DeferredShader/inc_gbuffer.glsl"   // G-버퍼 쓰기
#include "./../Grass/inc_grass_density.glsl"                // gGrassGround (풀밭 색) — 뿌리의 색
#include "./../Grass/inc_grass_place.glsl"                  // GetFieldTint() — 억새밭의 땅색
#include "./../Plant/inc_crop.glsl"                         // GetRiceLeafColor() — 작물의 색

// ══════════════════════════════════════════════════════════════
//  plant.frag — 포기의 색을 G-버퍼에 쓴다. 텍스처와 알파 테스트를 쓰지 않는다
//
//    뿌리는 땅의 풀밭 색에서 시작하고, 마른 정도에 따라 푸른 잎과 마른 잎을 섞는다
//    낮은 잡초는 끝까지 땅의 색을 닮는다. 색이 다르면 땅에서 떠 보인다
//    벼는 뿌리가 어둡고, 절기에 따라 잎은 연두 -> 초록 -> 황금, 이삭은 초록 -> 황금이 된다. 밭작물도 절기를 따른다
//    음영은 식생 모델(GM_FOLIAGE)이고, 이삭과 꽃잎은 빛이 잘 비친다
// ══════════════════════════════════════════════════════════════

layout(location = 0) out vec4  gAlbedo;
layout(location = 1) out vec4  gNormal;
layout(location = 2) out float gDepth;

in vec3 vWorldPos;
in vec3 vNormal;
in vec4 vParam;             // x = 뿌리에서 끝까지의 비율, y = 밝기, z = 부분 (PART_*), w = 잎마다의 난수
in float vDry;              // 마른 정도 (0 ~ 1). 작물은 익은 정도 (-1 ~ 1)
in float vField;            // 억새밭인 정도 (0 ~ 1). 작물은 배미의 땅빛 번호 / 15
in float vViewDepth;

// 부분 번호. C# : PlantMeshBuilder.PART_*
const int PART_LEAF    = 0;     // 잎
const int PART_STEM    = 1;     // 대
const int PART_PLUME   = 2;     // 억새의 이삭
const int PART_WEED    = 3;     // 낮은 잡초의 잎
const int PART_REED    = 4;     // 갈대의 이삭
const int PART_FOXTAIL = 5;     // 강아지풀의 이삭
const int PART_ASTER   = 6;     // 쑥부쟁이의 꽃잎
const int PART_YELLOW  = 7;     // 산국의 꽃, 쑥부쟁이의 꽃술
const int PART_HERB    = 8;     // 꽃이 피는 풀의 잎과 대
const int PART_RICE    = 9;     // 벼의 잎과 대
const int PART_EAR     = 10;    // 벼의 이삭
const int PART_STRAW   = 11;    // 볏단
const int PART_BEAN    = 12;    // 콩의 잎과 대
const int PART_SORGHUM = 13;    // 수수의 잎과 대
const int PART_GRAIN   = 14;    // 수수의 이삭
const int PART_PEPPER  = 15;    // 고추의 잎과 대
const int PART_FRUIT   = 16;    // 고추
const int PART_CABBAGE = 17;    // 배추. 밝기가 1 을 넘는 만큼 속잎의 색이 된다
const int PART_RADISH  = 18;    // 무청
const int PART_ROOT    = 19;    // 무의 뿌리
const int PART_STONE   = 20;    // 물가의 강돌

uniform vec3  uLeafColor  = vec3(0.27, 0.33, 0.11);     // 푸른 잎
uniform vec3  uDryColor   = vec3(0.50, 0.41, 0.19);     // 마른 잎
uniform vec3  uStemColor  = vec3(0.45, 0.38, 0.19);     // 대
uniform vec3  uPlumeColor = vec3(0.70, 0.63, 0.50);     // 이삭 (은빛)
uniform vec3  uReedColor    = vec3(0.46, 0.36, 0.26);   // 갈대의 이삭 (갈색)
uniform vec3  uFoxtailColor = vec3(0.60, 0.54, 0.29);   // 강아지풀의 이삭
uniform vec3  uAsterColor   = vec3(0.47, 0.37, 0.70);   // 쑥부쟁이의 꽃잎 (연보라)
uniform vec3  uAsterPale    = vec3(0.68, 0.62, 0.78);   // 포기에 따라 옅어지는 꽃잎
uniform vec3  uYellowColor  = vec3(0.80, 0.67, 0.06);   // 산국의 꽃과 쑥부쟁이의 꽃술
uniform vec3  uHerbColor    = vec3(0.19, 0.27, 0.09);   // 꽃이 피는 풀의 잎과 대
uniform vec3  uWeedTint   = vec3(1.45, 1.38, 1.15);     // 잡초의 잎끝이 땅의 풀밭 색보다 밝은 정도
uniform float uWeedDry    = 0.45;                       // 마른 포기의 잎끝이 마른 색이 되는 정도
uniform float uWeedUp     = 0.90;                       // 잡초의 법선을 위로 섞는 비율. 땅과 같은 빛을 받게 한다
uniform vec3  uStrawColor = vec3(0.585, 0.490, 0.285);   // 볏단의 볏짚
uniform float uCropUp     = 0.65;                       // 벼의 법선을 위로 섞는 비율. 논 전체가 한 면처럼 빛을 받게 한다
uniform float uFieldUp    = 0.40;                       // 밭작물의 법선을 위로 섞는 비율. 포기마다 따로 보이게 한다
uniform vec3  uStoneDark  = vec3(0.34, 0.33, 0.31);     // 강돌의 색. 어두운 것
uniform vec3  uStoneLight = vec3(0.57, 0.55, 0.50);     // 강돌의 색. 밝은 것
uniform float uNormalUp   = 0.5;                        // 법선을 위로 섞는 비율. 서 있는 잎이 땅보다 어두워지지 않게 한다

// 밭작물의 색. luck = 잎마다의 난수
vec3 GetFieldPartColor(int part, float luck)
{
    float dry  = vDry + (luck - 0.5) * 0.30 * step(0.0, vDry);
    float ripe = clamp(vDry, 0.0, 1.0);
    if (part == PART_GRAIN) return mix(GRAIN_GREEN, GRAIN_RED, smoothstep(0.0, 0.7, ripe)) * vParam.y;
    if (part == PART_FRUIT) return mix(FRUIT_GREEN, FRUIT_RED, smoothstep(luck * 0.75, luck * 0.75 + 0.2, ripe)) * vParam.y;     // 하나씩 붉어진다
    if (part == PART_ROOT)  return mix(ROOT_WHITE, ROOT_GREEN, smoothstep(0.10, 0.36, vParam.x)) * vParam.y;

    vec3 color = part == PART_BEAN    ? GetBeanColor(dry)
               : part == PART_SORGHUM ? mix(SORGHUM_GREEN, SORGHUM_DRY, smoothstep(0.55, 1.1, dry + 0.20 * (1.0 - vParam.x)))        // 아랫잎부터 마른다
               : part == PART_PEPPER  ? PEPPER_GREEN
               : part == PART_CABBAGE ? mix(CABBAGE_GREEN, CABBAGE_PALE, clamp(vParam.y - 1.0, 0.0, 1.0)) : RADISH_GREEN;
    return GetSproutColor(color, vDry) * (part == PART_CABBAGE ? min(vParam.y, 1.0) : vParam.y);
}

void main()
{
    int  part   = int(vParam.z + 0.5);
    bool isWeed = part == PART_WEED;
    bool isRice = part == PART_RICE || part == PART_EAR;
    bool isHead = part >= PART_PLUME && part <= PART_YELLOW && !isWeed;        // 이삭이나 꽃

    vec3 N = normalize(vNormal);
    if (part == PART_STONE)
    {
        // 강돌. 잎이 아니라 바위의 음영이다
        float grain = GNoise(vWorldPos.xy * 23.0 + vWorldPos.z * 17.0) * 0.6 + GNoise(vWorldPos.xy * 71.0 - vWorldPos.z * 53.0) * 0.4;
        gAlbedo = vec4(mix(uStoneDark, uStoneLight, vDry) * (0.82 + 0.36 * grain) * vParam.y, 1.0);
        gNormal = GBufPackNormal(N, GM_OPAQUE, 0.0);
        gDepth  = GBufEncodeDepth(vViewDepth);
        return;
    }
    if (dot(N, cameraPos - vWorldPos) < 0.0) N = -N;    // 양면
    N = normalize(mix(N, vec3(0.0, 0.0, 1.0), isWeed ? uWeedUp : isRice ? uCropUp : part == PART_CABBAGE ? uCropUp : part > PART_STRAW ? uFieldUp : uNormalUp));

    float dry   = clamp(vDry * 0.8 + vParam.w * 0.35 + vParam.x * 0.15, 0.0, 1.0);
    vec3  ground = gGrassGround.rgb * GetFieldTint(vField, vWorldPos.xy, distance(vWorldPos, cameraPos));
    float shade  = vParam.y * mix(0.88, 1.12, vParam.w);
    vec3  color;
    if (part > PART_STRAW)
    {
        // 밭작물. 뿌리 쪽은 잎에 가려 어둡다
        float luck = fract(vParam.w * 4.0);
        color  = GetFieldPartColor(part, luck) * mix(0.88, 1.12, luck) * GetCropTone(vField * 15.0);
        color *= mix(part == PART_ROOT ? 0.85 : part == PART_CABBAGE ? 0.70 : 0.40, 1.0, smoothstep(0.0, 0.55, vParam.x));
    }
    else if (part >= PART_RICE)
    {
        // 벼와 볏단. 뿌리 쪽은 빽빽한 포기에 가려 어둡다
        float luck = part == PART_STRAW ? vParam.w : fract(vParam.w * 4.0);
        color  = part == PART_RICE ? GetRiceLeafColor(vDry + (luck - 0.5) * 0.30 * step(0.0, vDry) - 0.15 * (1.0 - vParam.x) * max(vDry, 0.0))     // 아랫잎이 늦게 마른다
               : part == PART_EAR  ? GetRiceEarColor(vDry) : uStrawColor;
        if (part == PART_STRAW) color *= 0.62 + 0.62 * GNoise(vec2(atan(vNormal.y, vNormal.x) * 9.0 + 40.0, vWorldPos.z * 2.5));      // 세로로 선 볏짚의 결
        color *= vParam.y * mix(0.86, 1.14, luck) * GetCropTone(vField * 15.0);
        color *= part == PART_STRAW ? mix(0.70, 1.0, smoothstep(0.0, 0.25, vParam.x)) : mix(0.36, 1.0, smoothstep(0.0, 0.62, vParam.x));
    }
    else if (isWeed)
    {
        // 낮은 잡초. 땅 무늬의 푸르고 마른 얼룩(inc_grass_turf.glsl)을 같이 따라간다
        float patchTone = GNoise(vWorldPos.xy * 0.27 + 9.1) * 2.0 - 1.0;
        float wither    = smoothstep(0.55, 1.05, vDry + (vParam.w - 0.5) * 0.5) * uWeedDry;
        color  = ground * (1.0 + patchTone * vec3(0.20, 0.04, 0.03)) * mix(vec3(1.0), uWeedTint, vParam.x);
        color  = mix(color, uDryColor, wither * vParam.x) * vParam.y * mix(0.80, 1.25, vParam.w);
        color *= mix(0.55, 1.0, smoothstep(0.0, 0.40, vParam.x));
    }
    else
    {
        color = part == PART_LEAF    ? mix(uLeafColor, uDryColor, dry)
              : part == PART_HERB    ? mix(uHerbColor, uDryColor, dry * 0.45)
              : part == PART_STEM    ? uStemColor
              : part == PART_PLUME   ? uPlumeColor
              : part == PART_REED    ? uReedColor
              : part == PART_FOXTAIL ? uFoxtailColor
              : part == PART_ASTER   ? mix(uAsterColor, uAsterPale, smoothstep(0.15, 0.50, vDry)) : uYellowColor;
        color *= shade;

        if (!isHead)
        {
            // 뿌리 : 땅의 색을 물려받고, 둘레의 잎에 가려 어둡다
            color  = mix(ground, color, smoothstep(0.0, 0.30, vParam.x));
            color *= mix(0.45, 1.0, smoothstep(0.0, 0.45, vParam.x));
        }
    }

    float translucency = part == PART_PLUME || part == PART_FOXTAIL ? 0.75 : part == PART_EAR ? 0.45 : part == PART_STRAW || part == PART_ROOT || part == PART_GRAIN || part == PART_FRUIT ? 0.15 : part == PART_CABBAGE ? 0.35 : isHead ? 0.40 : isWeed ? 0.18 * vParam.x : 0.5 * smoothstep(0.1, 0.7, vParam.x);
    gAlbedo = vec4(color, 1.0);
    gNormal = GBufPackNormal(N, GM_FOLIAGE, translucency);
    gDepth  = GBufEncodeDepth(vViewDepth);
}