// ============================================================
// water_surface.frag — 수면 프래그먼트 셰이더
//
// [렌더링 파이프라인 개요]
//   이 셰이더는 Deferred Rendering의 2nd Pass에서 실행된다.
//   G-Buffer(월드 위치, 알베도)가 이미 채워진 상태에서 수면을 합성한다.
//
//   매 프레임 처리 순서:
//     1. 수심 계산          — heightMap 샘플링으로 물-지형 간 깊이 차 계산
//     2. 노멀맵 파동        — FBM 3옥타브 고정 (LOD 대상 아님)
//     3. 프레넬 계산        — 시선 각도에 따른 반사/굴절 비율 결정
//     4. 굴절 (강바닥)      — G-Buffer 알베도 + Beer-Lambert 흡수
//     5. 반사 (SSR)         — 화면 공간 레이마칭 + 이진 탐색, 미스 시 스카이 폴백
//     6. 최종 합성          — mix(굴절, 반사, fresnel) + 스페큘러
//     7. 강가 거품          — 수심 1m 이하 노이즈 기반 거품 (근거리만)
//
// ============================================================
// [LOD 전략]
//   FBM 옥타브는 SSR 비용에 비해 미미하므로 3옥타브 고정.
//   거리에 따라 실제로 비싼 연산만 단계적으로 제거한다.
//
//   LOD 0 (0~50m)   : SSR 32스텝 + 거품
//   LOD 1 (50~150m) : SSR 16스텝, 거품 없음
//   LOD 2 (150~350m): SSR 없음 (스카이만), 거품 없음
//   LOD 3 (350m+)   : SSR 없음, 거품 없음
//
//   LOD 경계 팝핑 방지:
//     SSR 결과를 skyColor와 ssrStrength로 혼합
//     → 40~60m 구간에서 SSR이 스카이로 서서히 페이드
//     → 노멀 블렌딩 불필요, t01/t12/t23 제거
//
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
// [SSR — 화면 공간 반사 원리]
//   반사 벡터 방향으로 레이를 전진시키며 G-Buffer 깊이와 비교,
//   레이가 지형 표면을 뚫고 들어간 순간을 히트로 판정한다.
//
//   [1단계] 거친 탐색 (Coarse March)
//     - 가변 스텝(매 스텝 × 1.3배)으로 빠르게 히트 구간을 탐색
//     - 가까운 곳은 촘촘하게, 먼 곳은 크게 건너뛰어 성능 확보
//     - 히트 구간: prevRayPos(지형 위) ~ rayPos(지형 아래)
//
//   [2단계] 이진 탐색 (Binary Refinement)
//     - 거친 탐색이 찾은 [lo ~ hi] 구간을 절반씩 좁혀 정밀한 교차점 탐색
//     - 8회 반복 시 구간이 1/256로 줄어듦 → 서브픽셀 수준 정확도
//
//   [히트 실패 처리]
//     - 화면 밖 이탈, 최대 스텝 초과 시 스카이 텍스처로 폴백
//     - 화면 가장자리는 smoothstep fade로 스카이와 블렌딩 → 경계 튐 방지
//     - coarseSteps == 0 이면 루프 스킵 → 즉시 스카이 반환
//
// ============================================================
// [Beer-Lambert 수심 흡수]
//   실제 물속에서 빛은 파장별로 다른 속도로 흡수된다.
//     absorption = exp(-uAbsorption × depth)
//     uAbsorption = vec3(0.45, 0.15, 0.05)  →  R이 가장 빠르게 흡수
//   결과: 수심이 깊을수록 빨강이 사라지고 청록/파랑만 남는 자연스러운 색 변화
//
// ============================================================

#version 450 core

layout(location = 0) out vec4 fragColor;

// 카메라 UBO
layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
    vec4 cameraPos;
} camera;

// 광원 UBO
layout(std140, binding = 1) uniform LightingBlock {
    vec4 ambientColor;      // rgb: ambientColor,   a: ambientIntensity
    vec4 lightDirection;    // xyz: lightDirection, w: unused
    vec4 lightColor;        // rgb: sunColor,       a: sunIntensity
} lighting;

