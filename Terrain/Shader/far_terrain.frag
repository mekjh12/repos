#version 450 core
layout(location = 0) out vec4  gAlbedo;
layout(location = 1) out vec4  gPosition;
layout(location = 2) out vec4  gNormal;
layout(location = 3) out float gDepth;

layout(std140, binding = 0) uniform CameraBlock {
    mat4 view; mat4 proj; mat4 vp; mat4 invVp; vec4 cameraPos;
} camera;

in vec2  vUv;
in vec4  fragPos;
in float viewDepth;
in vec3  viewPosOut;
in float vHRatio;

uniform sampler2D uHeightMap;
uniform sampler2D uNormalMap;
uniform sampler2D gTextureHeight0;
uniform sampler2D gTextureHeight1;
uniform sampler2D gTextureHeight2;
uniform sampler2D gTextureHeight3;
uniform sampler2D gTextureHeight4;
uniform sampler2D gDetailMap;
uniform sampler2D gRockTexture;
uniform sampler2D gFaultTexture;          // 추가
uniform bool      gHasFaultMap = false;   // 추가 (미바인딩 시 단층 생략)

// ── 근거리(terrain_gpu.frag)와 동일한 기본값 ──
uniform float gColorTexcoordScaling   = 800.0;
uniform float gSlopeBlendEdge0        = 0.35;
uniform float gSlopeBlendEdge1        = 0.60;
uniform float gFaultMapScale          = 0.0001;
uniform float gFaultDisplacementScale = 80.0;
uniform float gFaultZoneWidth         = 0.05;
uniform float gFaultZoneIntensity     = 0.7;
uniform bool  gIsDetailMap            = true;
uniform float gHeight0 = 100.0;
uniform float gHeight1 = 300.0;
uniform float gHeight2 = 500.0;
uniform float gHeight3 = 800.0;
uniform float gHeight4 = 1200.0;

uniform float uFarNormalStrength = 2.0;


const float TRIPLANAR_FADE_DISTANCE = 2500.0;
const float DEPTH_SCALE             = 100000.0;

// ── 트라이플래너 (근거리 GetTriplanarTextureAdvanced 와 동일) ──
vec4 GetTriplanar(sampler2D tex, vec3 p, vec3 n, float scale)
{
    float microScale = scale;
    float macroScale = scale * 0.1;

    vec3 w = pow(abs(n), vec3(4.0));
    w /= (w.x + w.y + w.z);

    vec4 micro = texture(tex, p.zy * microScale) * w.x
               + texture(tex, p.xz * microScale) * w.y
               + texture(tex, p.xy * microScale) * w.z;

    vec4 macro = texture(tex, p.zy * macroScale) * w.x
               + texture(tex, p.xz * macroScale) * w.y
               + texture(tex, p.xy * macroScale) * w.z;

    float fade = clamp(length(camera.cameraPos.xyz - p) / TRIPLANAR_FADE_DISTANCE, 0.0, 1.0);
    return mix(micro, macro, fade);
}

// ── 단층 (근거리 ApplyFaultSystem 과 동일) ──
vec3 ApplyFaultSystem(vec3 p, out float faultZoneMask)
{
    faultZoneMask = 0.0;
    if (!gHasFaultMap) return p;

    vec3 fd = texture(gFaultTexture, p.xy * gFaultMapScale).rgb;
    faultZoneMask = 1.0 - smoothstep(0.0, gFaultZoneWidth, fd.g);
    p.z += (fd.r * 2.0 - 1.0) * gFaultDisplacementScale;
    return p;
}

// ── 높이 기반 지면 색 (근거리 1번 단계와 동일) ──
vec4 GroundColor(float h, vec2 uv)
{
    if (h < gHeight0)
        return texture(gTextureHeight0, uv);
    if (h < gHeight1)
        return mix(texture(gTextureHeight0, uv), texture(gTextureHeight1, uv),
                   (h - gHeight0) / (gHeight1 - gHeight0));
    if (h < gHeight2)
        return mix(texture(gTextureHeight1, uv), texture(gTextureHeight2, uv),
                   (h - gHeight1) / (gHeight2 - gHeight1));
    if (h < gHeight3)
        return mix(texture(gTextureHeight2, uv), texture(gTextureHeight3, uv),
                   (h - gHeight2) / (gHeight3 - gHeight2));
    return mix(texture(gTextureHeight3, uv), texture(gTextureHeight4, uv),
               clamp((h - gHeight3) / (gHeight4 - gHeight3), 0.0, 1.0));
}

// ── 근거리 BlendTerrainTexturesAdvanced 에서 도로/강만 뺀 것 ──
vec4 BlendTerrainTextures(vec3 worldPos, vec3 normalWorld)
{
    float worldTexScale = gColorTexcoordScaling * 0.00001;
    vec2  topDownUV     = worldPos.xy * worldTexScale;

    // 1. 높이 기반 기본 색상
    vec4 heightColor = GroundColor(worldPos.z, topDownUV);

    // 2~3. 경사도 기반 바위
    float slope      = 1.0 - clamp(normalWorld.z, 0.0, 1.0);
    float slopeBlend = smoothstep(gSlopeBlendEdge0, gSlopeBlendEdge1, slope);
    vec4  rockColor  = GetTriplanar(gRockTexture, worldPos, normalWorld, worldTexScale);

    // 4. 단층 + 지층
    float camDist         = length(camera.cameraPos.xyz - worldPos);
    float faultZoneMask;
    vec3  displacedPos    = ApplyFaultSystem(worldPos, faultZoneMask);
    float distBlendFactor = 1.0 - smoothstep(200.0, 300.0, camDist);
    float strataInput     = (displacedPos.z + displacedPos.y * 0.2) * 10.0;
    float strataPattern   = 0.9 + 0.1 * sin(strataInput) * distBlendFactor
                          + sin(displacedPos.z * 2.0 + displacedPos.x * 0.5) * 0.05;
    vec3  strataColor     = mix(vec3(0.9, 0.8, 0.7), vec3(1.0), strataPattern);
    strataColor = mix(strataColor, vec3(0.45, 0.4, 0.35), faultZoneMask * gFaultZoneIntensity);
    rockColor.rgb *= strataPattern * strataColor;

    // 5. 합성
    vec4 finalColor = mix(heightColor, rockColor, slopeBlend);

    // 8. 디테일맵
    if (gIsDetailMap)
        finalColor *= texture(gDetailMap, topDownUV * 15.0);

    return finalColor;
}

void main()
{
    // 높이: 정점 보간값 대신 픽셀 단위 샘플 (근거리의 worldPos.z 역할)
    float height   = texture(uHeightMap, vUv).r;
    vec3  worldPos = vec3(fragPos.xy, height);

    vec3 n = texture(uNormalMap, vUv).rgb * 2.0 - 1.0;
    n.xy *= uFarNormalStrength;   // 고도 배율 → 상수 배율
    vec3 normal = normalize(n);

    vec3 albedo = BlendTerrainTextures(worldPos, normal).rgb;

    gAlbedo   = vec4(albedo, 1.0);
    gPosition = vec4(fragPos.xyz, 1.0);
    gNormal   = vec4(normal, 1.0);
    gDepth    = viewDepth / DEPTH_SCALE;
}