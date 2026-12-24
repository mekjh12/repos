// ══════════════════════════════════════════════════════════════
//  inc_cloud.glsl — 구름의 밀도와 레이마칭 (구름을 그리는 셰이더가 함께 쓴다)
//
//  쓰는 쪽에서 할 일
//    - LightingBlock(binding = 1)의 값을 RaymarchCloud 에 넘긴다
//    - 노이즈 샘플러 2개와 uTime 을 올린다
//
//  전제: 카메라는 언제나 구름층 아래에 있다 (구름 속이나 위에서는 그리지 않는다)
//  단위: m, Z 가 위쪽. 빛은 하늘 LUT 와 같은 선형 HDR (톤맵 전)
// ══════════════════════════════════════════════════════════════
#ifndef INC_CLOUD_GLSL
#define INC_CLOUD_GLSL

// UboBindings.Cloud, VolumetricCloudShader.CloudParamData 와 1:1 (80 바이트)
layout(std140, binding = 6) uniform CloudBlock {
    vec4  earthCenter;              // 지구 중심 월드 좌표 (w 패딩)
    vec4  windDir;                  // 바람 방향 (정규화, w 패딩)
    float atmosphereInnerRadius;    // 구름층 하단 반경 (지구 반경 + 하단 고도)
    float atmosphereOuterRadius;    // 구름층 상단 반경 (지구 반경 + 상단 고도)
    float cloudScale;               // 노이즈 UVW 스케일 (1 / 무늬가 반복되는 거리)
    float globalCoverage;           // 전역 구름 양 [0,1]
    float cloudSpeed;               // 바람 이동 속도 (m/s)
    float eccentricity;             // 앞쪽 산란의 비대칭 계수 (역광일 때 테두리가 빛나는 정도)
    float oversampleFactor;         // 화면보다 넓게 그리는 배율 (>1.0)
    float pixelAngle;               // 구름 버퍼 한 픽셀의 각도 (rad). 밉을 고르는 데 쓴다
    int   sampleCountMin;           // 레이마치 최소 샘플 수
    int   sampleCountMax;           // 레이마치 최대 샘플 수
    int   _pad0;                    // std140 패딩
    int   _pad1;                    // std140 패딩
} cloud;

uniform sampler3D uLowFreqNoise;    // 저주파 Perlin-Worley 노이즈 (베이스 형태)
uniform sampler3D uHighFreqNoise;   // 고주파 Worley 노이즈 (디테일 침식)
uniform float     uTime;            // 경과 시간 (초, 바람 애니메이션)

// ── 상수 ─────────────────────────────────────────────────────────
const float CLOUD_EPSILON       = 1e-5;
const float CLOUD_EARTH_RADIUS  = 6356000.0;  // VolumetricCloudRenderer.EARTH_RADIUS 와 같은 값
const float CLOUD_FADE_BEGIN    = 0.4;        // 이 높이 비율부터 구름이 옅어진다
const float CLOUD_FADE_END      = 0.8;        // 이 높이 비율 위는 언제나 비어 있다. 행진도 여기서 끝낸다
const float CLOUD_DETAIL_SCALE  = 6.0;        // 고주파 노이즈의 배율 (저주파 대비)
const float CLOUD_MAX_STEP      = 500.0;      // 한 걸음의 최대 길이 (m)
const float CLOUD_STEP_BLUR     = 0.5;        // 걸음 길이의 이 비율보다 작은 무늬는 뭉갠다 (작을수록 또렷하고 자글거린다)
const float CLOUD_EXTINCTION    = 0.002;      // 밀도 1 일 때 1 m 마다 빛이 줄어드는 비율
const float CLOUD_HORIZON_FADE  = 8.0;        // 지평선에서 구름을 지우는 세기 (클수록 지평선 가까이까지 보인다)
const float CLOUD_HORIZON_CUT   = 0.05;       // 이보다 옅어질 픽셀은 행진하지 않는다
const int   CLOUD_MAX_ITERATION = 256;        // 행진 반복 상한
const int   CLOUD_EMPTY_COUNT   = 3;          // 빈 샘플이 이만큼 이어지면 두 배 걸음으로 바꾼다
const int   CLOUD_LIGHT_EVERY   = 2;          // 구름 샘플 몇 개마다 햇빛을 다시 구하는가
const float CLOUD_LIGHT_STEP    = 160.0;      // 햇빛 쪽 첫 걸음 (m). 둘째 걸음은 세 배
const float CLOUD_LIGHT_DENSITY = 0.006;      // 햇빛이 구름 속에서 1 m 마다 줄어드는 비율 (클수록 그늘이 짙다)

// ── 함수 ─────────────────────────────────────────────────────────

