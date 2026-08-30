#version 450 core

// ── 출력 ────────────────────────────────────────────────────────
layout(location = 0) out vec4  fragColor;
layout(location = 1) out float cloudDepth;

// ── 입력 ────────────────────────────────────────────────────────
in vec2 vTexCoord;

// ── UBO ─────────────────────────────────────────────────────────
layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;              // 뷰 행렬
    mat4 proj;              // 투영 행렬
    mat4 vp;                // 뷰-투영 행렬
    mat4 invVp;             // 역 뷰-투영 (ray 생성용)
    vec4 cameraPos;         // 월드 카메라 위치 (w 미사용)
} camera;

layout(std140, binding = 1) uniform LightingBlock {
    vec4 ambientColor;      // 환경광 색상
    vec4 lightDirection;    // 태양 방향 (정규화, xyz)
    vec4 lightColor;        // 태양광 색상
} lighting;

layout(std140, binding = 2) uniform AtmosphereBlock {
    vec4  invWavelength;        // 파장 역수^4 (Rayleigh 산란 계수, w 패딩)
    float innerRadius;          // 지구 반경 (m)
    float outerRadius;          // 대기권 상단 반경 (m)
    float krESun;               // Kr * ESun (Rayleigh 산란 강도)
    float kmESun;               // Km * ESun (Mie 산란 강도)
    float kr4PI;                // Kr * 4π
    float km4PI;                // Km * 4π
    float scale;                // 1 / (outerRadius - innerRadius)
    float scaleDepth;           // 광학 깊이 기준 고도 비율
    float scaleOverScaleDepth;  // scale / scaleDepth
    float samplesF;             // 대기 적분 샘플 수 (float)
    float g;                    // Mie 비대칭 계수
    float g2;                   // g^2
    float exposure;             // 톤맵 노출값
    float _pad;                 // std140 패딩
} atmo;

layout(std140, binding = 3) uniform CloudBlock {
    vec4  earthCenter;              // 지구 중심 월드 좌표 (w 패딩)
    vec4  windDir;                  // 바람 방향 (정규화, w 패딩)
    float atmosphereInnerRadius;    // 구름 쉘 하단 반경 (지구 반경 + 구름 하단 고도)
    float atmosphereOuterRadius;    // 구름 쉘 상단 반경 (지구 반경 + 구름 상단 고도)
    float cloudScale;               // 노이즈 UVW 스케일
    float globalCoverage;           // 전역 구름 양 [0,1]
    float cloudSpeed;               // 바람 이동 속도 (m/s)
    float eccentricity;             // Henyey-Greenstein 비대칭 계수
    float oversampleFactor;         // 광각 오버샘플 배율 (>1.0)
    float _pad;                     // std140 패딩
    int   sampleCountMin;           // 레이마치 최소 샘플 수
    int   sampleCountMax;           // 레이마치 최대 샘플 수
} cloud;

// ── Sampler ──────────────────────────────────────────────────────
uniform sampler2D uSceneDepth;      // G-Buffer 선형 깊이
uniform sampler2D uHistoryTex;      // 이전 프레임 구름 결과 (TAA)
uniform sampler3D uLowFreqNoise;    // 저주파 Perlin-Worley 노이즈 (베이스 형태)
uniform sampler3D uHighFreqNoise;   // 고주파 Worley 노이즈 (디테일 침식)

// ── 프레임 종속 개별 uniform ─────────────────────────────────────
uniform mat4  uPrevVP;              // 이전 프레임 VP (리프로젝션용, 매 프레임 변경)
uniform float uTime;                // 경과 시간 (초, 바람 애니메이션)
uniform int   uFrameIndex;          // 체커보드 인덱스 0~3 (담당 픽셀 선택)
uniform int   uIsFirstFrame;        // 첫 프레임 여부 (히스토리 무효화)

// ── 상수 ─────────────────────────────────────────────────────────
const float EPSILON = 1e-5;

