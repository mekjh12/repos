#version 450 core
#include "terrain_params.glsl"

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

// ── 텍스처 샘플러 ─────────────────────────────────────────────
uniform sampler2D uHeightMap;
uniform sampler2D uNormalMap;
uniform sampler2D uTextureHeight0;
uniform sampler2D uTextureHeight1;
uniform sampler2D uTextureHeight2;
uniform sampler2D uTextureHeight3;
uniform sampler2D uTextureHeight4;
uniform sampler2D uDetailMap;
uniform sampler2D uRockTexture;
uniform sampler2D uFaultTexture;
uniform sampler2D uFeatureSDF;

// ── far 전용 uniform ──────────────────────────────────────────
uniform bool  uHasFaultMap        = false;
uniform float uFarNormalStrength  = 2.0;
uniform float uTime               = 0.0;
uniform float uRoadTerrainBlend     = 0.3;
uniform float uWaterwayTerrainBlend = 0.2;

// SDF
const float SDF_RANGE         = 500.0;
uniform float uSdfTexelM          = 20.25;
uniform float uWaterwayHalfWidthM = 10.0;
uniform float uMotorwayHalfWidthM = 3.0;
uniform float uPrimaryHalfWidthM  = 2.0;
uniform float uLowroadHalfWidthM  = 1.0;

// 채널별 거리 페이드
uniform bool  uWaterwayFadeEnabled = false;
uniform float uWaterwayFadeStartM  = 2000.0;
uniform float uWaterwayFadeEndM    = 8000.0;
uniform bool  uMotorwayFadeEnabled = false;
uniform float uMotorwayFadeStartM  = 5000.0;
uniform float uMotorwayFadeEndM    = 8000.0;
uniform bool  uPrimaryFadeEnabled  = true;
uniform float uPrimaryFadeStartM   = 3000.0;
uniform float uPrimaryFadeEndM     = 13000.0;
uniform bool  uLowroadFadeEnabled  = true;
uniform float uLowroadFadeStartM   = 3000.0;
uniform float uLowroadFadeEndM     = 9000.0;

// ── 피처 색상 상수 ────────────────────────────────────────────
const vec3 WATERWAY_COLOR  = vec3(0.15, 0.35, 0.65);
const vec3 ROAD_HIGH_COLOR = vec3(0.3);
const vec3 ROAD_MID_COLOR  = vec3(0.5);
const vec3 ROAD_LOW_COLOR  = vec3(0.65, 0.62, 0.58);

// ═════════════════════════════════════════════════════════════
// §1. 헬퍼
// ═════════════════════════════════════════════════════════════

float CalcDistFade(float camDist, bool enabled, float startM, float endM)
{
    if (!enabled) return 1.0;
    return 1.0 - smoothstep(startM, endM, camDist);
}

vec2 ToSdfUV(vec2 uv)
{
    return vec2(uv.x, uv.y);
}

// ═════════════════════════════════════════════════════════════
// §2. 노이즈
// ═════════════════════════════════════════════════════════════

float Hash21(vec2 p)
{
    p = fract(p * vec2(127.1, 311.7));
    p += dot(p, p + 19.19);
    return fract(p.x * p.y);
}

float ValueNoise(vec2 p)
{
    vec2 i = floor(p);
    vec2 f = fract(p);
    vec2 u = f * f * (3.0 - 2.0 * f);
    return mix(mix(Hash21(i + vec2(0,0)), Hash21(i + vec2(1,0)), u.x),
               mix(Hash21(i + vec2(0,1)), Hash21(i + vec2(1,1)), u.x), u.y);
}

// ═════════════════════════════════════════════════════════════
// §3. SDF 피처 마스크
// ═════════════════════════════════════════════════════════════

float LineMask(float d, float halfWidthM, float pixelM, float inkMin)
{
    float resLimit = 0.3 * uSdfTexelM;
    float drawHW   = max(halfWidthM, max(resLimit, 0.5 * pixelM));
    float ink      = clamp(halfWidthM / drawHW, inkMin, 1.0);
    float aa       = 0.5 * pixelM;
    return (1.0 - smoothstep(drawHW - aa, drawHW + aa, d)) * ink;
}

