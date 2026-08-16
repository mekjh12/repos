#version 450 core

layout(location = 0) out vec4 fragColor;

// 카메라 UBO
layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;    mat4 proj;    mat4 vp;
    mat4 invVp;   vec4 cameraPos;
} camera;

// 광원 UBO
layout(std140, binding = 1) uniform LightingBlock {
    vec4 ambientColor;      // rgb: ambientColor,   a: ambientIntensity
    vec4 lightDirection;    // xyz: lightDirection, w: unused
    vec4 lightColor;        // rgb: sunColor,       a: sunIntensity
} lighting;

in vec2 vTexCoord;

uniform sampler2D uSceneDepth;

// ── O'Neil 대기 산란 파라미터 ──────────────────────────────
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

uniform vec3  uEarthCenter;

// ── 공통 유틸 ──────────────────────────────────────────────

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

vec3 GetRayDir(vec2 uv)
{
    vec4 clipPos  = vec4(uv * 2.0 - 1.0, 1.0, 1.0);
    vec4 worldPos = camera.invVp * clipPos;
    return normalize(worldPos.xyz / worldPos.w - camera.cameraPos.xyz);
}

// ── O'Neil 대기 산란 ───────────────────────────────────────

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

// 기존 atmo_scale은 그대로 두고 정규화 버전 추가
float atmo_scale_n(float fCos, float scaleDepth)
{
    float x   = 1.0 - clamp(fCos, -1.0, 1.0);
    float val = -0.00287 + x*(0.459 + x*(3.83 + x*(-6.80 + x*5.25)));
    return scaleDepth * exp(clamp(val, -20.0, 20.0));
}

vec3 computeAtmosphere(vec3 rayDir)
{
    // ── 1. 정규화: 모든 거리를 InnerRadius 기준 비율로 변환 ──
    // O'Neil 원본은 지구반지름=1.0 단위계 기준임
    // 미터 단위 그대로 쓰면 exp() 인자가 수백만이 되어 산란이 0이 됨
    vec3  camPosM       = camera.cameraPos.xyz - uEarthCenter; // 미터 단위 카메라 벡터
    float fCameraHeightM = length(camPosM);

    // 지표 아래 방어 (최소 1m 위)
    if (fCameraHeightM < u_InnerRadius + 1.0)
        fCameraHeightM = u_InnerRadius + 1.0;

    // ✅ 정규화 (이후 모든 계산은 이 단위계로)
    float invInner  = 1.0 / u_InnerRadius;
    vec3  v3Start   = normalize(camPosM) * (fCameraHeightM * invInner);
    float fCameraHeight = fCameraHeightM * invInner;            // ≈ 1.000xxx

    float nOuterRadius = u_OuterRadius * invInner;              // ≈ 1.01572
    float nInnerRadius = 1.0;
    float nScale       = 1.0 / (nOuterRadius - nInnerRadius);  // ≈ 63.56
    float nScaleOverSD = nScale / u_ScaleDepth;                 // ≈ 254.24

    // ── 2. Ray-Sphere Intersection (정규화 단위) ──────────────
    vec2 outerHit = RaySphereIntersect(v3Start, rayDir, vec3(0.0), nOuterRadius);
    if (outerHit.y <= 0.0) return vec3(0.0);

    float fFar = outerHit.y;

    vec2 innerHit = RaySphereIntersect(v3Start, rayDir, vec3(0.0), nInnerRadius);
    if (innerHit.x > 0.0) fFar = min(fFar, innerHit.x);
    if (fFar <= 0.0) return vec3(0.0);

    // ── 3. 시작점 광학적 깊이 ────────────────────────────────
    float fDepthArg    = nScaleOverSD * (nInnerRadius - fCameraHeight);
    float fDepth       = exp(clamp(fDepthArg, -20.0, 20.0));  // ✅ 양방향 clamp
    fDepth             = clamp(fDepth, 0.0, 1.0);
    float fStartAngle  = dot(rayDir, v3Start) / fCameraHeight;
    float fStartOffset = fDepth * atmo_scale_n(fStartAngle, u_ScaleDepth);

    // ── 4. 레이마칭 ──────────────────────────────────────────
    float fSampleLength = fFar / u_SamplesF;
    float fScaledLength = fSampleLength * nScale;
    vec3  v3SampleRay   = rayDir * fSampleLength;
    vec3  v3SamplePoint = v3Start + v3SampleRay * 0.5;

    vec3 v3FrontColor   = vec3(0.0);
    int  nSamples       = int(u_SamplesF);

    vec3 lightDir = normalize(lighting.lightDirection.xyz);

    for (int i = 0; i < nSamples; i++)
    {
        float fHeight      = length(v3SamplePoint);
        float fSampleDepth = exp(clamp(nScaleOverSD * (nInnerRadius - fHeight), 
                                       -20.0, 20.0));           // ✅ clamp 추가
        fSampleDepth = clamp(fSampleDepth, 0.0, 1.0);

        float fLightAngle  = dot(lightDir, v3SamplePoint) / fHeight;
        float fCameraAngle = dot(rayDir,   v3SamplePoint) / fHeight;

        float fScatter = fStartOffset
                       + fSampleDepth * (atmo_scale_n(fLightAngle,  u_ScaleDepth)
                                       - atmo_scale_n(fCameraAngle, u_ScaleDepth));

        vec3 v3Attenuate = exp(clamp(-fScatter * (u_InvWavelength * u_Kr4PI + u_Km4PI),
                                     -20.0, 0.0));              // ✅ Attenuate clamp
        v3FrontColor    += v3Attenuate * (fSampleDepth * fScaledLength);
        v3SamplePoint   += v3SampleRay;
    }

    // ── 5. 위상 함수 적용 ────────────────────────────────────
    vec3  rayleigh = v3FrontColor * (u_InvWavelength * u_KrESun);
    vec3  mie      = v3FrontColor * u_KmESun;

    float fCos  = dot(-lightDir, rayDir);
    float fCos2 = fCos * fCos;

    vec3 color = atmo_getRayleighPhase(fCos2) * rayleigh
               + atmo_getMiePhase(fCos, fCos2, u_G, u_G2) * mie;

    return 1.0 - exp(-u_Exposure * color);
}

// ── 메인 ───────────────────────────────────────────────────

void main()
{
    vec3  rayDir = GetRayDir(vTexCoord);
    float depth  = texture(uSceneDepth, vTexCoord).r;

    if (depth >= 0.999999f)
    {
        // 하늘 픽셀 → 대기 산란
        vec3 skyColor = computeAtmosphere(rayDir);
        fragColor = vec4(skyColor, 1.0); 
    }
    else
    {
        discard;  // ← 지형 픽셀은 건드리지 않음
    }
}