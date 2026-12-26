// ══════════════════════════════════════════════════════════════
//  inc_sky_light.glsl — 조명과 대기의 UBO, 하늘빛, 톤맵, 공기 원근
//
//  디퍼드와, 디퍼드 뒤에 따로 그리는 반투명한 것(연기)이 함께 쓴다. 같은 식과 같은 값을 읽으므로 색이 어긋나지 않는다
//
//  쓰는 쪽이 할 일
//    1. 공기 원근을 쓰면 공기의 색 표를 uAirLut 에 붙인다 (SkyLutShader.AirTexture). 하늘을 그리면 하늘 LUT 를 uSkyLut 에 붙인다 (SkyLutShader.LutTexture)
//    2. 텍스처와 유니폼의 색은 ToLinear() 로 빛을 되돌려 보내는 비율로 바꾼 뒤 빛을 곱한다
//    3. 색을 선형 HDR 로 구하고 ToneMap() 으로 화면 값을 만든 뒤 ApplyAir() 를 거친다
//    4. 하늘과 구름만은 ToneMap() 이 아니라 SkyToneMap() 을 쓴다
//
//  ※ include 경로 : Structures/Shader 에서는 "./../../Shader/DeferredShader/inc_sky_light.glsl"
// ══════════════════════════════════════════════════════════════
#ifndef INC_SKY_LIGHT_GLSL
#define INC_SKY_LIGHT_GLSL

#include "inc_aerial.glsl"      // GetAirTransmittance()

// Light.LightingUBO 와 1:1 (6 × vec4 = 96 바이트). 복사휘도 값은 모두 하늘 LUT 와 같은 선형 HDR 이다.
layout(std140, binding = 1) uniform LightingBlock {
    vec4 ambientColor;      // rgb = 하늘 앰비언트 색(정규화), a = 크기 (알베도에 곱하면 반사 복사휘도)
    vec4 lightDirection;    // xyz = 표면 → 태양
    vec4 lightColor;        // rgb = 태양빛 색(대기 투과율, 정규화), a = 크기 (ESun×T/π × 지평선 페이드)
    vec4 groundAmbient;     // rgb = 지면 반사 앰비언트 (크기 포함)
    vec4 skyParams;         // x = 노출 (하늘·지면 공통, 자동 조절), yzw = 공기 원근 (inc_aerial.glsl)
    vec4 nightSky;          // rgb = 밤하늘 바닥 복사휘도 (밤에도 완전한 검정이 되지 않게), w = 감마 (2.2 = 감마 변환, 1 = 하지 않음)
} lighting;

layout(std140, binding = 2) uniform AtmosphereBlock {
    vec4  invWavelength;
    vec4  earthCenter;
    float innerRadius;
    float outerRadius;
    float krESun;
    float kmESun;
    float kr4PI;
    float km4PI;
    float scale;
    float scaleDepth;
    float scaleOverScaleDepth;
    float samplesF;
    float g;
    float g2;
    float exposure;
    float _pad;
} atmo;

// ── 스카이 LUT ───────────────────────────────────────────────
// 128×64 RGBA16F, 산란된 빛의 적분값 (위상함수를 곱하기 전). 디스패치는 SkyLutShader.Dispatch() 가 담당.
uniform sampler2D uSkyLut;

// ── 공기의 색 표 ─────────────────────────────────────────────
// 64×16 RGBA16F, 선형 HDR. 지평선 가까운 하늘빛을 위상함수와 밤하늘까지 다 계산해 구운 것이다. SkyLut.comp 가 하늘 LUT 와 함께 굽는다
// 픽셀마다 하늘빛을 구하면 atan, asin 과 위상함수 때문에 무겁다. 여기서는 자리를 구하고 한 번 읽기만 한다
uniform sampler2D uAirLut;

// ── 공기 원근 ────────────────────────────────────────────────
const vec2  AIR_LUT_SIZE = vec2(64.0, 16.0);    // 표의 크기. SkyLutShader.AIR_WIDTH, AIR_HEIGHT 와 같아야 한다
const float AIR_SUN_PEAK = 6.0;                 // 공기의 색에서 해 둘레의 밝은 봉우리를 여기까지만 쓴다. 그대로 쓰면 산 앞에 해가 비친다
const float AIR_MAX_TAN  = 0.15;                // 공기의 색을 읽는 가장 높은 시선 (고도각의 탄젠트, 약 9도). 높은 하늘의 짙은 파랑이 가까운 봉우리에 묻지 않게 한다

