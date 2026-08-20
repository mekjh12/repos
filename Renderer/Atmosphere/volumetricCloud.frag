#version 450 core

layout(location = 0) out vec4 fragColor;

layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;    mat4 proj;    mat4 vp;
    mat4 invVp;   vec4 cameraPos;
} camera;

layout(std140, binding = 1) uniform LightingBlock {
    vec4 ambientColor;
    vec4 lightDirection;
    vec4 lightColor;
} lighting;

in vec2 vTexCoord;

uniform sampler2D uSceneDepth;
uniform sampler2D uHistoryTex;
uniform int       uFrameIndex;
uniform bool      uIsFirstFrame;
uniform mat4 uPrevVP;
uniform mat4 uInvVP;

uniform vec3  u_InvWavelength;
uniform float u_InnerRadius;
uniform float u_OuterRadius;
uniform float u_KrESun;
uniform float u_KmESun;
uniform float u_Kr4PI;
uniform float u_Km4PI;
uniform float u_Scale;
uniform float u_ScaleDepth;
uniform float u_ScaleOverScaleDepth;
uniform float u_SamplesF;
uniform float u_G;
uniform float u_G2;
uniform float u_Exposure;

uniform vec3 uEarthCenter;
uniform sampler3D uLowFreqNoise;
uniform sampler3D uHighFreqNoise;
uniform float uAtmosphereInnerRadius;
uniform float uAtmosphereOuterRadius;
uniform float uCloudScale     = 0.0003;
uniform float uGlobalCoverage = 0.5;
uniform float uTime           = 0.0;
uniform float uCloudSpeed     = 10.0;
uniform vec3  uWindDir        = vec3(1.0, 0.0, 0.0);
uniform int   uSampleCountMin = 16;
uniform int   uSampleCountMax = 32;
uniform float uEccentricity   = 0.2;

const float EPSILON = 1e-5;

// ── 기존 함수들 완전 동일 ────────────────────────────────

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

vec2 GetPrevUV(vec2 uv)
{
    // 구름은 항상 far plane → z = 0.9999 고정
    vec4 ndcPos   = vec4(uv * 2.0 - 1.0, 0.9999, 1.0);
    vec4 worldPos = uInvVP * ndcPos;
         worldPos /= worldPos.w;

    vec4 prevClip = uPrevVP * worldPos;
    vec2 prevUV   = prevClip.xy / prevClip.w * 0.5 + 0.5;
    return prevUV;
}

vec3 GetRayDir(vec2 uv)
{
    vec4 clipPos  = vec4(uv * 2.0 - 1.0, 1.0, 1.0);
    vec4 worldPos = camera.invVp * clipPos;
    return normalize(worldPos.xyz / worldPos.w - camera.cameraPos.xyz);
}

float atmo_scale(float fCos)
{
    float x   = 1.0 - clamp(fCos, -1.0, 1.0);
    float val = -0.00287 + x * (0.459 + x * (3.83 + x * (-6.80 + x * 5.25)));
    return u_ScaleDepth * exp(clamp(val, -20.0, 20.0));
}

float atmo_getRayleighPhase(float fCos2)
{
    return 0.75 * (1.0 + fCos2);
}

float atmo_getMiePhase(float fCos, float fCos2, float g, float g2)
{
    float denom = max(0.001, 1.0 + g2 - 2.0 * g * fCos);
    return 1.5 * ((1.0 - g2) / (2.0 + g2))
               * (1.0 + fCos2) / pow(denom, 1.5);
}

float atmo_scale_n(float fCos, float scaleDepth)
{
    float x   = 1.0 - clamp(fCos, -1.0, 1.0);
    float val = -0.00287 + x*(0.459 + x*(3.83 + x*(-6.80 + x*5.25)));
    return scaleDepth * exp(clamp(val, -20.0, 20.0));
}