// 구와 광선의 교차 (가까운 거리, 먼 거리). 만나지 않으면 x > y
vec2 RaySphereIntersect(vec3 origin, vec3 dir, vec3 center, float radius)
{
    vec3  oc = origin - center;
    float b  = dot(dir, oc);
    float c  = dot(oc, oc) - radius * radius;
    float h  = b * b - c;
    if (h < 0.0) return vec2(1e10, -1e10);
    float sqrtH = sqrt(h);
    return vec2(-b - sqrtH, -b + sqrtH);
}

float CloudRemap(float v, float oMin, float oMax, float nMin, float nMax)
{
    return nMin + clamp((v - oMin) / (oMax - oMin + CLOUD_EPSILON), 0.0, 1.0) * (nMax - nMin);
}

// 시선이 땅에 닿는가. 닿으면 그 뒤의 구름은 보이지 않는다
bool HitsGround(vec3 camPos, vec3 rayDir)
{
    vec2 hit = RaySphereIntersect(camPos, rayDir, cloud.earthCenter.xyz, CLOUD_EARTH_RADIUS);
    return hit.x < hit.y && hit.x > 0.0;
}

// 지평선에서 구름을 지우는 값 (0 = 안 보임). 0 이면 행진할 필요가 없다
float CloudHorizonFade(vec3 rayDir)
{
    float fade = clamp(rayDir.z * CLOUD_HORIZON_FADE, 0.0, 1.0);
    return clamp((fade - CLOUD_HORIZON_CUT) / (1.0 - CLOUD_HORIZON_CUT), 0.0, 1.0);
}

// 구름층 안에서의 높이 비율 (0 = 밑면, 1 = 윗면)
float CloudHeightFraction(vec3 p)
{
    float r = length(p - cloud.earthCenter.xyz);
    return clamp((r - cloud.atmosphereInnerRadius)
               / (cloud.atmosphereOuterRadius - cloud.atmosphereInnerRadius), 0.0, 1.0);
}

// 한 픽셀이 덮는 크기와 걸음 길이에 맞는 밉 레벨. 먼 구름의 자글거림과 캐시 낭비를 줄인다
// 정수로 반올림한다: 두 밉을 섞어 읽지 않으므로 3D 텍스처 읽기가 절반으로 준다
float CloudMip(float t, float stepSize, float uvwScale, float textureWidth)
{
    float footprint = max(t * cloud.pixelAngle, stepSize * CLOUD_STEP_BLUR);    // m
    return max(floor(log2(footprint * uvwScale * textureWidth) + 0.5), 0.0);
}

// 저주파 밀도 (구름의 덩어리). heightFrac 은 CloudHeightFraction 의 값
float SampleDensityLow(vec3 p, float heightFrac, float lod)
{
    if (heightFrac <= 0.0 || heightFrac >= CLOUD_FADE_END) return 0.0;

    vec3 uvw = (p + cloud.windDir.xyz * uTime * cloud.cloudSpeed) * cloud.cloudScale;
    vec4 lf  = textureLod(uLowFreqNoise, uvw, lod);

    float lfFBM = lf.g * 0.500 + lf.b * 0.312 + lf.a * 0.188;
    float base  = CloudRemap(lf.r, 1.0 - lfFBM, 1.0, 0.0, 1.0);

    float heightGrad = CloudRemap(heightFrac, 0.0, 0.2, 0.0, 1.0)
                     * CloudRemap(heightFrac, CLOUD_FADE_BEGIN, CLOUD_FADE_END, 1.0, 0.0);
    base *= heightGrad * heightGrad;

    return CloudRemap(base, 1.0 - cloud.globalCoverage, 1.0, 0.0, 1.0) * cloud.globalCoverage;
}

// 저주파 밀도를 고주파 노이즈로 깎는다 (가장자리의 디테일)
float ErodeDensity(vec3 p, float density, float heightFrac, float lod)
{
    vec3  uvw   = (p + cloud.windDir.xyz * uTime * cloud.cloudSpeed) * cloud.cloudScale * CLOUD_DETAIL_SCALE;
    vec3  hf    = textureLod(uHighFreqNoise, uvw, lod).rgb;
    float hfFBM = hf.r * 0.625 + hf.g * 0.25 + hf.b * 0.125;
    float hfMod = mix(hfFBM, 1.0 - hfFBM, clamp(heightFrac * 10.0, 0.0, 1.0));
    return CloudRemap(density, hfMod * 0.2, 1.0, 0.0, 1.0);
}

// p 에 닿는 햇빛의 비율 (0 ~ 1). 햇빛 쪽의 구름이 두꺼울수록 어둡다
// 둘째 항은 구름 속에서 여러 번 튕긴 빛이다. 그늘진 쪽이 새까매지지 않게 한다
float CloudSunVisibility(vec3 p, float density, vec3 sunDir, float lod)
{
    vec3  p1  = p + sunDir * CLOUD_LIGHT_STEP;
    vec3  p2  = p + sunDir * CLOUD_LIGHT_STEP * 3.0;
    float d1  = SampleDensityLow(p1, CloudHeightFraction(p1), lod);
    float d2  = SampleDensityLow(p2, CloudHeightFraction(p2), lod + 1.0);
    float tau = (density * 0.5 + d1 * 1.5 + d2 * 2.0) * CLOUD_LIGHT_STEP * CLOUD_LIGHT_DENSITY;
    return max(exp(-tau), 0.7 * exp(-tau * 0.25));
}

