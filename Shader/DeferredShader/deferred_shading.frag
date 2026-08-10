//-----------------------------------------------------------------------------
// deferred_shading.frag - Aerial Perspective 및 대기 효과 통합 버전
//-----------------------------------------------------------------------------
#version 430 core

// G-Buffer 입력
uniform sampler2D gAlbedo;
uniform sampler2D gPosition;
uniform sampler2D gNormal;
uniform sampler2D gDepth;

// Shadow Map
uniform sampler2DShadow gTerrainShadowMap;
uniform sampler2DShadow gInstancesShadowMap;

uniform mat4 lightView;
uniform mat4 lightProj;
uniform mat4 lightView2;
uniform mat4 lightProj2;

// 대기 효과 유니폼
uniform vec3  uSunDirection;   
uniform vec3  uSunColor;       
uniform float uSunIntensity;   
uniform vec3  uFogParams;      // x: density, y: falloff, z: maxDist
uniform vec3  uFogColor;

uniform float uTime = 1; // C#에서 전달받는 시간 값

in vec2 TexCoord;
out vec4 fragColor;

// 카메라 UBO
layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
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

//layout(std140, binding = 1) uniform LightingBlock { vec3 ambientColor; vec3 lightDirection; vec3 lightColor;} lighting;

// ── 고성능 3D 노이즈 함수 (Pseudo-random) ──
float hash(float n) { return fract(sin(n) * 43758.5453123); }

float noise(vec3 x) {
    vec3 p = floor(x);
    vec3 f = fract(x);
    f = f * f * (3.0 - 2.0 * f);
    float n = p.x + p.y * 57.0 + 113.0 * p.z;
    return mix(mix(mix(hash(n + 0.0), hash(n + 1.0), f.x),
                   mix(hash(n + 57.0), hash(n + 58.0), f.x), f.y),
               mix(mix(hash(n + 113.0), hash(n + 114.0), f.x),
                   mix(hash(n + 170.0), hash(n + 171.0), f.x), f.y), f.z);
}

// ── 수정된 높이 지수 포그 (노이즈 포함) ──

float CalcFogFactor(float dist, vec3 worldPos) 
{
    // 1. 노이즈를 이용한 밀도 변조 (월드 좌표와 시간을 조합)
    // 노이즈 스케일(0.01)과 흐르는 속도(0.5)는 조절 가능
    float n = noise(worldPos * 0.01 + uTime * 0.5);
    
    // 2. 기본 밀도에 노이즈 적용 (노이즈가 섞인 정도를 0.5~1.0 사이로 조절)
    float density = uFogParams.x * (0.5 + 0.5 * n);
    
    // 3. 높이에 따른 감쇠 적용
    float fogAmount = density * exp(-max(worldPos.z, 0.0) * uFogParams.y) * dist;
    
    return clamp(1.0 - exp(-fogAmount), 0.0, 0.95);
}

// ── Henyey-Greenstein 위상 함수 (Mie 산란용) ──
float MiePhase(float cosTheta, float g) 
{
    float g2 = g * g;
    float denom = pow(1.0 + g2 - 2.0 * g * cosTheta, 1.5);
    return (1.0 - g2) / (4.0 * 3.14159265 * denom);
}

// ── 높이 지수 포그 (Ground Fog) ──
float CalcFogFactor(float dist, float height) 
{
    float fogAmount = uFogParams.x * exp(-max(height, 0.0) * uFogParams.y) * dist;
    return clamp(1.0 - exp(-fogAmount), 0.0, 0.95);
}

// ── Aerial Perspective (거리 기반 대기색 변이) ──
vec3 ApplyAerialPerspective(vec3 baseColor, float dist, vec3 sunDir) 
{
    // 1. 기본 대기색 설정 (하늘색 톤)
    vec3 skyBlue = vec3(0.5, 0.6, 0.75); 
    
    // 2. 태양 고도에 따른 수평선 색상 보간 (태양이 낮을수록 붉게)
    float sunHeight = max(sunDir.z, 0.0);
    vec3 horizonColor = mix(vec3(0.8, 0.35, 0.15), skyBlue, sunHeight);
    
    // 3. Rayleigh 산란 모사 (거리에 따라 대기색이 지면색을 덮음)
    // 계수(0.00004)는 씬 스케일에 맞춰 조정 가능
    float falloff = 1.0 - exp(-dist * 0.00004); 
    
    return mix(baseColor, horizonColor, falloff);
}

void main()
{
    // 1. G-Buffer 샘플링
    vec4 albedo = texture(gAlbedo, TexCoord);
    vec4 worldPos = texture(gPosition, TexCoord);
    vec4 normalData = texture(gNormal, TexCoord);
    float depth = texture(gDepth, TexCoord).r;    
    vec3 normal = normalize(normalData.xyz);
    
    // 배경(하늘)은 스카이박스가 이미 그려졌으므로 처리 제외
    if (depth > 0.999) {
        fragColor = albedo;
        return;
    }

    // 2. 기본 라이팅 계산 (Ambient + Diffuse)
    // 현재 그림자 맵 미구현 상태이므로 shadowFactor는 1.0으로 가정
    vec3 lightDir = normalize(-lighting.lightDirection);

    // 섀도우 맵 구현 시 이 함수를 통해 0(그림자) ~ 1(빛) 값을 가져오게 됩니다.
    // 지형과 물체 모두 동일한 섀도우 맵을 참조하도록 설계될 예정입니다.
    float shadowTerrain = 1.0; 
    float shadowObjects = 1.0; 
    float combinedShadow = shadowTerrain * shadowObjects;

    // 기존: float diff = max(dot(normal, lightDir), 0.0);
    // 수정: 하프-람베르트 적용 (그늘진 부분도 부드럽게 묘사됨)
    float nDotL = dot(normal, lightDir);
    float halfLambert = nDotL * 0.5 + 0.5;
    halfLambert = pow(halfLambert, 2.0); // 감쇠 곡선 조정

    // 그림자 값을 Diffuse에 곱해줌
    vec3 result = (lighting.ambientColor + combinedShadow * halfLambert * lighting.lightColor) * albedo.rgb;

    // 3. 대기 파라미터 계산
    vec3 camPos = camera.cameraPos.xyz;
    vec3 vToPos = worldPos.xyz - camPos;
    float dist = length(vToPos);
    vec3 viewDir = normalize(vToPos);
    vec3 sDir = normalize(-uSunDirection); // 지표->태양 방향

    // [Step A] Aerial Perspective 적용
    // 멀리 있는 물체일수록 대기 산란광에 의해 푸른색/노을색 톤이 입혀짐
    result = ApplyAerialPerspective(result, dist, sDir);

    // [Step B] Mie Scattering 계산 (태양 주변 눈부심)
    float cosTheta = dot(viewDir, sDir);
    float mie = MiePhase(cosTheta, 0.96) * uSunIntensity;
    float mieAccum = 1.0 - exp(-dist * 0.0001);
    vec3 mieColor = uSunColor * mie * mieAccum;
    
    // 산란광 합산
    result += mieColor;

    // [Step C] Height Fog 적용 (노이즈 포함)
    // worldPos.xyz를 넘겨 노이즈가 위치에 따라 다르게 계산되도록 함
    float fogFactor = CalcFogFactor(min(dist, uFogParams.z), worldPos.xyz);
    
    result = mix(result, uFogColor + mieColor * 0.2, fogFactor); 

    fragColor = vec4(result, albedo.a);
}