// ── 전방 선언 ────────────────────────────────────────────────────
vec2  RaySphereIntersect(vec3 origin, vec3 dir, vec3 center, float radius);
vec3  GetRayDir(vec2 uv);
float atmo_getRayleighPhase(float fCos2);
float atmo_getMiePhase(float fCos, float fCos2, float g, float g2);
float atmo_scale_n(float fCos, float scaleDepth);
vec3  computeAtmosphere(vec3 rayDir);
float Remap(float v, float oMin, float oMax, float nMin, float nMax);
vec2  GetCloudShellInterval(vec3 camPos, vec3 rayDir);
float SampleDensityLow(vec3 p);
vec4  RaymarchCloud(vec3 camPos, vec3 rayDir, float sceneDist);

// ════════════════════════════════════════════════════════════════
void main()
{
    vec2 screenUV = (vTexCoord - 0.5) * cloud.oversampleFactor + 0.5;

    vec3 rayDir = GetRayDir(screenUV);
    vec3 camPos = camera.cameraPos.xyz;

    vec2 earthHit = RaySphereIntersect(camPos, rayDir, cloud.earthCenter.xyz, 6356000);
    bool isSky    = !(earthHit.x < earthHit.y && earthHit.x > 0.0);

    vec2  interval         = GetCloudShellInterval(camPos, rayDir);
    bool  hasCloudInterval = (interval.x < interval.y && interval.y > 0.0);
    float cloudMid         = hasCloudInterval ? (interval.x + interval.y) * 0.5 : 99999.0;

    // 구름 깊이: [0,1] 범위로 정규화 (시작점부터 구름 쉘 하단까지, 지평선으로 갈수록 1.0)
    cloudDepth = hasCloudInterval ? interval.x / 6356000.0 : 1.0;

    vec3  cloudWorldPos = camPos + rayDir * cloudMid;
    vec4  prevClip      = uPrevVP * vec4(cloudWorldPos, 1.0);
    vec2  prevUV2d      = prevClip.xy / prevClip.w * 0.5 + 0.5;
    float margin        = (1.0 - 1.0 / cloud.oversampleFactor) * 0.5;
    vec2  prevUV2dTex   = prevUV2d * (1.0 / cloud.oversampleFactor) + margin;

    float velocity = length(screenUV - prevUV2d);

    bool isValidPrev = (uIsFirstFrame == 0) &&
                       all(greaterThanEqual(prevUV2dTex, vec2(0.0))) &&
                       all(lessThanEqual   (prevUV2dTex, vec2(1.0))) &&
                       velocity < 0.1;

    ivec2 coord    = ivec2(gl_FragCoord.xy);
    int   pixelIdx = (coord.x % 2) + (coord.y % 2) * 2;

    if (pixelIdx != uFrameIndex)
    {
        fragColor = isValidPrev
                  ? texture(uHistoryTex, prevUV2dTex)
                  : (isSky ? vec4(computeAtmosphere(rayDir), 1.0) : vec4(0.0));
        return;
    }

    // ── 담당 픽셀: 풀 계산 ──────────────────────────────────────
    vec3 skyColor = computeAtmosphere(rayDir);
    vec4 cloudCol = hasCloudInterval ? RaymarchCloud(camPos, rayDir, 1e10) : vec4(0.0);

    vec3  finalColor = mix(skyColor, cloudCol.rgb, cloudCol.a);
    float finalAlpha = isSky ? 1.0 : cloudCol.a;
    vec4  current    = vec4(finalColor, finalAlpha);

    if (!isValidPrev)
    {
        fragColor = current;
        return;
    }

    // TAA 히스토리 클램핑 + 블렌딩
    vec4 history = texture(uHistoryTex, prevUV2dTex);
    vec2 texel   = 1.0 / vec2(textureSize(uHistoryTex, 0));

    vec4 s0 = texture(uHistoryTex, prevUV2dTex + vec2(-texel.x,  0.0     ));
    vec4 s1 = texture(uHistoryTex, prevUV2dTex + vec2( texel.x,  0.0     ));
    vec4 s2 = texture(uHistoryTex, prevUV2dTex + vec2( 0.0,     -texel.y ));
    vec4 s3 = texture(uHistoryTex, prevUV2dTex + vec2( 0.0,      texel.y ));
    vec4 s4 = texture(uHistoryTex, prevUV2dTex + vec2(-texel.x, -texel.y ));
    vec4 s5 = texture(uHistoryTex, prevUV2dTex + vec2( texel.x, -texel.y ));
    vec4 s6 = texture(uHistoryTex, prevUV2dTex + vec2(-texel.x,  texel.y ));
    vec4 s7 = texture(uHistoryTex, prevUV2dTex + vec2( texel.x,  texel.y ));
    vec4 minN = min(min(min(s0, s1), min(s2, s3)), min(min(s4, s5), min(s6, s7)));
    vec4 maxN = max(max(max(s0, s1), max(s2, s3)), max(max(s4, s5), max(s6, s7)));

    history = clamp(history, minN, maxN);

    float blendAlpha = mix(0.05, 1.0, clamp(velocity * 25.0, 0.0, 1.0));
    fragColor = mix(history, current, blendAlpha);
}