in vec2  vUv;
in vec4  fragPos;
in float viewDepth;

uniform usampler2D gFeatureMap;
uniform vec4       uWaterColor    = vec4(0.1, 0.4, 0.8, 0.85);
uniform sampler2D  heightTextureMap;
uniform float      uEdgeFadeDepth = 0.5;
uniform float      uMaxDepth      = 15.0;

// Fresnel
uniform float uFresnelPower = 3.0;
uniform vec4  uFresnelColor = vec4(0.8, 0.9, 1.0, 1.0);

// 노멀맵
uniform sampler2D uWaterNormalMap;
uniform float     uTime      = 0.0;
uniform float     uFlowSpeed = 0.01;

// SSR
uniform sampler2D uGPosition;
uniform sampler2D uGAlbedo;
uniform sampler2D uSkyTexture;
uniform vec2      uScreenSize  = vec2(1280.0, 800.0);
uniform float     uSSRStrength = 0.8;
uniform float     uExtinction  = 0.15;

// 거품
uniform float     uFoamDepth   = 1.0;
uniform float     uFoamStrength = 0.8;
uniform sampler2D uFoamNoise;

// Beer-Lambert
uniform vec3 uAbsorption = vec3(0.45, 0.15, 0.05);

// ── Feature 비트 상수 ─────────────────────────────────────
const uint ROAD_BIT        = 0x01u;
const uint ROAD_TYPE_MASK  = 0x06u;
const uint WATER_BIT       = 0x08u;
const uint WATER_DIST_MASK = 0xF0u;

uint SampleFeature(vec2 uv)
{
    return texture(gFeatureMap, uv).r;
}

bool IsRiver(vec2 uv)
{
    return (SampleFeature(uv) & WATER_BIT) != 0u;
}

// ── SSR 레이마칭 + 이진 탐색 ──────────────────────────────
// coarseSteps == 0 이면 루프를 타지 않으므로 즉시 스카이 반환
// → LOD 2/3 구간에서 SSR 비용 제로
// skyColor를 out으로 반환해 호출부에서 ssrStrength 혼합에 재사용
vec3 SSR(vec3 worldPos, vec3 reflectDir, int coarseSteps, out vec3 skyColor)
{
    // ── 스카이 폴백 색상 ────────────────────────────────
    float azimuth   = atan(reflectDir.y, reflectDir.x);
    float elevation = asin(clamp(reflectDir.z, -1.0, 1.0));
    vec2  skyUV     = vec2(
        azimuth   / (2.0 * 3.14159265) + 0.5,
        elevation / 3.14159265         + 0.5
    );
    skyColor = texture(uSkyTexture, skyUV).rgb;

    // ── [1단계] 거친 탐색 ────────────────────────────────
    const float INITIAL_STEP        = 0.5;
    const float STEP_MULTIPLIER     = 1.3;
    const float HIT_THICKNESS_SCALE = 2.0;

    vec3  rayPos     = worldPos;
    vec3  prevRayPos = worldPos;
    float stepSize   = INITIAL_STEP;
    bool  coarseHit  = false;

    for (int i = 0; i < coarseSteps; i++)
    {
        prevRayPos        = rayPos;
        rayPos           += reflectDir * stepSize;
        float currentStep = stepSize;
        stepSize          = min(stepSize * STEP_MULTIPLIER, 50.0);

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

        if (depthDiff > 0.0 && depthDiff < currentStep * HIT_THICKNESS_SCALE)
        {
            coarseHit = true;
            break;
        }
    }

    if (!coarseHit) return skyColor;

    // ── [2단계] 이진 탐색 ────────────────────────────────
    const int BINARY_STEPS = 8;

    vec3 lo = prevRayPos;
    vec3 hi = rayPos;

    for (int i = 0; i < BINARY_STEPS; i++)
    {
        vec3 mid = (lo + hi) * 0.5;

        vec4 clipPos = camera.vp * vec4(mid, 1.0);
        if (clipPos.w <= 0.0) break;

        vec3 ndc      = clipPos.xyz / clipPos.w;
        vec2 screenUV = ndc.xy * 0.5 + 0.5;

        if (any(lessThan(screenUV, vec2(0.0))) ||
            any(greaterThan(screenUV, vec2(1.0)))) break;

        vec3  terrainPos   = texture(uGPosition, screenUV).xyz;
        float midDepth     = -(camera.view * vec4(mid,         1.0)).z;
        float terrainDepth = -(camera.view * vec4(terrainPos,  1.0)).z;

        if (midDepth > terrainDepth)
            hi = mid;
        else
            lo = mid;
    }

    // ── 최종 히트 지점 색상 샘플링 ──────────────────────
    vec3 finalPos = (lo + hi) * 0.5;

    vec4 clipPos = camera.vp * vec4(finalPos, 1.0);
    if (clipPos.w <= 0.0) return skyColor;

    vec3 ndc      = clipPos.xyz / clipPos.w;
    vec2 screenUV = ndc.xy * 0.5 + 0.5;

    if (any(lessThan(screenUV, vec2(0.0))) ||
        any(greaterThan(screenUV, vec2(1.0)))) return skyColor;

    // 화면 가장자리 페이드 (경계 튐 방지)
    float fadeX = smoothstep(0.0, 0.1, screenUV.x)
                * smoothstep(1.0, 0.9, screenUV.x);
    float fadeY = smoothstep(0.0, 0.1, screenUV.y)
                * smoothstep(1.0, 0.9, screenUV.y);

    vec3 terrainColor = texture(uGAlbedo, screenUV).rgb;
    return mix(skyColor, terrainColor, fadeX * fadeY);
}