vec3 computeAtmosphere(vec3 rayDir)
{
    vec3  camPosM        = camera.cameraPos.xyz - uEarthCenter;
    float fCameraHeightM = length(camPosM);

    if (fCameraHeightM < u_InnerRadius + 1.0)
        fCameraHeightM = u_InnerRadius + 1.0;

    float invInner  = 1.0 / u_InnerRadius;
    vec3  v3Start   = normalize(camPosM) * (fCameraHeightM * invInner);
    float fCameraHeight = fCameraHeightM * invInner;

    float nOuterRadius = u_OuterRadius * invInner;
    float nInnerRadius = 1.0;
    float nScale       = 1.0 / (nOuterRadius - nInnerRadius);
    float nScaleOverSD = nScale / u_ScaleDepth;

    vec2 outerHit = RaySphereIntersect(v3Start, rayDir, vec3(0.0), nOuterRadius);
    if (outerHit.y <= 0.0) return vec3(0.0);

    float fFar = outerHit.y;
    vec2 innerHit = RaySphereIntersect(v3Start, rayDir, vec3(0.0), nInnerRadius);
    if (innerHit.x > 0.0) fFar = min(fFar, innerHit.x);
    if (fFar <= 0.0) return vec3(0.0);

    float fDepthArg    = nScaleOverSD * (nInnerRadius - fCameraHeight);
    float fDepth       = exp(clamp(fDepthArg, -20.0, 20.0));
    fDepth             = clamp(fDepth, 0.0, 1.0);
    float fStartAngle  = dot(rayDir, v3Start) / fCameraHeight;
    float fStartOffset = fDepth * atmo_scale_n(fStartAngle, u_ScaleDepth);

    float fSampleLength = fFar / u_SamplesF;
    float fScaledLength = fSampleLength * nScale;
    vec3  v3SampleRay   = rayDir * fSampleLength;
    vec3  v3SamplePoint = v3Start + v3SampleRay * 0.5;

    vec3 v3FrontColor = vec3(0.0);
    int  nSamples     = int(u_SamplesF);
    vec3 lightDir     = normalize(lighting.lightDirection.xyz);

    for (int i = 0; i < nSamples; i++)
    {
        float fHeight      = length(v3SamplePoint);
        float fSampleDepth = exp(clamp(nScaleOverSD * (nInnerRadius - fHeight),
                                       -20.0, 20.0));
        fSampleDepth = clamp(fSampleDepth, 0.0, 1.0);

        float fLightAngle  = dot(lightDir, v3SamplePoint) / fHeight;
        float fCameraAngle = dot(rayDir,   v3SamplePoint) / fHeight;

        float fScatter = fStartOffset
                       + fSampleDepth * (atmo_scale_n(fLightAngle,  u_ScaleDepth)
                                       - atmo_scale_n(fCameraAngle, u_ScaleDepth));

        vec3 v3Attenuate = exp(clamp(-fScatter * (u_InvWavelength * u_Kr4PI + u_Km4PI),
                                     -20.0, 0.0));
        v3FrontColor   += v3Attenuate * (fSampleDepth * fScaledLength);
        v3SamplePoint  += v3SampleRay;
    }

    vec3  rayleigh = v3FrontColor * (u_InvWavelength * u_KrESun);
    vec3  mie      = v3FrontColor * u_KmESun;

    float fCos  = dot(-lightDir, rayDir);
    float fCos2 = fCos * fCos;

    vec3 color = atmo_getRayleighPhase(fCos2) * rayleigh
               + atmo_getMiePhase(fCos, fCos2, u_G, u_G2) * mie;

    return 1.0 - exp(-u_Exposure * color);
}


float Remap(float v, float oMin, float oMax, float nMin, float nMax)
{
    return nMin + clamp((v - oMin) / (oMax - oMin + EPSILON), 0.0, 1.0)
                * (nMax - nMin);
}

