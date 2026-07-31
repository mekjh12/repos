// ============================================================
// [프레넬 반사 원리]
//   빛이 두 매질(공기↔물)의 경계면에 닿을 때, 입사각에 따라 반사/투과 비율이 달라지는 물리 현상.
// 
//   직관:
//     θ = 0° (수직으로 내려다봄)  → F ≈ F0 = 0.02  → 반사 거의 없음 (물속 보임)
//     θ = 90° (수평으로 비스듬히) → F ≈ 1.0        → 완전 반사 (거울처럼)
//
//   본 셰이더에서는 F0 항을 생략하고 power로 곡선 형태만 조절하는 단순화 버전 사용:
//     F = (1 - NdotV)^uFresnelPower
//
//   정확한 프레넬 방정식 (Schlick 근사):
//     F(θ) = F0 + (1 - F0) × (1 - cosθ)^5
//     F0   = ((n1 - n2) / (n1 + n2))²   ← 물의 굴절률 기반 기저 반사율
//     n1   = 1.0 (공기), n2 ≈ 1.33 (물)  →  F0 ≈ 0.02
//     θ    = 시선과 수면 노멀 사이의 각도
//
// ============================================================

#version 450 core

// G-Buffer 4채널 출력 제거
// layout(location = 0) out vec4  gAlbedo;
// layout(location = 1) out vec4  gPosition;
// layout(location = 2) out vec4  gNormal;
// layout(location = 3) out float gDepth;

// 단일 출력으로 교체
layout(location = 0) out vec4 fragColor;

layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    vec4 cameraPos;
} camera;

// Light UBO
layout(std140, binding = 1) uniform LightingBlock {
    vec3  ambientColor;    // offset  0  (ambientColor × ambientIntensity)
    float _pad1;           // offset 12
    vec3  lightDirection;  // offset 16  (태양→지표 방향)
    float _pad2;           // offset 28
    vec3  lightColor;      // offset 32  (sunColor × sunIntensity)
    float _pad3;           // offset 44
} lighting;

in vec2  vUv;
in vec4  fragPos;
in float viewDepth;

uniform usampler2D gFeatureMap;
uniform vec4 uWaterColor = vec4(0.1, 0.4, 0.8, 0.85);
uniform sampler2D  heightTextureMap;
uniform float uEdgeFadeDepth = 0.5;

// uniform 추가 (기존 uWaterColor 아래)
uniform vec4  uShallowColor = vec4(0.3, 0.7, 0.8, 0.7);
uniform vec4  uDeepColor    = vec4(0.05, 0.2, 0.6, 0.95);
uniform float uMaxDepth     = 15.0;

// Fresnel 관련 변수
uniform float uFresnelPower = 3.0;
uniform vec4  uFresnelColor = vec4(0.8, 0.9, 1.0, 1.0);

// 노말맵 관련 변수
uniform sampler2D uWaterNormalMap;
uniform float     uTime      = 0.0;
uniform float     uFlowSpeed = 0.01;

// ── SSR uniform ───────────────────────────────────────────
uniform sampler2D uGPosition;               // G-Buffer 월드 위치
uniform sampler2D uGAlbedo;                 // G-Buffer 알베도
uniform vec2      uScreenSize = vec2(1280.0, 800.0);
uniform float     uSSRStrength = 0.4;       // 반사 강도 (0~1)
uniform float     uExtinction = 0.15;        // 수심에 따른 빛 감쇠 계수
uniform sampler2D uSkyTexture;              // 스카이돔 텍스처 (구름 포함)
uniform float uFoamDepth     = 1.0;   // 거품이 생기는 최대 수심 (미터)
uniform float uFoamStrength  = 0.8;   // 거품 강도 (0~1)
uniform sampler2D uFoamNoise;         // 거품 노이즈 텍스처 (노멀맵 재활용 가능)

// 물 흡수 계수 — RGB별 흡수율
// 빨강(0.45)이 가장 빠르게 흡수, 파랑(0.05)이 가장 느리게 흡수
// 값이 클수록 해당 파장이 빠르게 사라짐
uniform vec3 uAbsorption = vec3(0.45, 0.15, 0.05);