void SampleFeatureMasks(vec2 uv, float pixelM, float waterFade, float camDist,
                        out float maskWaterway,
                        out float maskMotorway,
                        out float maskPrimary,
                        out float maskLowroad)
{
    vec4 t = texture(uFeatureSDF, ToSdfUV(uv));

    float signedDistR = (t.r - 0.5) * 2.0 * SDF_RANGE;
    float distG = t.g * SDF_RANGE;
    float distB = t.b * SDF_RANGE;
    float distA = t.a * SDF_RANGE;

    maskWaterway = LineMask(signedDistR, uWaterwayHalfWidthM, pixelM, 0.0) * waterFade
                 * CalcDistFade(camDist, uWaterwayFadeEnabled, uWaterwayFadeStartM, uWaterwayFadeEndM);

    maskMotorway = LineMask(distG, uMotorwayHalfWidthM, pixelM, 1.0)
                 * CalcDistFade(camDist, uMotorwayFadeEnabled, uMotorwayFadeStartM, uMotorwayFadeEndM);

    maskPrimary  = LineMask(distB, uPrimaryHalfWidthM, pixelM, 1.0)
                 * CalcDistFade(camDist, uPrimaryFadeEnabled, uPrimaryFadeStartM, uPrimaryFadeEndM);

    maskLowroad  = LineMask(distA, uLowroadHalfWidthM, pixelM, 1.0)
                 * CalcDistFade(camDist, uLowroadFadeEnabled, uLowroadFadeStartM, uLowroadFadeEndM);
}

// ═════════════════════════════════════════════════════════════
// §4. 지형 텍스처 블렌딩
// ═════════════════════════════════════════════════════════════

vec4 GetTriplanar(sampler2D tex, vec3 p, vec3 n, float scale)
{
    vec3 w = pow(abs(n), vec3(4.0));
    w /= (w.x + w.y + w.z);

    float camDist = length(camera.cameraPos.xyz - p);
    float fade    = clamp(camDist / TRIPLANAR_FADE_DISTANCE, 0.0, 1.0);
    float s       = mix(scale, scale * 0.1, fade);

    return texture(tex, p.zy * s) * w.x
         + texture(tex, p.xz * s) * w.y
         + texture(tex, p.xy * s) * w.z;
}

vec3 ApplyFaultSystem(vec3 p, out float faultZoneMask)
{
    faultZoneMask = 0.0;
    if (!uHasFaultMap) return p;

    vec3 fd = texture(uFaultTexture, p.xy * uFaultMapScale).rgb;
    faultZoneMask = 1.0 - smoothstep(0.0, uFaultZoneWidth, fd.g);
    p.z += (fd.r * 2.0 - 1.0) * uFaultDisplacementScale;
    return p;
}

vec4 GroundColor(float h, vec2 uv)
{
    if (h < uHeight0)
        return texture(uTextureHeight0, uv);
    if (h < uHeight1)
        return mix(texture(uTextureHeight0, uv), texture(uTextureHeight1, uv),
                   (h - uHeight0) / (uHeight1 - uHeight0));
    if (h < uHeight2)
        return mix(texture(uTextureHeight1, uv), texture(uTextureHeight2, uv),
                   (h - uHeight1) / (uHeight2 - uHeight1));
    if (h < uHeight3)
        return mix(texture(uTextureHeight2, uv), texture(uTextureHeight3, uv),
                   (h - uHeight2) / (uHeight3 - uHeight2));
    return mix(texture(uTextureHeight3, uv), texture(uTextureHeight4, uv),
               clamp((h - uHeight3) / (uHeight4 - uHeight3), 0.0, 1.0));
}

