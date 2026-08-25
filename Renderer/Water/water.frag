// ============================================================
// water.frag — ThinMatrix 방식 수면 프래그먼트 셰이더 (v2)
//
// [렌더링 파이프라인 개요]
//   WaterRenderer의 3-Pass 구조 최종 단계.
//   Pass1(반사 FBO) + Pass2(굴절 FBO)가 완료된 뒤 수면을 합성한다.
//
//   처리 순서:
//     1. 수심 계산          — uRefractionDepthTex 선형 깊이 차
//     2. DuDv 왜곡         — 두 레이어 스크롤 합산
//     3. FBM 노멀맵        — 3옥타브 고정 (uNormalMap 두 방향 합산)
//     4. 프레넬 계산        — (1 - NdotV)^uFresnelPower
//     5. 굴절              — FBO 텍스처 + Beer-Lambert 수심 흡수
//     6. 반사              — FBO 텍스처 (왜곡 UV)
//     7. 조명 / 스페큘러   — LightingBlock UBO 기반 Blinn-Phong
//     8. 최종 합성          — mix(굴절, 반사, fresnel) + 스페큘러
//     9. 강가 거품          — uFoamStrength 적용 (근거리만)
//
// [LOD 전략]
//   거리에 따라 실질적으로 비싼 연산을 단계적으로 제거한다.
//   LOD 0 (  0~300m): 스페큘러 풀 강도 + 거품
//   LOD 1 (300~500m): 스페큘러 감쇠
//   LOD 2 (500m+)   : 거품 없음
//
// [프레넬 반사 원리]
//   θ=0° (수직 내려다봄) → F≈0 → 물속 보임 (굴절 우세)
//   θ=90° (수평 비스듬히) → F≈1 → 거울처럼 반사
//   F = (1 - NdotV)^uFresnelPower  (Schlick 단순화)
//
// [Beer-Lambert 수심 흡수]
//   absorption = exp(-uAbsorption * depth)
//   uAbsorption = vec3(0.45, 0.15, 0.05) → 수심이 깊을수록 빨강 소멸, 청록/파랑 잔존
//
// ============================================================

#version 450 core
layout(location = 0) out vec4 fragColor;

// ── 카메라 UBO ────────────────────────────────────────────────────
layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
    vec4 cameraPos;
} camera;

// ── 광원 UBO ──────────────────────────────────────────────────────
layout(std140, binding = 1) uniform LightingBlock {
    vec4 ambientColor;    // rgb: 색, a: 강도
    vec4 lightDirection;  // xyz: 방향, w: unused
    vec4 lightColor;      // rgb: 태양색, a: 강도
} lighting;

// ── Vertex Shader 출력 ────────────────────────────────────────────
in vec2 vTexCoord;
in vec4 vClipSpacePos;
in vec3 vWorldPos;
in vec3 vToCam;

// ── 텍스처 유닛 (WaterShader.cs 와 동일) ─────────────────────────
//   Unit 0 : 반사 컬러       (uReflectionTex)
//   Unit 1 : 굴절 컬러       (uRefractionTex)
//   Unit 2 : DuDv 맵         (uDuDvMap)
//   Unit 3 : 노멀 맵         (uNormalMap)
//   Unit 4 : 굴절 깊이 텍스처 (uRefractionDepthTex)
//   Unit 5 : 높이 맵          (uHeightMap) — reserved
layout(binding = 0) uniform sampler2D uReflectionTex;
layout(binding = 1) uniform sampler2D uRefractionTex;
layout(binding = 2) uniform sampler2D uDuDvMap;
layout(binding = 3) uniform sampler2D uNormalMap;
layout(binding = 4) uniform sampler2D uRefractionDepthTex;
layout(binding = 5) uniform sampler2D uHeightMap;

// ── 유니폼 ────────────────────────────────────────────────────────
uniform vec3  uCameraPos;
uniform float uTime         = 0.0;
uniform float uWaveStrength = 0.02;    // DuDv 왜곡 강도
uniform float uWaveSpeed    = 0.03;    // UV 스크롤 속도
uniform vec4  uWaterColor   = vec4(0.1, 0.4, 0.8, 0.6);
uniform float uFresnelPower = 3.0;
uniform float uNearPlane    = 0.1;
uniform float uFarPlane     = 10000.0;