vec2 GetCloudShellInterval(vec3 camPos, vec3 rayDir)
{
    float distFromCenter = length(camPos - uEarthCenter);
    vec2 hitInner = RaySphereIntersect(camPos, rayDir,
                        uEarthCenter, uAtmosphereInnerRadius);
    vec2 hitOuter = RaySphereIntersect(camPos, rayDir,
                        uEarthCenter, uAtmosphereOuterRadius);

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

float SampleDensityLow(vec3 p)
{
    float heightFrac = clamp(
        (length(p - uEarthCenter) - uAtmosphereInnerRadius)
        / (uAtmosphereOuterRadius - uAtmosphereInnerRadius),
        0.0, 1.0);

    if (heightFrac <= 0.0 || heightFrac >= 1.0) return 0.0;

    vec3 wind = uWindDir * uTime * uCloudSpeed;
    vec3 uvw  = (p + wind) * uCloudScale;
    vec4 lf   = textureLod(uLowFreqNoise, uvw, 0.0);

    float lfFBM = lf.g * 0.500 + lf.b * 0.312 + lf.a * 0.188;
    float base  = Remap(lf.r, 1.0 - lfFBM, 1.0, 0.0, 1.0);

    // 변경 (적운: 중간에 집중, 위아래 급격히 감소)
    float heightGrad = max(0.0,
        Remap(heightFrac, 0.0, 0.2, 0.0, 1.0) *   // 아래 급격히 증가
        Remap(heightFrac, 0.4, 0.8, 1.0, 0.0));    // 위 급격히 감소

    // ★ 추가: 제곱으로 더 뾰족하게
    heightGrad = heightGrad * heightGrad;
    base *= heightGrad;

    float finalCloud = Remap(base, 1.0 - uGlobalCoverage, 1.0, 0.0, 1.0)
                     * uGlobalCoverage;
    return max(0.0, finalCloud);
}

// ── 구름 적분 ─────────────────────────────────────────────
vec4 RaymarchCloud(vec3 camPos, vec3 rayDir, float sceneDist)
{
    vec2  interval = GetCloudShellInterval(camPos, rayDir);
    float tStart   = interval.x;
    float tEnd     = min(interval.y, sceneDist);

    if (tStart >= tEnd || tEnd <= 0.0) return vec4(0.0);

    // ★ 수평선 아티팩트 개선
    // rayDir.z가 작을수록(수평에 가까울수록) 구간이 길어짐
    // → 구간 길이 자체를 기반으로 샘플 수 결정
    float intervalLen = tEnd - tStart;
    float horizBlend  = 1.0 - abs(rayDir.z);

    // 수평선 근처는 샘플 수 대폭 증가
    // 단, 체커보드로 25%만 실행이므로 비용 부담 낮음
    int sampleCnt = int(mix(
        float(uSampleCountMin),
        float(uSampleCountMax) * 2.0,   // ★ 수평선 최대 2배
        clamp(horizBlend * horizBlend, 0.0, 1.0)));  // ★ 제곱으로 급격히 증가

    // ★ 추가: 구간이 너무 길면 스텝 크기 자동 조정
    float maxStepSize = 500.0;   // 최대 스텝 500m
    float stepSize    = min((tEnd - tStart) / float(sampleCnt), maxStepSize);
    sampleCnt         = int((tEnd - tStart) / stepSize);  // 재계산
    sampleCnt         = clamp(sampleCnt, uSampleCountMin, uSampleCountMax * 4);

    vec3  sunDir         = lighting.lightDirection.xyz;
    vec3  p              = camPos + rayDir * tStart;
    float transmittance  = 1.0;
    float totalLight     = 0.0;
    float totalDensity   = 0.0;
    float cachedLight    = 1.0;
    int   expensiveCount = 0;

    for (int i = 0; i < sampleCnt; i++)
    {
        float cheapDensity = SampleDensityLow(p);

        if (cheapDensity > 0.0)
        {
            float heightFrac = clamp(
                (length(p - uEarthCenter) - uAtmosphereInnerRadius)
                / (uAtmosphereOuterRadius - uAtmosphereInnerRadius),
                0.0, 1.0);

            // HighFreq 디테일
            vec3 uvwHigh = (p + uWindDir * uTime * uCloudSpeed) * uCloudScale * 6.0;
            vec4 hf      = textureLod(uHighFreqNoise, uvwHigh, 0.0);
            float hfFBM  = hf.r * 0.625 + hf.g * 0.25 + hf.b * 0.125;
            float hfMod  = mix(hfFBM, 1.0 - hfFBM,
                               clamp(heightFrac * 10.0, 0.0, 1.0));
            float sd = max(0.0, Remap(cheapDensity, hfMod * 0.2, 1.0, 0.0, 1.0));

            if (sd > 0.0)
            {
                transmittance *= exp(-sd * stepSize * 0.002);

                // 라이팅 (16스텝마다 갱신)
                if (expensiveCount % 16 == 0)
                {
                    float dLight = 0.0;
                    vec3  lp     = p;
                    for (int j = 0; j < 3; j++)
                    {
                        lp     += sunDir * 100.0;
                        dLight += max(0.0, SampleDensityLow(lp));
                    }
                    cachedLight = max(exp(-dLight * 8.0), 0.15);
                }
                expensiveCount++;

                totalLight   += cachedLight * sd;
                totalDensity += sd;
            }
        }

        if (transmittance < 0.03) break;
        p += rayDir * stepSize;
    }

    float alpha  = clamp(1.0 - transmittance, 0.0, 1.0);

    // ★ 수평선 페이드 아웃
    // rayDir.z 가 0에 가까울수록(수평) alpha를 0으로
    float horizFade = clamp(abs(rayDir.z) * 8.0, 0.0, 1.0);
    //                                      ↑ 8.0: 페이드 시작 각도 조정
    //  rayDir.z = 0.0  → horizFade = 0.0 (완전 투명)
    //  rayDir.z = 0.1  → horizFade = 0.8
    //  rayDir.z = 0.15 → horizFade = 1.0 (완전 불투명)
    alpha *= horizFade;

    float avgLight = totalDensity > 0.0 ? totalLight / totalDensity : 0.0;

    // Henyey-Greenstein Phase Function (태양 방향 산란 강조)
    float cosTheta = dot(rayDir, sunDir);
    float g        = uEccentricity;
    float g2       = g * g;
    float HG       = (1.0 - g2)
                   / pow(max(1.0 + g2 - 2.0 * g * cosTheta, 0.001), 1.5);
    HG = max(HG * 0.25, 0.0);   // 0.25 = 1/(4π) 정규화 근사

    // Powder Effect (구름 밑면 어둡게)
    float powder = 1.0 - exp(-totalDensity * 0.1);
    powder       = mix(1.0, powder, 0.5);

    // 최종 색상
    vec3 sunColor     = lighting.lightColor.rgb  * avgLight * HG * powder;
    vec3 ambientColor = lighting.ambientColor.rgb * 1.0;
    vec3 color        = sunColor + ambientColor;

    float sunWhiteBalance = dot(sunDir, vec3(0.0, 0.0, 1.0)) * 0.8 + 0.2;   // 태양이 정오에 가까울수록 흰색 강조
    color = mix(color, vec3(1.0), sunWhiteBalance); 
    color = clamp(color * 1.0, 0.0, 1.0);                                   // 전체 밝기 조정
    return vec4(color, alpha);
}

void main()
{
    float depth = texture(uSceneDepth, vTexCoord).r;

    // ★ depth = 0 은 G-Buffer 미기록 픽셀 → 하늘로 처리
    bool isSky = (depth >= 0.999999 || depth <= 0.000001);

    // 체커보드
    ivec2 coord    = ivec2(gl_FragCoord.xy);
    int   pixelIdx = (coord.x % 2) + (coord.y % 2) * 2;

    // Reprojection UV
    vec2 prevUV      = GetPrevUV(vTexCoord);
    bool isValidPrev = !uIsFirstFrame &&
                       all(greaterThanEqual(prevUV, vec2(0.0))) &&
                       all(lessThanEqual   (prevUV, vec2(1.0)));

    // 담당 아닌 픽셀
    if (pixelIdx != uFrameIndex)
    {
        if (!isValidPrev)
        {
            vec3 rayDir  = GetRayDir(vTexCoord);
            fragColor = vec4(computeAtmosphere(rayDir), 1.0);
            return;
        }
        fragColor = texture(uHistoryTex, prevUV);
        return;
    }

    // 담당 픽셀
    vec3 rayDir  = GetRayDir(vTexCoord);
    vec3 camPos  = camera.cameraPos.xyz;
    vec2 interval = GetCloudShellInterval(camPos, rayDir);
    bool hasCloudInterval = (interval.x < interval.y && interval.y > 0.0);

    // ★ 지형 픽셀이고 구름 구간도 없으면 discard
    if (!isSky && !hasCloudInterval)
    {
        discard;
        return;
    }

    vec3 skyColor = isSky ? computeAtmosphere(rayDir) : vec3(0.0);

    float sceneDist = isSky ? 1e10 : depth * 100000.0;
    vec4  cloud     = hasCloudInterval
                    ? RaymarchCloud(camPos, rayDir, sceneDist)
                    : vec4(0.0);

    vec3  finalColor;
    float finalAlpha;

    if (isSky)
    {
        finalColor = mix(skyColor, cloud.rgb, cloud.a);
        finalAlpha = 1.0;
    }
    else
    {
        finalColor = cloud.rgb;
        finalAlpha = cloud.a;
    }

    vec4 current = vec4(finalColor, finalAlpha);

    if (!isValidPrev) { fragColor = current; return; }

    vec4 history = texture(uHistoryTex, prevUV);
    vec2 texel   = 2.0 / vec2(textureSize(uHistoryTex, 0));
    vec4 s0 = texture(uHistoryTex, prevUV + vec2(-texel.x,       0));
    vec4 s1 = texture(uHistoryTex, prevUV + vec2( texel.x,       0));
    vec4 s2 = texture(uHistoryTex, prevUV + vec2(      0, -texel.y));
    vec4 s3 = texture(uHistoryTex, prevUV + vec2(      0,  texel.y));
    vec4 minN = min(min(s0, s1), min(s2, s3));
    vec4 maxN = max(max(s0, s1), max(s2, s3));
    history   = clamp(history, minN, maxN);

    float velocity = length(vTexCoord - prevUV);
    float alpha    = mix(0.15, 0.9, clamp(velocity * 40.0, 0.0, 1.0));

    fragColor = mix(history, current, alpha);
}