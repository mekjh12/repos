#version 450 core

layout(location = 0) out vec4 fragColor;

layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
    vec4 cameraPos;
} camera;

layout(std140, binding = 1) uniform LightingBlock {
    vec3  ambientColor;
    float _pad1;
    vec3  lightDirection;
    float _pad2;
    vec3  lightColor;
    float _pad3;
} lighting;

in vec2 vTexCoord;

uniform sampler2D uSceneDepth;
uniform sampler3D uLowFreqNoise;
uniform sampler3D uHighFreqNoise;

uniform vec3  uEarthCenter;
uniform float uAtmosphereInnerRadius;
uniform float uAtmosphereOuterRadius;

uniform float uCloudScale     = 0.0003;
uniform float uGlobalCoverage = 0.5;
uniform float uTime           = 0.0;
uniform float uCloudSpeed     = 100.0;
uniform vec3  uWindDir        = vec3(1.0, 0.0, 0.0);
uniform int   uSampleCountMin = 64;
uniform int   uSampleCountMax = 128;
uniform float uEccentricity   = 0.2;

const float EPSILON = 1e-5;

// ================================================================
float Remap(float v, float oMin, float oMax, float nMin, float nMax)
{
    return nMin + clamp((v - oMin) / (oMax - oMin + EPSILON), 0.0, 1.0)
                * (nMax - nMin);
}

float GetSceneWorldDist(vec2 uv)
{
    float depth = texture(uSceneDepth, uv).r;
    if (depth >= 1.0) return 1e10;
    return depth * 100000.0;
}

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

// ================================================================
float SampleDensityLow(vec3 p)
{
    float heightFrac = clamp(
        (length(p - uEarthCenter) - uAtmosphereInnerRadius)
        / (uAtmosphereOuterRadius - uAtmosphereInnerRadius),
        0.0, 1.0);

    if (heightFrac <= 0.0 || heightFrac >= 1.0) return 0.0;

    vec3 uvw = p * uCloudScale;
    vec4 lf = textureLod(uLowFreqNoise, uvw, 0.0);

    float lfFBM = lf.g * 0.625 + lf.b * 0.25 + lf.a * 0.125;
    float base  = Remap(lf.r, 1.0 - lfFBM, 1.0, 0.0, 1.0);

    float heightGrad = max(0.0,
        Remap(heightFrac, 0.0, 0.1, 0.0, 1.0) *
        Remap(heightFrac, 0.6, 0.9, 1.0, 0.0));
    base *= heightGrad;

    float finalCloud = Remap(base, 1.0 - uGlobalCoverage, 1.0, 0.0, 1.0)
                     * uGlobalCoverage;
    return max(0.0, finalCloud);
}

// ================================================================
vec3 GetRayDir(vec2 uv)
{
    vec4 clipPos  = vec4(uv * 2.0 - 1.0, 1.0, 1.0);
    vec4 worldPos = camera.invVp * clipPos;
    return normalize(worldPos.xyz / worldPos.w - camera.cameraPos.xyz);
}

vec2 GetCloudShellInterval(vec3 camPos, vec3 rayDir)
{
    float distFromCenter = length(camPos - uEarthCenter);
    vec2 hitInner = RaySphereIntersect(camPos, rayDir, uEarthCenter, uAtmosphereInnerRadius);
    vec2 hitOuter = RaySphereIntersect(camPos, rayDir, uEarthCenter, uAtmosphereOuterRadius);

    if (distFromCenter > uAtmosphereOuterRadius)
    {
        if (hitOuter.x > hitOuter.y) return vec2(1.0, -1.0);
        return vec2(max(0.0, hitOuter.x), hitOuter.y);
    }
    else if (distFromCenter < uAtmosphereInnerRadius)
    {
        if (hitOuter.x > hitOuter.y) return vec2(1.0, -1.0);
        if (hitInner.x > hitInner.y) return vec2(1.0, -1.0);
        return vec2(max(0.0, hitInner.y), hitOuter.y);
    }
    else
    {
        return vec2(0.0, max(0.0, hitOuter.y));
    }
}

// ================================================================
void main()
{
    vec3 camPos = camera.cameraPos.xyz;
    vec3 rayDir = GetRayDir(vTexCoord);

    vec2  interval = GetCloudShellInterval(camPos, rayDir);
    float tStart   = interval.x;
    float tEnd     = interval.y;

    float sceneDist = GetSceneWorldDist(vTexCoord);
    tEnd = min(tEnd, sceneDist);

    if (tStart >= tEnd || tEnd <= 0.0)
    {
        fragColor = vec4(0.0);
        return;
    }

    float horizBlend = 1.0 - abs(rayDir.z);
    int   sampleCnt  = int(mix(float(uSampleCountMin),
                               float(uSampleCountMax), horizBlend));
    float stepSize   = (tEnd - tStart) / float(sampleCnt);

    vec3  sunDir         = -lighting.lightDirection;
    float transmittance  = 1.0;
    float totalLight     = 0.0;
    float totalDensity   = 0.0;
    vec3  p              = camPos + rayDir * tStart;

    float cachedLight     = 1.0;
    int   expensiveCount  = 0;   // 몇 번째 expensive 스텝인지

    for (int i = 0; i < sampleCnt; i++)
    {
        // ── Cheap 테스트: 저주파만 ────────────────────────────
        float cheapDensity = SampleDensityLow(p);

        if (cheapDensity <= 0.0)
        {
            // 구름 없음 → 다음 스텝으로
            p += rayDir * stepSize;
            continue;
        }

        // ── Expensive: 고주파 침식 ────────────────────────────
        float dist       = length(p - uEarthCenter);
        float heightFrac = clamp(
            (dist - uAtmosphereInnerRadius)
            / (uAtmosphereOuterRadius - uAtmosphereInnerRadius),
            0.0, 1.0);

        vec3  uvwHigh    = p * uCloudScale * 6.0;
        vec4 hf = textureLod(uHighFreqNoise, uvwHigh, 0.0);
        float hfFBM      = hf.r * 0.625 + hf.g * 0.25 + hf.b * 0.125;
        float hfModifier = mix(hfFBM, 1.0 - hfFBM,
                               clamp(heightFrac * 10.0, 0.0, 1.0));
        float sd = Remap(cheapDensity, hfModifier * 0.05, 1.0, 0.0, 1.0);
        sd = max(0.0, sd);

        if (sd > 0.0)
        {
            transmittance *= exp(-sd * stepSize * 0.002);

            // 8번째 expensive 스텝마다만 조명 재계산
            if (expensiveCount % 16 == 0)
            {
                float dLight = 0.0;
                vec3  lp = p;
                for (int j = 0; j < 3; j++)
                {
                    lp     += sunDir * 300.0;
                    dLight += max(0.0, SampleDensityLow(lp));
                }
                cachedLight = exp(-dLight * 8.0);
                cachedLight = max(cachedLight, 0.15);  // 최소 15% 밝기 보장
            }
            expensiveCount++;

            totalLight   += cachedLight * sd;
            totalDensity += sd;
        }

        if (transmittance < 0.03) break;
        p += rayDir * stepSize;
    }

    float alpha    = clamp(1.0 - transmittance, 0.0, 1.0);
    float avgLight = totalDensity > 0.0 ? totalLight / totalDensity : 0.0;

    vec3 cloudColor = lighting.lightColor * avgLight
                    + lighting.ambientColor * 0.2;

    fragColor = vec4(cloudColor, alpha);
}