// 거품
uniform float uFoamDepth    = 1.0;
uniform float uFoamStrength = 0.6;

// Beer-Lambert 흡수 계수 (RGB)
uniform vec3  uAbsorption   = vec3(0.45, 0.15, 0.05);

// ── 상수 ──────────────────────────────────────────────────────────
const float EDGE_SOFT_DEPTH = 5.0;     // 엣지 페이드 기준 수심(m)
const float SPECULAR_SHINE  = 128.0;

// ── 선형 깊이 변환 ────────────────────────────────────────────────
float LinearizeDepth(float d)
{
    float z = d * 2.0 - 1.0;
    return (2.0 * uNearPlane * uFarPlane)
         / (uFarPlane + uNearPlane - z * (uFarPlane - uNearPlane));
}

// ── FBM 노멀 합성 (3옥타브 고정) ─────────────────────────────────
// water_surface.frag 방식: 두 방향 UV 스크롤을 옥타브별로 쌓아 자연스러운 파동 표현.
// 옥타브가 올라갈수록 주파수↑ 진폭↓ → 세밀한 잔물결 추가.
vec3 FBMNormal(vec2 uv, float time)
{
    vec3  result    = vec3(0.0);
    float amplitude = 0.5;
    float frequency = 1.0;
    float totalAmp  = 0.0;

    for (int i = 0; i < 3; i++)
    {
        float fi = float(i);

        // ── UV 방향을 완전히 다르게 → 상쇄 방지 ──────────────
        vec2 uv1 = uv * frequency + vec2(time * uWaveSpeed * (1.0 + fi * 0.3),
                                         time * uWaveSpeed * 0.2);
        vec2 uv2 = uv * frequency * 0.8                          // 주파수도 살짝 다르게
                 + vec2(time * uWaveSpeed * 0.3,
                        time * uWaveSpeed * (0.7 + fi * 0.15));

        // ── 각 샘플을 먼저 개별 정규화 후 합산 → NaN 방지 ────
        vec3 n1 = normalize(texture(uNormalMap, uv1).rgb * 2.0 - 1.0);
        vec3 n2 = normalize(texture(uNormalMap, uv2).rgb * 2.0 - 1.0);

        result   += (n1 + n2) * amplitude;
        totalAmp += amplitude * 2.0;  // 샘플 2개이므로 ×2
        amplitude *= 0.5;             // 0.4→0.5로 완화 (고옥타브 너무 약해지는 것 방지)
        frequency *= 2.0;             // 2.1→2.0 (안정적인 배수)
    }

    // ── 길이가 0에 가까우면 수직 노멀로 폴백 ─────────────────
    vec3 avg = result / totalAmp;
    float len = length(avg);
    return len > 0.001 ? normalize(avg) : vec3(0.0, 1.0, 0.0);
}

