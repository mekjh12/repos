//? #version 430 core
// ══════════════════════════════════════════════════════════════
//  inc_water.glsl — 물의 색
//
//  수면을 그리는 셰이더가 함께 쓴다. 가까운 강(River.frag)과 먼 강(FarWater.frag), (나중에) 물 댄 논의 색이 어긋나지 않게 한다
//
//    물속의 색 = 바닥의 빛 × 남은 빛 + 물이 흩은 빛 × (1 - 남은 빛)
//    보이는 색 = 물속의 색 × (1 - 비치는 정도) + 하늘빛 × 비치는 정도 + 해의 반짝임
//
//  쓰는 쪽은 하늘 LUT 를 uSkyLut 에 붙인다 (SkyLutShader.LutTexture)
//  하늘빛은 하늘의 곡선(SkyToneMap)으로, 물속은 땅의 곡선(ToneMap)으로 화면 값을 만든 뒤 섞는다. 하늘에 보이는 색이 그대로 비친다
//
//  ※ include 경로 : Structures/Shader 에서는 "./../../Shader/DeferredShader/inc_water.glsl"
// ══════════════════════════════════════════════════════════════
#ifndef INC_WATER_GLSL
#define INC_WATER_GLSL

#include "inc_sky_light.glsl"   // lighting, ToLinear(), ToneMap(), SkyToneMap(), SkyRadiance(), ApplyAir()
#include "inc_sun_shade.glsl"   // GetSunReach()

const vec3  WATER_ABSORB   = vec3(0.62, 0.20, 0.23);    // 1 m 를 지날 때 사라지는 빛 (빨강이 먼저 사라진다)
const vec3  WATER_SCATTER  = vec3(0.017, 0.043, 0.037); // 깊은 물이 되돌려 보내는 빛의 비율. 초록이 도는 청록이다
const float WATER_ETA      = 1.33;                      // 굴절률
const float WATER_ROUGH    = 0.05;                      // 잔물결 때문에 비스듬한 곳이 덜 비치는 정도
const float WATER_SUN_PEAK = 6.0;                       // 비친 하늘에서 해 둘레의 밝은 봉우리를 여기까지만 쓴다. 해는 따로 더한다
const float WATER_GLINT    = 700.0;                     // 해의 반짝임이 모이는 정도
const vec3  FOAM_ALBEDO    = vec3(0.62, 0.65, 0.66);    // 거품의 색. 공기 방울이 빛을 흩어 희다

// 이 픽셀의 수면에 닿는 햇빛의 비율. 쓰는 쪽이 main 의 처음에 GetSunReach() 로 정한다. 산과 구름의 그림자에서는 반짝임도 사라진다
float waterSunReach = 1.0;

/// 수면이 받는 햇빛 (선형 HDR)
vec3 GetWaterSun()
{
    return lighting.lightColor.rgb * (lighting.lightColor.a * waterSunReach);
}

/// 화면 값 -> 빛 (ToneMap 의 역)
vec3 WaterToLight(vec3 screen)
{
    return -log(max(1.0 - pow(clamp(screen, 0.0, 1.0), vec3(GetGamma())), vec3(0.002))) / lighting.skyParams.x;
}

/// 수면에서 바닥까지 내려갔다가 눈으로 올라오는 길이 (m). upEye = 눈 쪽 방향의 z
float GetWaterPath(float depth, float upEye)
{
    float down = sqrt(1.0 - (1.0 - upEye * upEye) / (WATER_ETA * WATER_ETA));
    return depth * (1.0 + 1.0 / down);
}

/// 물속의 색 (화면 값). under = 물이 없을 때의 바닥 (화면 값), path = 빛이 물속을 지나는 길이 (m)
vec3 GetWaterBody(vec3 under, float path)
{
    vec3 left = exp(-WATER_ABSORB * path);
    vec3 sun  = GetWaterSun() * max(normalize(lighting.lightDirection.xyz).z, 0.0);
    vec3 sky  = lighting.ambientColor.rgb * lighting.ambientColor.a;
    return ToneMap(WaterToLight(under) * left + WATER_SCATTER * (sun + sky) * (1.0 - left));
}