/// <summary>
/// 월드 공간 시선 방향 → LUT UV 변환
///
/// X축: 태양과의 수평 방위각 차이 0~180° (태양을 지나는 수직면 기준 좌우 대칭)
/// Y축: 월드 고도각 sqrt 워프 (지평선 중심에 텍셀 밀집)
///       Y=0.5 → 지평선, Y=1.0 → 천정, Y=0.0 → 지평선 아래
///
/// ※ SkyLut.comp 의 UvToRayDir() 와 정확히 역변환이어야 한다. 한쪽을 고치면 반드시 같이 고친다.
/// </summary>
vec2 SkyDirToUv(vec3 rayDir, vec3 sunDir)
{
    // ── 태양의 수평 방향 (SkyLut.comp 와 같은 규칙) ───────
    vec2 sunH  = dot(sunDir.xy, sunDir.xy) > 1e-8 ? normalize(sunDir.xy) : vec2(1.0, 0.0);
    vec2 perpH = vec2(-sunH.y, sunH.x);

    // ── 방위각 (0~π → 0~1) ────────────────────────────────
    // 시선의 수평 성분이 태양 수평 방향과 이루는 각. abs 로 좌우 대칭을 쓴다.
    // 시선이 거의 수직이면 방위각이 의미 없으므로 0 으로 둔다 (atan(0,0) 은 미정의).
    float hx = dot(rayDir.xy, sunH);
    float hy = dot(rayDir.xy, perpH);
    float azimuth = (hx * hx + hy * hy) > 1e-12 ? abs(atan(hy, hx)) : 0.0;   // 0 ~ π
    float uvX     = azimuth / 3.14159265;                                    // 0 ~ 1

    // ── 고도각 sqrt 워프 (−π/2 ~ π/2 → 0 ~ 1) ────────────
    float elevation = asin(clamp(rayDir.z, -1.0, 1.0));    // -π/2 ~ π/2
    float eNorm     = elevation / (3.14159265 * 0.5);       // -1 ~ 1
    float t         = sign(eNorm) * sqrt(abs(eNorm));        // sqrt 워프
    float uvY       = t * 0.5 + 0.5;                        // 0 ~ 1

    return vec2(uvX, uvY);
}

// ── 감마 ─────────────────────────────────────────────────────
// 화면은 받은 값을 2.2 제곱한 만큼의 빛을 낸다. 텍스처의 색도 그런 화면에서 보고 만든 값이다.
// 그래서 텍스처의 색을 빛의 세기로 바꿔(ToLinear) 빛을 곱하고, 톤맵 끝에서 화면의 값으로 되돌린다(ToneMap).
// 감마가 1 이면 두 함수 모두 아무것도 바꾸지 않는다.
float GetGamma() { return max(lighting.nightSky.w, 1.0); }

/// <summary>
/// 텍스처나 유니폼에 적힌 색 → 빛을 되돌려 보내는 비율. 빛을 곱하기 전에 한 번 한다.
/// </summary>
vec3 ToLinear(vec3 color)
{
    return pow(color, vec3(GetGamma()));
}

/// <summary>
/// 선형 HDR → 화면 값. 땅과 물체가 쓴다.
/// 노출은 LightingBlock 에서 오며 태양 고도에 따라 자동으로 바뀐다 (AtmosphereBlock.exposure 는 기준값일 뿐 여기서는 쓰지 않는다).
/// </summary>
vec3 ToneMap(vec3 hdr)
{
    return pow(1.0 - exp(-lighting.skyParams.x * hdr), vec3(1.0 / GetGamma()));
}

/// <summary>
/// 하늘빛과 구름 → 화면 값. 하늘의 색은 이 곡선으로 보고 맞춘 것이라 감마 변환을 하지 않는다. 하면 하얗게 뜬다.
/// </summary>
vec3 SkyToneMap(vec3 hdr)
{
    return 1.0 - exp(-lighting.skyParams.x * hdr);
}

/// <summary>
/// LUT 의 적분값에 산란 계수와 위상함수를 곱해 하늘의 복사휘도(선형 HDR)를 구한다.
/// 해는 미 위상함수의 뾰족한 봉우리다. 픽셀마다 계산하므로 LUT 해상도와 상관없이 둥글다.
/// sunPeak 는 그 봉우리의 상한이다.
/// </summary>
vec3 SkyRadiance(vec3 inscatter, vec3 rayDir, vec3 sunDir, float sunPeak)
{
    float fCos  = dot(-sunDir, rayDir);
    float fCos2 = fCos * fCos;

    float rayleighPhase = 0.75 * (1.0 + fCos2);

    float denom    = max(0.001, 1.0 + atmo.g2 - 2.0 * atmo.g * fCos);
    float miePhase = 1.5 * ((1.0 - atmo.g2) / (2.0 + atmo.g2))
                         * (1.0 + fCos2) / (denom * sqrt(denom));   // pow(denom,1.5) → denom*sqrt(denom)

    return inscatter * (atmo.invWavelength.xyz * (atmo.krESun * rayleighPhase) + atmo.kmESun * min(miePhase, sunPeak));
}