// ── Feature 비트 상수 ─────────────────────────────────────
const uint FEATURE_RIVER = 1u;
const uint FEATURE_ROAD  = 2u;

// usampler2D는 texture().r이 바로 uint — *255 불필요
uint SampleFeature(vec2 uv)
{
    return texture(gFeatureMap, uv).r;  // ← 수정: uint 직접 반환
}

bool IsRiver(vec2 uv)
{
    return (SampleFeature(uv) & FEATURE_RIVER) != 0u;
}

// ── SSR 레이마칭 함수 ─────────────────────────────────────
// 수면 노멀 기반 반사 벡터로 화면 공간을 레이마칭하여
// G-Buffer 지형 표면에 히트한 픽셀의 알베도를 반환한다.
// 히트 없으면 vec3(0)을 반환 (반사 없음).
// SSR 함수 — 히트 실패 시 하늘 텍스처 샘플링으로 교체
vec3 SSR(vec3 worldPos, vec3 reflectDir)
{
    vec3 rayPos  = worldPos;
    vec3 rayStep = reflectDir * 2.0;

    const int   MAX_STEPS     = 16;
    const float HIT_THRESHOLD = 20.0;

    // 스카이 폴백 색상 (항상 계산)
    float azimuth   = atan(reflectDir.y, reflectDir.x);
    float elevation = asin(clamp(reflectDir.z, -1.0, 1.0));
    vec2  skyUV     = vec2(
        azimuth / (2.0 * 3.14159265) + 0.5,
        clamp(elevation / (3.14159265 * 0.5), 0.0, 1.0)
    );
    vec3 skyColor = texture(uSkyTexture, skyUV).rgb;

    for (int i = 0; i < MAX_STEPS; i++)
    {
        rayPos += rayStep;

        vec4 clipPos = camera.vp * vec4(rayPos, 1.0);
        if (clipPos.w <= 0.0) break;

        vec3 ndc      = clipPos.xyz / clipPos.w;
        vec2 screenUV = ndc.xy * 0.5 + 0.5;

        if (any(lessThan(screenUV, vec2(0.0))) ||
            any(greaterThan(screenUV, vec2(1.0)))) break;

        vec3  terrainPos   = texture(uGPosition, screenUV).xyz;
        float rayDepth     = -(camera.view * vec4(rayPos,     1.0)).z;
        float terrainDepth = -(camera.view * vec4(terrainPos, 1.0)).z;
        float depthDiff    = rayDepth - terrainDepth;

        if (depthDiff > 0.0 && depthDiff < HIT_THRESHOLD)
        {
            float fadeX = smoothstep(0.0, 0.1, screenUV.x)
                        * smoothstep(1.0, 0.9, screenUV.x);
            float fadeY = smoothstep(0.0, 0.1, screenUV.y)
                        * smoothstep(1.0, 0.9, screenUV.y);

            vec3 terrainColor = texture(uGAlbedo, screenUV).rgb;

            // ← 핵심: 히트 결과와 스카이를 fadeX*fadeY로 부드럽게 블렌딩
            // 화면 가장자리에서 스카이로 자연스럽게 전환됨
            float fade = fadeX * fadeY;
            return mix(skyColor, terrainColor, fade);
        }
    }

    return skyColor;
}

