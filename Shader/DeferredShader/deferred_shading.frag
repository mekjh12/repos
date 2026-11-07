#version 430 core

uniform sampler2D gAlbedo;
uniform sampler2D gPosition;
uniform sampler2D gNormal;
uniform sampler2D gDepth;

uniform sampler2DShadow gTerrainShadowMap;
uniform sampler2DShadow gInstancesShadowMap;

uniform mat4  lightView;
uniform mat4  lightProj;
uniform float uTime = 1.0;

// ── 스카이 LUT ───────────────────────────────────────────────
// 128×64 RGBA16F, 선형 HDR. 디스패치는 SkyLutShader.Dispatch() 가 담당.
uniform sampler2D uSkyLut;

in  vec2 TexCoord;
out vec4 fragColor;

// ── UBO ─────────────────────────────────────────────────────
layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
    vec4 cameraPos;
} camera;

layout(std140, binding = 1) uniform LightingBlock {
    vec4 ambientColor;
    vec4 lightDirection;
    vec4 lightColor;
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

// ════════════════════════════════════════════════════════════
//  스카이 LUT 샘플링
// ════════════════════════════════════════════════════════════

/// <summary>
/// 월드 공간 시선 방향 → LUT UV 변환
///
/// X축: 태양 기준 상대 방위각 0~180° (대칭)
/// Y축: 고도각 sqrt 워프 (지평선 중심에 텍셀 밀집)
///       Y=0.5 → 지평선, Y=1.0 → 천정, Y=0.0 → 지평선 아래
/// </summary>
vec2 SkyDirToUv(vec3 rayDir, vec3 sunDir)
{
    // ── 태양 자오선 기준 좌표계 구성 ──────────────────────
    vec3 sunUp    = abs(sunDir.z) < 0.999 ? vec3(0.0, 0.0, 1.0) : vec3(1.0, 0.0, 0.0);
    vec3 sunRight = normalize(cross(sunUp, sunDir));
    vec3 sunFwd   = normalize(cross(sunDir, sunRight));

    // 월드 → 태양 로컬 좌표
    float localX = dot(rayDir, sunRight);
    float localY = dot(rayDir, sunFwd);
    float localZ = dot(rayDir, sunDir);

    // ── 방위각 (0~π → 0~1) ────────────────────────────────
    // abs(atan)으로 0~180° 범위만 사용 (좌우 대칭)
    float azimuth = abs(atan(localY, localX));      // 0 ~ π
    float uvX     = azimuth / 3.14159265;           // 0 ~ 1

    // ── 고도각 sqrt 워프 (−π/2 ~ π/2 → 0 ~ 1) ────────────
    float elevation = asin(clamp(rayDir.z, -1.0, 1.0));    // -π/2 ~ π/2
    float eNorm     = elevation / (3.14159265 * 0.5);       // -1 ~ 1
    float t         = sign(eNorm) * sqrt(abs(eNorm));        // sqrt 워프
    float uvY       = t * 0.5 + 0.5;                        // 0 ~ 1

    return vec2(uvX, uvY);
}

/// <summary>
/// LUT에서 하늘 색 샘플링 후 톤맵 적용
/// </summary>
vec3 SampleSkyLut(vec3 rayDir)
{
    vec3 sunDir = normalize(lighting.lightDirection.xyz);
    vec2 uv     = SkyDirToUv(rayDir, sunDir);

    // ClampToEdge 로 지평선 아래는 자동으로 지평선 색에 고정
    vec3 hdr = texture(uSkyLut, uv).rgb;

    // 톤맵 (기존 computeAtmosphere 마지막 줄과 동일)
    return 1.0 - exp(-atmo.exposure * hdr);
}

// ════════════════════════════════════════════════════════════
void main()
{
    vec4  albedo     = texture(gAlbedo,  TexCoord);
    vec4  normalData = texture(gNormal,  TexCoord);
    float depth      = texture(gDepth,   TexCoord).r;
    vec3  normal     = normalize(normalData.xyz);

    // ── 하늘 픽셀 ────────────────────────────────────────────
    if (depth > 0.9999)
    {
        vec2 ndc    = TexCoord * 2.0 - 1.0;
        vec4 pWorld = camera.invVp * vec4(ndc, 1.0, 1.0);
        vec3 rayDir = normalize(pWorld.xyz / pWorld.w - camera.cameraPos.xyz);

        // 지평선 아래: LUT가 ClampToEdge 이므로 별도 처리 없이 자연스럽게 연결
        // 지평선 아래 방향도 그냥 LUT 샘플링 → 지평선 색으로 클램프됨
        fragColor = vec4(SampleSkyLut(rayDir), 1.0);
        return;
    }

    // ── 지형 조명 ────────────────────────────────────────────
    float shadowTerrain  = 1.0;
    float shadowObjects  = 1.0;
    float combinedShadow = shadowTerrain * shadowObjects;

    vec3  lightDir    = normalize(lighting.lightDirection.xyz);
    float nDotL       = dot(normal, lightDir);
    float halfLambert = nDotL * 0.5 + 0.5;
    halfLambert       = halfLambert * halfLambert;      // pow(x,2.0) → 곱셈

    float sunIntensity     = lighting.lightColor.a;
    float ambientIntensity = lighting.ambientColor.a;
    vec3  sunColor         = lighting.lightColor.rgb;
    vec3  ambient          = lighting.ambientColor.rgb;

    vec3 result = (ambient * ambientIntensity
                 + combinedShadow * halfLambert * sunColor * sunIntensity)
                 * albedo.rgb;

    fragColor = vec4(result, 1.0);
    return;

    // ── 식생 투과광 (미완성, 추후 활성화) ───────────────────
    if (normalData.a > 1.5)
    {
        float trans = clamp(normalData.a - 2.0, 0.0, 1.0);

        vec2 ndc    = TexCoord * 2.0 - 1.0;
        vec4 pWorld = camera.invVp * vec4(ndc, 0.0, 1.0);
        vec3 rayDir = normalize(pWorld.xyz / pWorld.w - camera.cameraPos.xyz);

        float backLit  = pow(max(dot(rayDir, lightDir), 0.0), 3.0);
        float sunAbove = smoothstep(-0.05, 0.10, lightDir.z);

        result += albedo.rgb * vec3(1.0, 0.95, 0.5) * sunColor * sunIntensity
                * combinedShadow * backLit * sunAbove * trans * 0.55;
    }

    // ── Aerial Perspective (미완성, 추후 활성화) ─────────────
    // 활성화 시 depth * DEPTH_SCALE 로 미터 변환 필요
    // float sceneDist = depth * DEPTH_SCALE;
    //
    // vec2  ndc2    = TexCoord * 2.0 - 1.0;
    // vec4  pWorld2 = camera.invVp * vec4(ndc2, 1.0, 1.0);
    // vec3  viewDir = normalize(pWorld2.xyz / pWorld2.w - camera.cameraPos.xyz);
    //
    // float aerialDist  = min(sceneDist, 200000.0);
    // float aerialBlend = clamp(1.0 - exp(-aerialDist * 0.000004), 0.0, 0.80);
    // vec3 aerialColor  = SampleSkyLut(viewDir);   // ← computeAtmosphere 대신 LUT
    // result = mix(result, aerialColor, aerialBlend);

    fragColor = vec4(result, 1.0);
}