// ════════════════════════════════════════════════════════════════
// 함수 구현
// ════════════════════════════════════════════════════════════════

vec2 RaySphereIntersect(vec3 origin, vec3 dir, vec3 center, float radius)
{
    vec3  oc    = origin - center;
    float b     = dot(dir, oc);
    float c     = dot(oc, oc) - radius * radius;
    float h     = b * b - c;
    if (h < 0.0) return vec2(1e10, -1e10);
    float sqrtH = sqrt(h);
    return vec2(-b - sqrtH, -b + sqrtH);
}

vec3 GetRayDir(vec2 uv)
{
    vec4 clipPos  = vec4(uv * 2.0 - 1.0, 1.0, 1.0);
    vec4 worldPos = camera.invVp * clipPos;
    return normalize(worldPos.xyz / worldPos.w - camera.cameraPos.xyz);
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
    float val = -0.00287 + x * (0.459 + x * (3.83 + x * (-6.80 + x * 5.25)));
    return scaleDepth * exp(clamp(val, -20.0, 20.0));
}

vec3 computeAtmosphere(vec3 rayDir)
{
    vec3  camPosRelative = camera.cameraPos.xyz - cloud.earthCenter.xyz;
    float fCameraHeightM = max(length(camPosRelative), atmo.innerRadius + 1.0);

    float invInner      = 1.0 / atmo.innerRadius;
    vec3  v3Start       = normalize(camPosRelative) * (fCameraHeightM * invInner);
    float fCameraHeight = fCameraHeightM * invInner;

    float nOuterRadius  = atmo.outerRadius * invInner;
    float nInnerRadius  = 1.0;
    float nScale        = 1.0 / (nOuterRadius - nInnerRadius);
    float nScaleOverSD  = nScale / atmo.scaleDepth;

    vec2 outerHit = RaySphereIntersect(v3Start, rayDir, vec3(0.0), nOuterRadius);
    if (outerHit.y <= 0.0) return vec3(0.0);

    float fFar    = outerHit.y;
    vec2  innerHit = RaySphereIntersect(v3Start, rayDir, vec3(0.0), nInnerRadius);
    if (innerHit.x > 0.0) fFar = min(fFar, innerHit.x);
    if (fFar <= 0.0) return vec3(0.0);

    float fDepth       = clamp(exp(clamp(nScaleOverSD * (nInnerRadius - fCameraHeight), -20.0, 20.0)), 0.0, 1.0);
    float fStartAngle  = dot(rayDir, v3Start) / fCameraHeight;
    float fStartOffset = fDepth * atmo_scale_n(fStartAngle, atmo.scaleDepth);

    float fSampleLength = fFar / atmo.samplesF;
    float fScaledLength = fSampleLength * nScale;
    vec3  v3SampleRay   = rayDir * fSampleLength;
    vec3  v3SamplePoint = v3Start + v3SampleRay * 0.5;

    vec3 v3FrontColor = vec3(0.0);
    int  nSamples     = int(atmo.samplesF);
    vec3 lightDir     = normalize(lighting.lightDirection.xyz);

    for (int i = 0; i < nSamples; i++)
    {
        float fHeight      = length(v3SamplePoint);
        float fSampleDepth = clamp(exp(clamp(nScaleOverSD * (nInnerRadius - fHeight), -20.0, 20.0)), 0.0, 1.0);

        float fLightAngle  = dot(lightDir, v3SamplePoint) / fHeight;
        float fCameraAngle = dot(rayDir,   v3SamplePoint) / fHeight;

        float fScatter = fStartOffset
                       + fSampleDepth * (atmo_scale_n(fLightAngle,  atmo.scaleDepth)
                                       - atmo_scale_n(fCameraAngle, atmo.scaleDepth));

        vec3 v3Attenuate = exp(clamp(-fScatter * (atmo.invWavelength.xyz * atmo.kr4PI + atmo.km4PI), -20.0, 0.0));
        v3FrontColor    += v3Attenuate * (fSampleDepth * fScaledLength);
        v3SamplePoint   += v3SampleRay;
    }

    vec3  rayleigh = v3FrontColor * (atmo.invWavelength.xyz * atmo.krESun);
    vec3  mie      = v3FrontColor * atmo.kmESun;

    float fCos  = dot(-lightDir, rayDir);
    float fCos2 = fCos * fCos;

    vec3 color = atmo_getRayleighPhase(fCos2) * rayleigh
               + atmo_getMiePhase(fCos, fCos2, atmo.g, atmo.g2) * mie;

    return 1.0 - exp(-atmo.exposure * color);
}