/// <summary>
/// 밤하늘 바닥색을 섞는다. 제곱합이라 낮에는 영향이 없고 하늘빛이 0 으로 꺼지는 밤에만 남는다. 지평선 쪽이 살짝 밝다.
/// </summary>
vec3 AddNightSky(vec3 hdr, float up)
{
    float horizon = 1.0 - clamp(abs(up), 0.0, 1.0);
    vec3  night   = lighting.nightSky.rgb * (1.0 + 1.5 * horizon * horizon);
    return sqrt(hdr * hdr + night * night);
}

/// <summary>
/// 그 방향의 하늘빛 (선형 HDR). 구름은 넣지 않는다.
/// </summary>
vec3 GetSkyLight(vec3 rayDir)
{
    vec3 sunDir = normalize(lighting.lightDirection.xyz);

    // ClampToEdge 로 지평선 아래는 자동으로 지평선 색에 고정
    vec3 hdr = SkyRadiance(texture(uSkyLut, SkyDirToUv(rayDir, sunDir)).rgb, rayDir, sunDir, 1e9);
    return AddNightSky(hdr, rayDir.z);
}

/// <summary>
/// 공기의 색 표에서 읽을 자리. 삼각함수를 쓰지 않는다. 방향의 길이는 1 이 아니어도 된다.
///   가로 = sin(태양과의 방위각 / 2) : 해 쪽에서 촘촘하다
///   세로 = sqrt(고도각의 탄젠트 / AIR_MAX_TAN) : 지평선에서 촘촘하다. 지평선 아래는 지평선과 같다
/// ※ AirTexelToDir() 와 정확히 역변환이어야 한다
/// </summary>
vec2 AirDirToUv(vec3 dir, vec3 sunDir)
{
    float invH = inversesqrt(max(dot(dir.xy, dir.xy), 1e-8));
    float invS = inversesqrt(max(dot(sunDir.xy, sunDir.xy), 1e-8));
    float cosA = dot(dir.xy, sunDir.xy) * (invH * invS);

    vec2 uv = sqrt(clamp(vec2(0.5 - 0.5 * cosA, dir.z * invH / AIR_MAX_TAN), 0.0, 1.0));
    return (uv * (AIR_LUT_SIZE - 1.0) + 0.5) / AIR_LUT_SIZE;    // 양 끝의 텍셀 가운데가 0 과 1 이다
}

/// <summary>
/// 표의 텍셀이 맡는 방향 (단위벡터). 표를 구울 때 쓴다.
/// </summary>
vec3 AirTexelToDir(ivec2 texel, vec3 sunDir)
{
    vec2  uv   = vec2(texel) / (AIR_LUT_SIZE - 1.0);
    float cosA = 1.0 - 2.0 * uv.x * uv.x;
    float sinA = sqrt(max(1.0 - cosA * cosA, 0.0));
    vec2  sunH = dot(sunDir.xy, sunDir.xy) > 1e-8 ? normalize(sunDir.xy) : vec2(1.0, 0.0);
    return normalize(vec3(sunH * cosA + vec2(-sunH.y, sunH.x) * sinA, uv.y * uv.y * AIR_MAX_TAN));
}

/// <summary>
/// 공기의 색 (선형 HDR). 같은 방향의 지평선 하늘빛이라 가장 먼 산이 하늘과 이어진다. 방향의 길이는 1 이 아니어도 된다.
/// </summary>
vec3 GetAirLight(vec3 dir)
{
    return textureLod(uAirLut, AirDirToUv(dir, lighting.lightDirection.xyz), 0.0).rgb;
}

/// <summary>
/// 공기 원근. 멀수록 물체의 빛이 줄고 하늘빛이 더해진다. 톤맵이 끝난 화면 값을 받아 화면 값을 돌려준다. 공기의 흐림이 0 이거나 가까우면 그대로 돌려준다.
/// 섞기는 하늘의 곡선(SkyToneMap)에서 한다. 물체의 화면 값을 그 곡선의 빛으로 되돌리고, 하늘빛과 섞고, 다시 화면 값으로 바꾸는 것을 한 식으로 줄였다.
/// 감마 변환을 한 빛에 섞으면 어두운 산이 훨씬 밝아져 안개가 두 배로 짙어 보인다.
///   screen : 물체의 화면 값, relPos : 카메라 상대 위치 (m), eyeZ : 눈의 높이 (월드 z, m)
/// </summary>
vec3 ApplyAir(vec3 screen, vec3 relPos, float eyeZ)
{
    if (lighting.skyParams.y <= 0.0 || dot(relPos, relPos) <= AIR_START * AIR_START) return screen;

    vec3 left = GetAirTransmittance(relPos, eyeZ, lighting.skyParams, atmo.invWavelength.xyz);
    return 1.0 - pow(max(1.0 - screen, vec3(1e-5)), left) * exp(-lighting.skyParams.x * GetAirLight(relPos) * (1.0 - left));
}

#endif