void main()
{
    //if (!IsRiver(vUv)) discard;

    vec3 lightDir = normalize(-lighting.lightDirection);

    // 수심 계산
    float terrainZ   = texture(heightTextureMap, vUv).r;
    float rawDepth   = fragPos.z - terrainZ;
    float waterDepth = clamp(rawDepth / uMaxDepth, 0.0, 1.0);
    float edgeFade   = smoothstep(0.0, uEdgeFadeDepth, rawDepth);

    // 노멀맵 파동
    vec2 uv1 = vUv + vec2( uTime * uFlowSpeed,       uTime * uFlowSpeed * 0.5);
    vec2 uv2 = vUv + vec2(-uTime * uFlowSpeed * 0.7, uTime * uFlowSpeed * 0.3);
    vec3 n1 = texture(uWaterNormalMap, uv1).rgb * 2.0 - 1.0;
    vec3 n2 = texture(uWaterNormalMap, uv2).rgb * 2.0 - 1.0;
    vec3 waterNormal = normalize(n1 + n2);

    // 뷰 방향 & 프레넬
    vec3  viewDir = normalize(camera.cameraPos.xyz - fragPos.xyz);
    float NdotV   = max(dot(waterNormal, viewDir), 0.0);
    float fresnel = pow(1.0 - NdotV, uFresnelPower);

    // 조명
    float diff    = max(dot(waterNormal, lightDir), 0.0);
    vec3  halfDir = normalize(lightDir + viewDir);
    float spec    = pow(max(dot(waterNormal, halfDir), 0.0), 64.0);

    // ── 굴절 (강바닥) ─────────────────────────────────────
    // 현재 픽셀의 화면 UV
    vec2 screenUV = gl_FragCoord.xy / uScreenSize;

    // 노멀맵으로 UV 왜곡 → 강바닥이 물결에 따라 흔들려 보임
    // 수심이 깊을수록 왜곡이 작아짐 (깊은 물은 굴절이 약함)
    float distortStrength = 0.03 * (1.0 - waterDepth);
    vec2  distortedUV     = screenUV + waterNormal.xy * distortStrength;
    distortedUV           = clamp(distortedUV, vec2(0.0), vec2(1.0));

    // G-Buffer에서 강바닥 색 샘플링
    vec3 refractionColor = texture(uGAlbedo, distortedUV).rgb;

    // Beer-Lambert 법칙: 수심에 따른 파장별 빛 흡수
    // exp(-absorption × depth): 수심이 깊을수록 각 파장이 흡수됨
    // 빨강이 먼저 사라지고 청록/파랑만 남아 깊은 물의 청록빛을 표현
    vec3 absorption    = exp(-uAbsorption * rawDepth);
    refractionColor   *= absorption;

    // 전체 투과율 — 매우 깊으면 강바닥 자체가 안 보임
    float transparency = exp(-rawDepth * uExtinction);

    // ── 반사 (SSR) ────────────────────────────────────────
    vec3 reflectDir = reflect(-viewDir, waterNormal);
    if (reflectDir.z < 0.0) reflectDir.z = -reflectDir.z;
    reflectDir = normalize(reflectDir);
    vec3 reflectionColor = SSR(fragPos.xyz, reflectDir);

    // ── 최종 합성 ─────────────────────────────────────────
    // 프레넬로 굴절/반사 비율 결정
    //   fresnel 낮음 (수직으로 내려다봄) → 굴절(바닥)이 강함
    //   fresnel 높음 (비스듬히 봄)       → 반사(지형)가 강함

    // fresnel 최솟값 보장 — 수직으로 봐도 최소 20% 반사
    float fresnelBlend = max(fresnel, 0.2);

    vec3 waterColor = mix(
        refractionColor * transparency,
        reflectionColor,
        fresnelBlend                     // fresnel → fresnelBlend
    );

    // 스페큘러 + 조명 보정
    waterColor = waterColor * (lighting.ambientColor + lighting.lightColor * diff)
               + vec3(1.0) * spec * 0.5;


    // ── 강가 거품 ─────────────────────────────────────────────
    // 수심 1m 이하에서 거품 발생
    // smoothstep으로 부드럽게 페이드 (수심 0 = 완전 거품, 1m = 거품 없음)
    float foamFactor = 1.0 - smoothstep(0.0, uFoamDepth, rawDepth);

    // 노멀맵을 노이즈로 재활용 — 시간에 따라 UV 흘려서 거품이 움직이는 느낌
    vec2  foamUV    = vUv * 8.0 + vec2(uTime * 0.02);  // 타일링 × 8, 천천히 흐름
    float foamNoise = texture(uWaterNormalMap, foamUV).r;  // r채널만 노이즈로 사용

    // 노이즈로 거품 패턴 생성 — threshold 이상인 픽셀만 거품
    float foamThreshold = 0.2;
    float foam = smoothstep(foamThreshold, foamThreshold + 0.1, foamNoise)
               * foamFactor
               * uFoamStrength;
    waterColor = mix(waterColor, vec3(1.0), foam);

    fragColor = vec4(waterColor, edgeFade);
    //fragColor = vec4(0, 0, 1, 1);

}