void main()
{
    // ── 0. 거리 기반 LOD 결정 ────────────────────────────────────
    float dist = length(vWorldPos - camera.cameraPos.xyz);

    // 스페큘러: 300~500m 구간에서 감쇠 (원거리 팝핑 방지)
    float specStrength = 1.0 - smoothstep(300.0, 500.0, dist);
    bool  doFoam       = (dist < 300.0);

    // ── 1. 스크린 UV ─────────────────────────────────────────────
    vec2 ndc      = vClipSpacePos.xy / vClipSpacePos.w;
    vec2 screenUV = ndc * 0.5 + 0.5;

    // ── 2. 수심 계산 ─────────────────────────────────────────────
    float floorDepth  = LinearizeDepth(texture(uRefractionDepthTex, screenUV).r);
    float waterDepth  = LinearizeDepth(gl_FragCoord.z);
    float rawDepth = max(floorDepth - waterDepth, 0.0);
    float edgeFade    = smoothstep(0.0, EDGE_SOFT_DEPTH, rawDepth);
    float depthNorm   = clamp(rawDepth / 20.0, 0.0, 1.0); // 깊이 정규화 [0,1]

    // ── 3. 왜곡 UV (DuDv 없이 노멀맵 RG로 대체) ──────────────
    float moveOffset = uTime * uWaveSpeed;

    vec2 uvA = vTexCoord + vec2( moveOffset,  moveOffset * 0.7);
    vec2 uvB = vTexCoord + vec2(-moveOffset,  moveOffset * 0.5);

    // 노멀맵 RG = 표면 기울기 → 왜곡 벡터로 직접 사용
    vec2 distortedUV1 = vTexCoord + texture(uNormalMap, uvA).rg * 0.03;
    vec2 dudv1 = (texture(uNormalMap, distortedUV1).rg * 2.0 - 1.0) * uWaveStrength;
    vec2 dudv2 = (texture(uNormalMap, uvB).rg * 2.0 - 1.0) * uWaveStrength;
    vec2 totalDistortion = (dudv1 + dudv2) * edgeFade;

    // ── 4. FBM 노멀 (같은 UV 재사용) ─────────────────────────
    vec3 waterNormal = FBMNormal((uvA + uvB) * 0.5, uTime);

    // ── 5. 뷰 방향 & 프레넬 ──────────────────────────────────────
    vec3  viewDir = normalize(vToCam);
    float NdotV   = max(dot(waterNormal, viewDir), 0.0);
    float fresnel = pow(1.0 - NdotV, uFresnelPower);
    // 최소 반사율 보장 (수직에서도 약간의 반사)
    float fresnelBlend = max(fresnel, 0.15);

    // ── 6. 굴절 (FBO + Beer-Lambert 흡수) ────────────────────────
    vec2 refrUV = clamp(screenUV + totalDistortion, 0.001, 0.999);
    vec3 refrColor    = texture(uRefractionTex, refrUV).rgb;
    // ✅ totalDistortion 적용

    // Beer-Lambert: 수심이 깊을수록 빨강 소멸, 청록/파랑 잔존
    refrColor        *= exp(-uAbsorption * rawDepth);
    // 수심에 따라 물 자체 색 혼합
    refrColor         = mix(refrColor, uWaterColor.rgb, depthNorm * 0.5);

    // ── 7. 반사 (FBO) ─────────────────────────────────────────────
    vec2 reflUV = clamp(vec2(screenUV.x, 1.0 - screenUV.y) + totalDistortion, 0.001, 0.999);
    vec3 reflColor = texture(uReflectionTex, reflUV).rgb;

    // ── 8. 조명 (LightingBlock UBO 기반 Blinn-Phong) ─────────────
    vec3  lightDir = normalize(-lighting.lightDirection.xyz);
    float diff     = max(dot(waterNormal, lightDir), 0.0);
    vec3  halfDir  = normalize(lightDir + viewDir);
    float spec     = pow(max(dot(waterNormal, halfDir), 0.0), SPECULAR_SHINE);

    vec3  ambient  = lighting.ambientColor.rgb  * lighting.ambientColor.a;
    vec3  sunSpec  = lighting.lightColor.rgb    * spec * 0.8 * specStrength;

    // ── 9. 최종 합성 ─────────────────────────────────────────────
    vec3 waterColor = mix(refrColor, reflColor, fresnelBlend);

    // 조명 적용
    waterColor = waterColor * (ambient + lighting.lightColor.rgb * lighting.lightColor.a * diff)
               + sunSpec;

    // ── 10. 강가 거품 (근거리만) ─────────────────────────────────
    if (doFoam)
    {
        float foamFactor = 1.0 - smoothstep(0.0, uFoamDepth, rawDepth);
    
        vec2 foamUV = vTexCoord * 6.0 + vec2(uTime * 0.015);

        float foamNoise = texture(uNormalMap, foamUV).r;

        const float FOAM_THRESH = 0.55;
        float foam = smoothstep(FOAM_THRESH, FOAM_THRESH + 0.1, foamNoise)
                   * foamFactor
                   * edgeFade
                   * uFoamStrength;

        waterColor = mix(waterColor, vec3(1.0), foam);
    }

    // ── 11. 알파: 수심 페이드 ────────────────────────────────────
    float alpha = mix(uWaterColor.a * 0.2, uWaterColor.a, edgeFade);

    fragColor = vec4(waterColor, alpha);
}
