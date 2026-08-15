#version 430 core

in vec3 v_RayDir;
in vec2 v_TexCoord;

// 카메라
uniform vec3  u_CameraPos;
uniform float u_CameraHeight;
uniform float u_CameraHeight2;

// 태양
uniform vec3  u_LightDir;

// 파장
uniform vec3  u_InvWavelength;

// 반지름
uniform float u_InnerRadius;
uniform float u_OuterRadius;
uniform float u_OuterRadius2;

// 산란 상수
uniform float u_KrESun;
uniform float u_KmESun;
uniform float u_Kr4PI;
uniform float u_Km4PI;

// 스케일
uniform float u_Scale;
uniform float u_ScaleDepth;
uniform float u_ScaleOverScaleDepth;

// 샘플
uniform float u_SamplesF;

// 위상함수
uniform float u_G;
uniform float u_G2;

// HDR
uniform float u_Exposure;

layout(location = 0) out vec4 fragColor;

// ── 헬퍼 ─────────────────────────────────────────────

float scale(float fCos)
{
    float x = 1.0 - clamp(fCos, -1.0, 1.0);
    return u_ScaleDepth * exp(
        -0.00287 + x * (-0.459 + x * (-3.83 + x * (-0.657 + x * 5.25)))
    );
}

float getNearIntersection(vec3 pos, vec3 ray, float dist2, float radius2)
{
    float B   = 2.0 * dot(pos, ray);
    float C   = dist2 - radius2;
    float det = max(0.0, B * B - 4.0 * C);
    return 0.5 * (-B - sqrt(det));
}

float getFarIntersection(vec3 pos, vec3 ray, float dist2, float radius2)
{
    float B   = 2.0 * dot(pos, ray);
    float C   = dist2 - radius2;
    float det = max(0.0, B * B - 4.0 * C);
    return 0.5 * (-B + sqrt(det));
}

// ── 위상함수 ──────────────────────────────────────────

float getRayleighPhase(float fCos2)
{
    return 0.75 * (1.0 + fCos2);
}

float getMiePhase(float fCos, float fCos2)
{
    float denom = max(0.001, 1.0 + u_G2 - 2.0 * u_G * fCos);
    return 1.5 * ((1.0 - u_G2) / (2.0 + u_G2))
               * (1.0 + fCos2) / pow(denom, 1.5);
}

// ── 산란 적분: 우주에서 ───────────────────────────────

void scatterFromSpace(vec3 rayDir, out vec3 rayleigh, out vec3 mie)
{
    // 대기 외곽구 진입/탈출 교차
    float fNear = getNearIntersection(
        u_CameraPos, rayDir, u_CameraHeight2, u_OuterRadius2);
    float fFar  = getFarIntersection(
        u_CameraPos, rayDir, u_CameraHeight2, u_OuterRadius2);
    fFar = max(fFar, fNear); // 안전장치

    vec3  v3Start      = u_CameraPos + rayDir * fNear;
    fFar              -= fNear;

    float fStartAngle  = dot(rayDir, v3Start) / u_OuterRadius;
    float fStartDepth  = exp(-1.0 / u_ScaleDepth);
    float fStartOffset = fStartDepth * scale(fStartAngle);

    float fSampleLength = fFar / u_SamplesF;
    float fScaledLength = fSampleLength * u_Scale;
    vec3  v3SampleRay   = rayDir * fSampleLength;
    vec3  v3SamplePoint = v3Start + v3SampleRay * 0.5;

    vec3 v3FrontColor = vec3(0.0);
    int  nSamples     = int(u_SamplesF);

    for (int i = 0; i < nSamples; i++)
    {
        float fHeight      = length(v3SamplePoint);
        float fDepth       = exp(u_ScaleOverScaleDepth * (u_InnerRadius - fHeight));
        float fLightAngle  = dot(u_LightDir, v3SamplePoint) / fHeight;
        float fCameraAngle = dot(rayDir,     v3SamplePoint) / fHeight;
        float fScatter     = fStartOffset
                           + fDepth * (scale(fLightAngle) - scale(fCameraAngle));
        vec3  v3Attenuate  = exp(-fScatter * (u_InvWavelength * u_Kr4PI + u_Km4PI));
        v3FrontColor      += v3Attenuate * (fDepth * fScaledLength);
        v3SamplePoint     += v3SampleRay;
    }

    rayleigh = v3FrontColor * (u_InvWavelength * u_KrESun);
    mie      = v3FrontColor * u_KmESun;
}

// ── 산란 적분: 대기 안에서 ───────────────────────────

void scatterFromAtmosphere(vec3 rayDir, out vec3 rayleigh, out vec3 mie)
{
    // 시선이 대기 외곽구와 만나는 먼 교차점까지
    float fFar = getFarIntersection(
        u_CameraPos, rayDir, u_CameraHeight2, u_OuterRadius2);

    vec3  v3Start      = u_CameraPos;
    float fStartAngle  = dot(rayDir, v3Start) / u_CameraHeight;
    float fStartDepth  = exp(u_ScaleOverScaleDepth * (u_InnerRadius - u_CameraHeight));
    float fStartOffset = fStartDepth * scale(fStartAngle);

    float fSampleLength = fFar / u_SamplesF;
    float fScaledLength = fSampleLength * u_Scale;
    vec3  v3SampleRay   = rayDir * fSampleLength;
    vec3  v3SamplePoint = v3Start + v3SampleRay * 0.5;

    vec3 v3FrontColor = vec3(0.0);
    int  nSamples     = int(u_SamplesF);

    for (int i = 0; i < nSamples; i++)
    {
        float fHeight      = length(v3SamplePoint);
        float fDepth       = exp(u_ScaleOverScaleDepth * (u_InnerRadius - fHeight));
        float fLightAngle  = dot(u_LightDir, v3SamplePoint) / fHeight;
        float fCameraAngle = dot(rayDir,     v3SamplePoint) / fHeight;
        float fScatter     = fStartOffset
                           + fDepth * (scale(fLightAngle) - scale(fCameraAngle));
        vec3  v3Attenuate  = exp(-fScatter * (u_InvWavelength * u_Kr4PI + u_Km4PI));
        v3FrontColor      += v3Attenuate * (fDepth * fScaledLength);
        v3SamplePoint     += v3SampleRay;
    }

    rayleigh = v3FrontColor * (u_InvWavelength * u_KrESun);
    mie      = v3FrontColor * u_KmESun;
}

// ── main ─────────────────────────────────────────────

void main()
{
    vec3 rayDir = normalize(v_RayDir);

    vec3 rayleigh, mie;
    if (u_CameraHeight >= u_OuterRadius)
        scatterFromSpace(rayDir, rayleigh, mie);
    else
        scatterFromAtmosphere(rayDir, rayleigh, mie);

    float fCos  = dot(u_LightDir, rayDir);
    float fCos2 = fCos * fCos;

    vec3 color = getRayleighPhase(fCos2) * rayleigh
               + getMiePhase(fCos, fCos2) * mie;

    // HDR 톤매핑
    color     = 1.0 - exp(-u_Exposure * color);
    fragColor = vec4(color, 1.0);
}