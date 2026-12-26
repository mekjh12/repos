// ══════════════════════════════════════════════════════════════
//  inc_aerial.glsl — 공기 원근 : 거리만큼 물체의 빛이 줄고 공기의 빛이 더해진다
//
//  보이는 색 = 물체의 색 × 남은 빛 + 공기의 색 × (1 - 남은 빛)      (하늘의 톤맵 곡선에서 섞는다. inc_sky_light.glsl 의 ApplyAir)
//
//  공기는 둘이다. 밀도는 높이 올라갈수록 exp(-높이 / 두께) 로 옅어진다
//    안개   : 색을 가리지 않고 흐린다. 얇게 깔려서 골짜기는 뿌옇고 봉우리는 또렷하다
//    맑은 공기 : 푸른빛을 먼저 흩는다. 가까운 산은 푸르스름하고 먼 산은 하늘과 같아진다. 두께 8 km
//
//  값은 LightingBlock 의 skyParams.yzw 로 온다 (Light.SceneLighting)
//    y = 공기의 짙기 (1/m, 바닥 높이에서. 0 = 공기 원근 끔), z = 1 / 안개의 두께 (1/m), w = 안개가 깔린 바닥의 높이 (m)
//
//  ※ 공기의 색은 여기 없다. inc_sky_light.glsl 의 GetAirLight() 가 표에서 읽는다
//  ※ 픽셀마다 도는 식이라 exp 를 아낀다. 맑은 공기는 두께가 두꺼워 가운데 높이의 밀도 하나로 충분하다 (높이 차 1,500 m 에서 0.2% 이내)
// ══════════════════════════════════════════════════════════════
#ifndef INC_AERIAL_GLSL
#define INC_AERIAL_GLSL

const float AIR_HAZE_SHARE  = 0.7;              // 바닥 높이에서 안개가 차지하는 비율
const float AIR_CLEAR_SHARE = 0.3;              // 맑은 공기가 차지하는 비율 (초록빛 기준)
const float AIR_CLEAR_INV_H = 1.0 / 8000.0;     // 1 / 맑은 공기의 두께 (1/m)
const float AIR_START       = 30.0;             // 이 거리(m)부터 잰다. 그 안에서는 색이 1/255 쯤만 바뀌므로 계산하지 않는다. 여기서부터의 거리를 쓰므로 경계가 보이지 않는다

/// 시선이 지나는 길의 평균 밀도 (바닥 높이에서 1).
///   eyeZ : 눈의 높이, dz : 물체의 높이 - 눈의 높이, baseZ : 바닥의 높이 (m), invH : 1 / 두께
float GetMeanAirDensity(float eyeZ, float dz, float baseZ, float invH)
{
    // 바닥보다 낮은 곳은 바닥과 같다고 본다. 두지 않으면 낮은 땅에서 한없이 짙어진다
    float a = max(eyeZ - baseZ, 0.0) * invH;
    float b = max(eyeZ + dz - baseZ, 0.0) * invH;
    float d = b - a;

    // (exp(-a) - exp(-b)) / (b - a). 높이가 거의 같으면 0 / 0 이 되므로 펼친 식을 쓴다
    float eyeDensity = exp(-a);
    return abs(d) < 0.01 ? eyeDensity * (1.0 - 0.5 * d) : (eyeDensity - exp(-b)) / d;
}

/// 물체에서 눈까지 오는 동안 남는 빛의 비율 (0 ~ 1, 색마다 다르다). AIR_START 보다 가까우면 부르지 않는다
///   relPos : 카메라 상대 위치 (m), eyeZ : 눈의 높이 (m), air : skyParams, invWavelength4 : 1/λ⁴ (AtmosphereBlock)
vec3 GetAirTransmittance(vec3 relPos, float eyeZ, vec4 air, vec3 invWavelength4)
{
    float haze  = AIR_HAZE_SHARE  * GetMeanAirDensity(eyeZ, relPos.z, air.w, air.z);
    float clear = AIR_CLEAR_SHARE * exp(-max(eyeZ + 0.5 * relPos.z - air.w, 0.0) * AIR_CLEAR_INV_H);

    return exp((AIR_START - length(relPos)) * air.y * (haze + clear * invWavelength4 / invWavelength4.g));
}

#endif