// Henyey-Greenstein 위상함수 (사방으로 고르게 흩어질 때 1)
float CloudPhaseHG(float cosTheta, float g)
{
    float d = max(1.0 + g * g - 2.0 * g * cosTheta, 0.001);
    return (1.0 - g * g) / (d * sqrt(d));
}

// 구름을 행진한다.
//   sunRadiance : 햇빛 (색 x 크기),  skyAmbient : 하늘빛 (색 x 크기)
//   반환        : rgb = 구름이 보내는 빛 (선형 HDR, 알파가 이미 곱해짐), a = 덮은 정도
vec4 RaymarchCloud(vec3 camPos, vec3 rayDir, vec3 sunDir, vec3 sunRadiance, vec3 skyAmbient)
{
    float horizonFade = CloudHorizonFade(rayDir);
    if (horizonFade <= 0.0 || HitsGround(camPos, rayDir)) return vec4(0.0);

    // 구름이 있을 수 있는 구간: 밑면 ~ 높이 비율 CLOUD_FADE_END
    float visibleTop = mix(cloud.atmosphereInnerRadius, cloud.atmosphereOuterRadius, CLOUD_FADE_END);
    float tStart     = RaySphereIntersect(camPos, rayDir, cloud.earthCenter.xyz, cloud.atmosphereInnerRadius).y;
    float tEnd       = RaySphereIntersect(camPos, rayDir, cloud.earthCenter.xyz, visibleTop).y;
    float tShell     = RaySphereIntersect(camPos, rayDir, cloud.earthCenter.xyz, cloud.atmosphereOuterRadius).y;
    if (tStart <= 0.0 || tStart >= tEnd) return vec4(0.0);

    // 지평선에 가까울수록 샘플을 늘린다
    float horizBlend = 1.0 - rayDir.z;
    float sampleCnt  = floor(mix(float(cloud.sampleCountMin), float(cloud.sampleCountMax) * 2.0, horizBlend * horizBlend));
    float stepSize   = min((tShell - tStart) / sampleCnt, CLOUD_MAX_STEP);

    float lowWidth  = float(textureSize(uLowFreqNoise, 0).x);
    float highWidth = float(textureSize(uHighFreqNoise, 0).x);

    float cosTheta = dot(rayDir, sunDir);
    float phase    = 0.5 * (CloudPhaseHG(cosTheta, cloud.eccentricity) + CloudPhaseHG(cosTheta, -0.3));

    vec3  light         = vec3(0.0);
    float transmittance = 1.0;
    float sunVisibility = 1.0;
    int   cloudSamples  = 0;        // 지금까지 만난 구름 샘플 수
    int   emptySamples  = 0;        // 이어진 빈 샘플 수
    bool  isCoarse      = false;    // 빈 곳을 두 배 걸음으로 지나는 중인가
    float t             = tStart;

    for (int i = 0; i < CLOUD_MAX_ITERATION && t < tEnd; i++)
    {
        vec3  p          = camPos + rayDir * t;
        float heightFrac = CloudHeightFraction(p);
        float lodLow     = CloudMip(t, stepSize, cloud.cloudScale, lowWidth);
        float density    = SampleDensityLow(p, heightFrac, lodLow);

        if (density <= 0.0)
        {
            emptySamples++;
            isCoarse = isCoarse || emptySamples >= CLOUD_EMPTY_COUNT;
            t       += isCoarse ? stepSize * 2.0 : stepSize;
            continue;
        }

        emptySamples = 0;

        // 두 배 걸음으로 구름을 만났으면 한 걸음 되돌아가 촘촘히 다시 본다 (가장자리를 놓치지 않게)
        if (isCoarse)
        {
            isCoarse = false;
            t       -= stepSize;
            continue;
        }

        density = ErodeDensity(p, density, heightFrac, CloudMip(t, stepSize * 0.5, cloud.cloudScale * CLOUD_DETAIL_SCALE, highWidth));

        if (density > 0.0)
        {
            if (cloudSamples % CLOUD_LIGHT_EVERY == 0)
                sunVisibility = CloudSunVisibility(p, density, sunDir, lodLow);
            cloudSamples++;

            float stepTrans = exp(-density * stepSize * CLOUD_EXTINCTION);
            vec3  source    = sunRadiance * (sunVisibility * phase)
                            + skyAmbient * mix(0.6, 1.0, heightFrac / CLOUD_FADE_END);

            light         += transmittance * (1.0 - stepTrans) * source;
            transmittance *= stepTrans;

            if (transmittance < 0.03) break;
        }

        t += stepSize;
    }

    return vec4(light, 1.0 - transmittance) * horizonFade;
}

#endif