float Remap(float v, float oMin, float oMax, float nMin, float nMax)
{
    return nMin + clamp((v - oMin) / (oMax - oMin + EPSILON), 0.0, 1.0) * (nMax - nMin);
}

vec2 GetCloudShellInterval(vec3 camPos, vec3 rayDir)
{
    float distFromCenter = length(camPos - cloud.earthCenter.xyz);
    vec2  hitInner       = RaySphereIntersect(camPos, rayDir, cloud.earthCenter.xyz, cloud.atmosphereInnerRadius);
    vec2  hitOuter       = RaySphereIntersect(camPos, rayDir, cloud.earthCenter.xyz, cloud.atmosphereOuterRadius);

    // ① 대기권 밖
    if (distFromCenter > cloud.atmosphereOuterRadius)
    {
        if (hitOuter.x > hitOuter.y) return vec2(1.0, -1.0);

        float near = max(0.0, hitOuter.x);
        float far  = hitOuter.y;
        if (hitInner.x <= hitInner.y && hitInner.x > near)
            far = min(far, hitInner.x);

        return vec2(near, far);
    }
    // ② 지표 근처 (내부 구 안)
    else if (distFromCenter < cloud.atmosphereInnerRadius)
    {
        if (hitOuter.x > hitOuter.y) return vec2(1.0, -1.0);
        if (hitInner.x > hitInner.y) return vec2(1.0, -1.0);

        float near = max(0.0, hitInner.y);
        if (near >= hitOuter.y) return vec2(1.0, -1.0);

        return vec2(near, hitOuter.y);
    }
    // ③ 구름 속 (쉘 사이)
    else
    {
        float far = max(0.0, hitOuter.y);
        if (hitInner.x <= hitInner.y && hitInner.x > 0.0)
            far = min(far, hitInner.x);

        if (far <= 0.0) return vec2(1.0, -1.0);

        return vec2(0.0, far);
    }
}

float SampleDensityLow(vec3 p)
{
    float heightFrac = clamp(
        (length(p - cloud.earthCenter.xyz) - cloud.atmosphereInnerRadius)
        / (cloud.atmosphereOuterRadius - cloud.atmosphereInnerRadius),
        0.0, 1.0);

    if (heightFrac <= 0.0 || heightFrac >= 1.0) return 0.0;

    vec3 uvw = (p + cloud.windDir.xyz * uTime * cloud.cloudSpeed) * cloud.cloudScale;
    vec4 lf  = textureLod(uLowFreqNoise, uvw, 0.0);

    float lfFBM = lf.g * 0.500 + lf.b * 0.312 + lf.a * 0.188;
    float base  = Remap(lf.r, 1.0 - lfFBM, 1.0, 0.0, 1.0);

    float heightGrad = max(0.0,
        Remap(heightFrac, 0.0, 0.2, 0.0, 1.0) *
        Remap(heightFrac, 0.4, 0.8, 1.0, 0.0));
    heightGrad = heightGrad * heightGrad;
    base      *= heightGrad;

    return max(0.0, Remap(base, 1.0 - cloud.globalCoverage, 1.0, 0.0, 1.0) * cloud.globalCoverage);
}