// ── FBM 노멀 합성 ─────────────────────────────────────────
// 3옥타브 고정 — LOD 대상 아님 (SSR 비용에 비해 미미)
// 옥타브가 올라갈수록 주파수↑ 진폭↓ → 세밀한 잔물결 추가
vec3 FBMNormal(vec2 uv, float time)
{
    vec3  result    = vec3(0.0);
    float amplitude = 0.5;
    float frequency = 1.0;
    float totalAmp  = 0.0;

    for (int i = 0; i < 3; i++)
    {
        vec2 uv1 = uv * frequency + vec2( time * uFlowSpeed * (1.0 + float(i) * 0.3),
                                          time * uFlowSpeed * (0.5 - float(i) * 0.2));
        vec2 uv2 = uv * frequency + vec2(-time * uFlowSpeed * (0.7 + float(i) * 0.1),
                                          time * uFlowSpeed * (0.3 + float(i) * 0.15));
        vec3 n = texture(uWaterNormalMap, uv1).rgb * 2.0 - 1.0
               + texture(uWaterNormalMap, uv2).rgb * 2.0 - 1.0;
        result   += n * amplitude;
        totalAmp += amplitude;
        amplitude *= 0.4;
        frequency *= 2.1;
    }

    return normalize(result / totalAmp);
}

