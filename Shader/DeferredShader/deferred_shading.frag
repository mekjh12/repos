#version 430 core

#include "inc_gbuffer.glsl"     // 같은 폴더 (Shader/DeferredShader)

uniform sampler2D gAlbedo;
uniform sampler2D gNormal;      // RGB10A2 : 팔면체 법선 + 모델별 값 + 셰이딩 모델 (inc_gbuffer.glsl)
uniform sampler2D gDepth;       // R32F 선형 깊이 (viewZ / GBUF_DEPTH_SCALE)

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
//  시선 광선 / 위치 복원
// ════════════════════════════════════════════════════════════

/// 이 픽셀을 지나는 시선 광선 (카메라 → far 평면 위의 점, 정규화하지 않음)
vec3 ViewRayWorld(vec2 uv)
{
    vec4 p = camera.invVp * vec4(uv * 2.0 - 1.0, 1.0, 1.0);
    return p.xyz / p.w - camera.cameraPos.xyz;
}

// 선형 깊이에서 월드 위치를 복원한다. (수식은 개발노트 참고)
vec3 ReconstructWorldPos(vec3 ray, float linearDepth)
{
    vec3  viewRowZ = vec3(camera.view[0][2], camera.view[1][2], camera.view[2][2]);
    float viewZ    = GBufDecodeDepth(linearDepth);
    return camera.cameraPos.xyz + ray * (viewZ / dot(ray, viewRowZ));
}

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
    vec4  albedo = texture(gAlbedo, TexCoord);
    float depth  = texture(gDepth,  TexCoord).r;

    // ── 하늘 픽셀 ────────────────────────────────────────────
    if (depth > 0.9999)
    {
        // 지평선 아래도 LUT 가 ClampToEdge 라서 지평선 색으로 자연스럽게 이어진다
        fragColor = vec4(SampleSkyLut(normalize(ViewRayWorld(TexCoord))), 1.0);
        return;
    }

    // ── G-버퍼 디코드 : 법선 / 셰이딩 모델 / 모델별 값 ───────
    vec3  normal;
    int   model;
    float param;     // 식생(GM_FOLIAGE) 이면 투과 세기 (0~1)
    GBufUnpackNormal(texture(gNormal, TexCoord), normal, model, param);

    // ── 태양광 (하프 램버트) ─────────────────────────────────
    // 그림자 맵은 아직 연결하지 않았다 (1.0 고정). 연결할 때는
    //   vec3 worldPos = ReconstructWorldPos(ViewRayWorld(TexCoord), depth);
    // 로 위치를 복원해 lightView / lightProj 로 변환한다.
    float shadowTerrain  = 1.0;
    float shadowObjects  = 1.0;
    float combinedShadow = shadowTerrain * shadowObjects;

    vec3  lightDir    = normalize(lighting.lightDirection.xyz);   // 표면 → 태양
    float nDotL       = dot(normal, lightDir);
    float halfLambert = nDotL * 0.5 + 0.5;
    halfLambert       = halfLambert * halfLambert;                // pow(x,2.0) → 곱셈

    float sunIntensity     = lighting.lightColor.a;
    float ambientIntensity = lighting.ambientColor.a;
    vec3  sunColor         = lighting.lightColor.rgb;
    vec3  ambient          = lighting.ambientColor.rgb;

    vec3 light = ambient * ambientIntensity
               + combinedShadow * halfLambert * sunColor * sunIntensity;

    vec3 result = light * albedo.rgb;

    // ── 식생 투과광 ──────────────────────────────────────────
    // 태양 쪽을 바라볼 때(역광) 얇은 잎이 노랗게 비친다. 태양이 지평선 아래면 꺼진다.
    if (model == GM_FOLIAGE)
    {
        vec3  rayDir   = normalize(ViewRayWorld(TexCoord));
        float backLit  = pow(max(dot(rayDir, lightDir), 0.0), 3.0);
        float sunAbove = smoothstep(-0.05, 0.10, lightDir.z);

        result += albedo.rgb * vec3(1.0, 0.95, 0.5) * sunColor * sunIntensity
                * combinedShadow * backLit * sunAbove * param * 0.55;
    }

    // ── Aerial Perspective (미완성, 추후 활성화) ─────────────
    // float sceneDist   = GBufDecodeDepth(depth);
    // vec3  viewDir     = normalize(ViewRayWorld(TexCoord));
    // float aerialDist  = min(sceneDist, 200000.0);
    // float aerialBlend = clamp(1.0 - exp(-aerialDist * 0.000004), 0.0, 0.80);
    // vec3  aerialColor = SampleSkyLut(viewDir);
    // result = mix(result, aerialColor, aerialBlend);

    fragColor = vec4(result, 1.0);
}