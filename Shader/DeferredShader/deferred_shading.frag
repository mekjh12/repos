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
//uniform vec3  uFogParams;      // x: density, y: falloff, z: maxDist
//uniform vec3  uFogColor;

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

// ── Henyey-Greenstein 위상 함수 (Mie 산란용) ──
float MiePhase(float cosTheta, float g) 
{
    float g2 = g * g;
    float denom = pow(1.0 + g2 - 2.0 * g * cosTheta, 1.5);
    return (1.0 - g2) / (4.0 * 3.14159265 * denom);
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
    
    // 먼 곳은 처리 제외
    if (depth > 0.9999f) {
        fragColor = albedo;
        return;
    }

    // 2. 기본 라이팅 계산 (Ambient + Diffuse)
    vec3 lightDir = normalize(lighting.lightDirection);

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

    fragColor = vec4(result, albedo.a);
}