vec4 BlendTerrainTextures(vec3 worldPos, vec3 normalWorld, vec2 mapUV, float pixelM, float waterFade)
{
    float worldTexScale = uColorTexcoordScaling * 0.00001;
    vec2  topDownUV     = worldPos.xy * worldTexScale;

    // 높이·경사 기반 지형색
    vec4  heightColor = GroundColor(worldPos.z, topDownUV);
    float slope       = 1.0 - clamp(normalWorld.z, 0.0, 1.0);
    float slopeBlend  = smoothstep(uSlopeBlendEdge0, uSlopeBlendEdge1, slope);
    vec4  rockColor   = GetTriplanar(uRockTexture, worldPos, normalWorld, worldTexScale);

    // 단층·지층
    float camDist = length(camera.cameraPos.xyz - worldPos);
    float faultZoneMask;
    vec3  displacedPos    = ApplyFaultSystem(worldPos, faultZoneMask);
    float distBlendFactor = 1.0 - smoothstep(200.0, 300.0, camDist);
    float strataInput     = (displacedPos.z + displacedPos.y * 0.2) * 10.0;
    float strataPattern   = 0.9 + 0.1 * sin(strataInput) * distBlendFactor
                          + sin(displacedPos.z * 2.0 + displacedPos.x * 0.5) * 0.05;
    vec3  strataColor     = mix(vec3(0.9, 0.8, 0.7), vec3(1.0), strataPattern);
    strataColor   = mix(strataColor, vec3(0.45, 0.4, 0.35), faultZoneMask * uFaultZoneIntensity);
    rockColor.rgb *= strataPattern * strataColor;

    vec4 finalColor = mix(heightColor, rockColor, slopeBlend);

    if (uIsDetailMap != 0)
        finalColor *= texture(uDetailMap, topDownUV * 15.0);

    // SDF 피처 마스크
    float maskWaterway, maskMotorway, maskPrimary, maskLowroad;
    SampleFeatureMasks(mapUV, pixelM, waterFade, camDist,
                       maskWaterway, maskMotorway, maskPrimary, maskLowroad);

    // 피처색 합성: 소로 → 국도 → 고속도로 → 강줄기
    vec3 terrainColor    = finalColor.rgb;
    finalColor.rgb = mix(finalColor.rgb,
                         mix(ROAD_LOW_COLOR,  terrainColor, uRoadTerrainBlend),  maskLowroad);
    finalColor.rgb = mix(finalColor.rgb,
                         mix(ROAD_MID_COLOR,  terrainColor, uRoadTerrainBlend),  maskPrimary);
    finalColor.rgb = mix(finalColor.rgb,
                         mix(ROAD_HIGH_COLOR, terrainColor, uRoadTerrainBlend),  maskMotorway);
    finalColor.rgb = mix(finalColor.rgb,
                         mix(WATERWAY_COLOR,  terrainColor, uWaterwayTerrainBlend), maskWaterway);

    return finalColor;
}

// ═════════════════════════════════════════════════════════════
// §5. main
// ═════════════════════════════════════════════════════════════

void main()
{
    float height   = texture(uHeightMap, vUv).r;
    vec3  worldPos = vec3(fragPos.xy, height);

    vec2  fw     = fwidth(fragPos.xy);
    float pixelM = max(0.5 * (fw.x + fw.y), 1e-3);

    float camDist = length(camera.cameraPos.xyz - worldPos);

    // 노말 샘플링
    vec3 rawNormal = texture(uNormalMap, vUv).rgb * 2.0 - 1.0;
    rawNormal.xy  *= uFarNormalStrength;
    vec3 normal    = normalize(rawNormal);

    // 경사 기반 수면 억제
    float waterSlopeFade = 1.0 - smoothstep(0.1, 0.3, 1.0 - normal.z);

    // 강줄기 마스크
    float _mWW, _mMW, _mPW, _mLR;
    SampleFeatureMasks(vUv, pixelM, waterSlopeFade, camDist,
                       _mWW, _mMW, _mPW, _mLR);
    float combinedWaterMask = _mWW;

    // 수면 법선 애니메이션
    if (combinedWaterMask > 0.001)
    {
        vec2 waterScrollUV = vUv + vec2(uTime * 0.0015, uTime * 0.0008) * combinedWaterMask;
        vec2 normalUV      = mix(vUv, waterScrollUV, combinedWaterMask);

        rawNormal    = texture(uNormalMap, normalUV).rgb * 2.0 - 1.0;
        rawNormal.xy *= uFarNormalStrength;
        normal       = normalize(rawNormal);

        vec2  p  = worldPos.xy * 0.002 + uTime * 0.15;
        vec2  p2 = worldPos.xy * 0.005 - uTime * 0.22;

        float wave = (ValueNoise(p)  - 0.5) * 0.7
                   + (ValueNoise(p2) - 0.5) * 0.3;
        wave *= uWaterNormalStrength;

        normal.x += wave * combinedWaterMask;
        normal.y += wave * 0.8 * combinedWaterMask;
        normal    = normalize(normal);
    }

    vec3 albedo = BlendTerrainTextures(worldPos, normal, vUv, pixelM, waterSlopeFade).rgb;

    gAlbedo   = vec4(albedo, 1.0);
    gPosition = vec4(fragPos.xyz, 1.0);
    gNormal   = vec4(normal, 1.0);
    gDepth    = viewDepth / DEPTH_SCALE;
}