vec4 RaymarchCloud(vec3 camPos, vec3 rayDir, float sceneDist)
{
    vec2  interval = GetCloudShellInterval(camPos, rayDir);
    float tStart   = interval.x;
    float tEnd     = min(interval.y, sceneDist);

    if (tStart >= tEnd || tEnd <= 0.0) return vec4(0.0);

    float horizBlend = 1.0 - abs(rayDir.z);
    int sampleCnt = int(mix(
        float(cloud.sampleCountMin),
        float(cloud.sampleCountMax) * 2.0,
        clamp(horizBlend * horizBlend, 0.0, 1.0)));

    float stepSize = min((tEnd - tStart) / float(sampleCnt), 500.0);
    sampleCnt      = clamp(int((tEnd - tStart) / stepSize),
                           cloud.sampleCountMin, cloud.sampleCountMax * 4);

    vec3  sunDir        = lighting.lightDirection.xyz;
    vec3  p             = camPos + rayDir * tStart;
    float transmittance = 1.0;
    float totalLight    = 0.0;
    float totalDensity  = 0.0;
    float cachedLight   = 1.0;

    for (int i = 0; i < sampleCnt; i++)
    {
        float cheapDensity = SampleDensityLow(p);

        if (cheapDensity > 0.0)
        {
            float heightFrac = clamp(
                (length(p - cloud.earthCenter.xyz) - cloud.atmosphereInnerRadius)
                / (cloud.atmosphereOuterRadius - cloud.atmosphereInnerRadius),
                0.0, 1.0);

            vec3  uvwHigh = (p + cloud.windDir.xyz * uTime * cloud.cloudSpeed) * cloud.cloudScale * 6.0;
            vec4  hf      = textureLod(uHighFreqNoise, uvwHigh, 0.0);
            float hfFBM   = hf.r * 0.625 + hf.g * 0.25 + hf.b * 0.125;
            float hfMod   = mix(hfFBM, 1.0 - hfFBM, clamp(heightFrac * 10.0, 0.0, 1.0));
            float sd      = max(0.0, Remap(cheapDensity, hfMod * 0.2, 1.0, 0.0, 1.0));

            if (sd > 0.0)
            {
                transmittance *= exp(-sd * stepSize * 0.002);

                if (i % 16 == 0)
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

                totalLight   += cachedLight * sd;
                totalDensity += sd;
            }
        }

        if (transmittance < 0.03) break;
        p += rayDir * stepSize;
    }

    float alpha     = clamp(1.0 - transmittance, 0.0, 1.0);
    float horizFade = clamp(abs(rayDir.z) * 8.0, 0.0, 1.0);
    alpha          *= horizFade;

    float avgLight = totalDensity > 0.0 ? totalLight / totalDensity : 0.0;

    float cosTheta = dot(rayDir, sunDir);
    float g        = cloud.eccentricity;
    float g2       = g * g;
    float HG       = max((1.0 - g2) / pow(max(1.0 + g2 - 2.0 * g * cosTheta, 0.001), 1.5), 0.0) * 0.25;

    float powder = mix(1.0, 1.0 - exp(-totalDensity * 0.1), 0.5);

    vec3 sunColor = lighting.lightColor.rgb * avgLight * HG * powder;
    vec3 color    = sunColor + lighting.ambientColor.rgb;

    float sunWhiteBalance = dot(sunDir, vec3(0.0, 0.0, 1.0)) * 0.8 + 0.2;
    color = clamp(mix(color, vec3(1.0), sunWhiteBalance), 0.0, 1.0);

    return vec4(color, alpha);
}