void main()
{
    // ── LOD 결정 ──────────────────────────────────────────
    float dist = length(fragPos.xyz - camera.cameraPos.xyz);

    // SSR 스텝 수만 거리에 따라 줄임 (실질적으로 가장 비싼 연산)
    int  coarseSteps = dist < 500.0  ? 32
                     : dist < 1000.0 ? 16 : 0;
    bool doFoam      = (dist < 300.0);

    // SSR 강도를 450~500m 구간에서 페이드
    // → LOD 0→1 경계에서 SSR이 스카이로 서서히 넘어가 팝핑 방지
    float ssrFade     = 1.0 - smoothstep(450.0, 500.0, dist);
    float ssrStrength = uSSRStrength * ssrFade;

    // 원거리 스페큘러 감쇠 (노멀이 동일해도 스페큘러 팝핑 방지)
    float specStrength = 1.0 - smoothstep(40.0, 150.0, dist);

    vec3 lightDir = normalize(-lighting.lightDirection.xyz);

    // ── 수심 계산 ─────────────────────────────────────────
    float terrainZ   = texture(heightTextureMap, vUv).r;
    float rawDepth   = fragPos.z - terrainZ;
    float waterDepth = clamp(rawDepth / uMaxDepth, 0.0, 1.0);
    float edgeFade   = smoothstep(0.0, uEdgeFadeDepth, rawDepth);

    // ── 노멀맵 파동 ───────────────────────────────────────
    vec3 waterNormal = FBMNormal(vUv, uTime);

    // ── 뷰 방향 & 프레넬 ──────────────────────────────────
    vec3  viewDir = normalize(camera.cameraPos.xyz - fragPos.xyz);
    float NdotV   = max(dot(waterNormal, viewDir), 0.0);
    float fresnel = pow(1.0 - NdotV, uFresnelPower);

    // ── 조명 ──────────────────────────────────────────────
    float diff    = max(dot(waterNormal, lightDir), 0.0);
    vec3  halfDir = normalize(lightDir + viewDir);
    float spec    = pow(max(dot(waterNormal, halfDir), 0.0), 64.0);

    // ── 굴절 (강바닥) ─────────────────────────────────────
    vec2  screenUV       = gl_FragCoord.xy / uScreenSize;
    float distortStrength = 0.03 * (1.0 - waterDepth) * (1.0 - NdotV);
    vec2  distortedUV    = clamp(screenUV + waterNormal.xy * distortStrength,
                                 vec2(0.0), vec2(1.0));

    vec3 refractionColor = texture(uGAlbedo, distortedUV).rgb;
    refractionColor     *= exp(-uAbsorption * rawDepth);

    float transparency = exp(-rawDepth * uExtinction);

    // ── 반사 (SSR) ────────────────────────────────────────
    vec3 reflectDir = reflect(-viewDir, waterNormal);
    vec3 reflectionColor;

    if (reflectDir.z < 0.0)
    {
        // 반사 벡터가 지면 방향 → 굴절색으로 대체
        reflectionColor = refractionColor;
    }
    else
    {
        vec3 skyColor;
        vec3 ssrColor   = SSR(fragPos.xyz, normalize(reflectDir), coarseSteps, skyColor);

        // SSR 결과를 ssrStrength로 스카이와 혼합
        // → 원거리에서 SSR이 꺼질 때 스카이로 자연스럽게 전환
        reflectionColor = mix(skyColor, ssrColor, ssrStrength);
    }

    // ── 최종 합성 ─────────────────────────────────────────
    float fresnelBlend = max(fresnel, 0.2);

    vec3 waterColor = mix(
        refractionColor * transparency,
        reflectionColor,
        fresnelBlend
    );

    waterColor = waterColor * (lighting.ambientColor.rgb + lighting.lightColor.rgb * diff)
               + vec3(1.0) * spec * 0.5 * specStrength;

    // ── 강가 거품 (근거리만) ──────────────────────────────
    if (doFoam)
    {
        uint  feat      = SampleFeature(vUv);
        float waterDist = float((feat & WATER_DIST_MASK) >> 4u);  // 0~15, 강 중심까지 거리
        float edgeProximity = 1.0 - clamp(waterDist / 15.0, 0.0, 1.0);

        float foamFactor    = 1.0 - smoothstep(0.0, uFoamDepth, rawDepth);
        vec2  foamUV        = vUv * 8.0 + vec2(uTime * 0.02);
        float foamNoise     = texture(uWaterNormalMap, foamUV).r;

        float foamThreshold = 0.2;
        float foam = smoothstep(foamThreshold, foamThreshold + 0.1, foamNoise)
                   * foamFactor
                   * edgeProximity
                   * uFoamStrength;

        waterColor = mix(waterColor, vec3(1.0), foam);
    }

    fragColor = vec4(waterColor, edgeFade);
}