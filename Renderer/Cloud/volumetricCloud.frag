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
    vec3  lightDirection;   // 태양 → 지표 단위벡터
    float _pad2;
    vec3  lightColor;
    float _pad3;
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

vec3 computeAtmosphere(vec3 rayDir)
{
    vec3  v3Start       = camera.cameraPos.xyz - uEarthCenter;
    float fCameraHeight = length(v3Start);

    vec2 outerHit = RaySphereIntersect(v3Start, rayDir, vec3(0.0), u_OuterRadius);
    if (outerHit.y <= 0.0) return vec3(0.0);

    float fFar    = outerHit.y;
    vec2 innerHit = RaySphereIntersect(v3Start, rayDir, vec3(0.0), u_InnerRadius);
    if (innerHit.x > 0.0) fFar = min(fFar, innerHit.x);
    if (fFar <= 0.0) return vec3(0.0);

    float fDepth       = exp((u_InnerRadius - fCameraHeight) / u_ScaleDepth);
    float fStartAngle  = dot(rayDir, v3Start) / fCameraHeight;
    float fStartOffset = fDepth * atmo_scale(fStartAngle);

    float fSampleLength = fFar / u_SamplesF;
    float fScaledLength = fSampleLength * u_Scale;
    vec3  v3SampleRay   = rayDir * fSampleLength;
    vec3  v3SamplePoint = v3Start + v3SampleRay * 0.5;

    vec3 v3FrontColor = vec3(0.0);
    int  nSamples     = int(u_SamplesF);

    for (int i = 0; i < nSamples; i++)
    {
        float fHeight      = length(v3SamplePoint);
        float fSampleDepth = exp(u_ScaleOverScaleDepth * (u_InnerRadius - fHeight));
        float fLightAngle  = dot(lighting.lightDirection, v3SamplePoint) / fHeight;
        float fCameraAngle = dot(rayDir, v3SamplePoint) / fHeight;
        float fScatter     = fStartOffset
                           + fSampleDepth * (atmo_scale(fLightAngle) - atmo_scale(fCameraAngle));
        vec3 v3Attenuate   = exp(-fScatter * (u_InvWavelength * u_Kr4PI + u_Km4PI));
        v3FrontColor      += v3Attenuate * (fSampleDepth * fScaledLength);
        v3SamplePoint     += v3SampleRay;
    }

    vec3  rayleigh = v3FrontColor * (u_InvWavelength * u_KrESun);
    vec3  mie      = v3FrontColor * u_KmESun;
    float fCos     = dot(-lighting.lightDirection, rayDir);
    float fCos2    = fCos * fCos;
    vec3  color    = atmo_getRayleighPhase(fCos2) * rayleigh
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