/// 하늘을 비추는 정도 (0 ~ 1). facing = 수면의 법선과 눈 쪽 방향의 내적
float GetWaterMirror(float facing)
{
    float away = 1.0 - clamp(facing + WATER_ROUGH, 0.0, 1.0);
    float away2 = away * away;
    return 0.02 + 0.98 * away2 * away2 * away;
}

/// 수면에 비친 하늘 (화면 값). dir = 비친 방향 (단위벡터). 구름은 넣지 않는다
vec3 GetWaterSky(vec3 dir)
{
    vec3 sunDir = normalize(lighting.lightDirection.xyz);
    vec3 hdr = SkyRadiance(textureLod(uSkyLut, SkyDirToUv(dir, sunDir), 0.0).rgb, dir, sunDir, WATER_SUN_PEAK);
    return SkyToneMap(AddNightSky(hdr, dir.z));
}

// ── 비친 풍경 ────────────────────────────────────────────────
// 절반 해상도로 구해 둔 것 (WaterReflect.frag). a 가 0 인 곳은 구하지 않은 곳이다. 쓰지 않으면 하늘만 비춘다
uniform sampler2D uReflect;
uniform int   uIsReflected = 0;             // 1 = uReflect 를 읽는다
uniform float uReflectSway = 0.6;           // 잔물결이 비친 모습을 흔드는 정도 (1 = 아주 먼 풍경이 흔들리는 만큼)

/// 구해 둔 비친 모습 (화면 값). uv = 이 픽셀의 자리, moved = 잔물결에 흔들린 자리, dir = 비친 방향
vec3 GetMirrored(vec2 uv, vec2 moved, vec3 dir)
{
    vec4 found = vec4(0.0);
    if (uIsReflected != 0)
    {
        found = textureLod(uReflect, moved, 0.0);
        if (found.a < 0.5) found = textureLod(uReflect, uv, 0.0);   // 흔들린 자리가 물 밖이다
    }

    // 하늘빛은 무겁다. 부르는 곳을 하나로 두어, 비친 모습이 있을 때 컴파일러가 둘 다 계산하지 않게 한다
    if (found.a < 0.05) return GetWaterSky(dir);
    return found.rgb / found.a;
}

// ── 거품 ─────────────────────────────────────────────────────

/// 거품이 덮는 정도 (0 ~ 1). amount = 거품의 양 (0 ~ 1), noise = 거품의 무늬 (0 ~ 1, 고르게 퍼진 값), viewZ = 뷰 깊이 (m)
/// 무늬에서 양만큼만 남긴다. 희게 부서진 거품의 둘레에 공기가 섞인 뿌연 물을 넓게 깐다
/// 멀면 무늬가 뭉개지므로 가장자리를 무디게 하여 고른 흰빛으로 바꾼다
float GetFoam(float amount, float noise, float viewZ)
{
    float far  = smoothstep(20.0, 160.0, viewZ);
    float over = amount + clamp((noise - 0.5) * 1.6 + 0.5, 0.0, 1.0) - 1.0;       // 두 장을 섞으면 가운데로 몰리므로 다시 벌린다
    float milky = smoothstep(-0.55, 0.45, over);
    float white = smoothstep(-0.06 - 0.45 * far, 0.30 + 0.30 * far, over);
    return (milky * 0.38 + white * 0.62) * smoothstep(0.0, 0.12, amount);
}

/// 거품의 색 (화면 값)
vec3 GetFoamColor()
{
    vec3 sun = GetWaterSun() * max(normalize(lighting.lightDirection.xyz).z, 0.0);
    vec3 sky = lighting.ambientColor.rgb * lighting.ambientColor.a;
    return ToneMap(FOAM_ALBEDO * (sun + sky));
}

/// 물속의 색과 비친 것을 섞고 해의 반짝임을 더한다 (화면 값)
vec3 MixWater(vec3 body, vec3 mirrored, float mirror, vec3 dir)
{
    float glint = pow(max(dot(dir, normalize(lighting.lightDirection.xyz)), 0.0), WATER_GLINT) * 16.0;
    vec3  sun   = GetWaterSun() * glint * mirror;
    return 1.0 - (1.0 - mix(body, mirrored, mirror)) * exp(-lighting.skyParams.x * sun);
}

#endif
