#version 450 core
#extension GL_ARB_bindless_texture : require

#include "inc_noise.glsl"
#include "inc_heightmap.glsl"
#include "inc_terrain_blend.glsl"
#include "inc_far_surface.glsl"
#include "inc_structure.glsl"

// ── G-Buffer 출력 ─────────────────────────────────────────────
layout(location = 0) out vec4  gAlbedo;
layout(location = 1) out vec4  gPosition;
layout(location = 2) out vec4  gNormal;
layout(location = 3) out float gDepth;
layout(location = 4) out vec4  gStructure;

// ── SSBO : 타일별 바인드리스 핸들 ────────────────────────────
layout(std430, binding = 5) readonly buffer NormalMapHandles { uvec2 normalHandles[]; };
layout(std430, binding = 6) readonly buffer SdfMapHandles    { uvec2 sdfHandles[];    };

// ── TES → FS 인터페이스 ───────────────────────────────────────
in TES_OUT {
    vec2      patchUV;
    vec4      fragPos;
    float     viewDepth;
    vec3      viewPosOut;
    flat uint tileIndex;
    float     debugValue;
    float     tessLevel;
    vec2      tileWorldSize;
    flat int  isNewTile;
    float     fadeT;
    float     outerBlendT;
    vec3      debugvalue;
} frag_in;

uniform uvec2 uMidNormalHandle;

// ── SDF 블렌딩 파라미터 ───────────────────────────────────────
uniform float uSdfRange;       //= 160.0
uniform float uFeatureEdge;    //= 0.06
uniform float uRiverBankWidth; //= 0.10

uniform float uIsoWater;    //= 0.90
uniform float uIsoMotorway; //= 0.93
uniform float uIsoRoad;     //= 0.92
uniform float uIsoPath;     //= 0.91

// ═════════════════════════════════════════════════════════════
// §1. 유틸리티
// ═════════════════════════════════════════════════════════════

vec3 IndexColor(uint i)
{
    return fract(vec3(i) * vec3(0.6180339, 0.4142135, 0.7320508));
}

vec3 SampleNormal(vec2 uv, out bool hasMap)
{
    uvec2 h = normalHandles[frag_in.tileIndex];
    hasMap  = IsValid(h);
    if (!hasMap) return vec3(0.0, 0.0, 1.0);
    return normalize(texture(sampler2D(h), uv).rgb * 2.0 - 1.0);
}

// ═════════════════════════════════════════════════════════════
// §2. SDF 피처 캐시
// ═════════════════════════════════════════════════════════════

float gMaskWater;
float gMaskMotorway;
float gMaskRoad;
float gMaskPath;
float gMaskRiverBank;
bool  gHasSdf;

float SdfMask(float d, float iso, float soften)
{
    return 1.0 - smoothstep(iso - soften, iso + soften, d);
}

void InitFeatureCache()
{
    uvec2 sh = sdfHandles[frag_in.tileIndex];
    gHasSdf  = IsValid(sh);

    vec4  sv              = gHasSdf ? texture(sampler2D(sh), frag_in.patchUV) : vec4(0.0);
    float signedDistWater = (sv.r - 0.5) * 2.0 * uSdfRange;

    float edgeM      = uFeatureEdge * uSdfRange;
    float biasedDist = signedDistWater + 3.0;
    gMaskWater    = gHasSdf ? (1.0 - smoothstep(-edgeM, edgeM, biasedDist)) : 0.0;
    gMaskMotorway = gHasSdf ? SdfMask(sv.g, uIsoMotorway, uFeatureEdge) : 0.0;
    gMaskRoad     = gHasSdf ? SdfMask(sv.b, uIsoRoad,     uFeatureEdge) : 0.0;
    gMaskPath     = gHasSdf ? SdfMask(sv.a, uIsoPath,     uFeatureEdge) : 0.0;

    float bankM    = uRiverBankWidth * uSdfRange;
    float inner    = 1.0 - smoothstep(-bankM, 0.0, signedDistWater);
    gMaskRiverBank = gMaskWater * (1.0 - inner);
}

// ═════════════════════════════════════════════════════════════
// §3. 디버그 알베도
// ═════════════════════════════════════════════════════════════

vec3 DebugAlbedo(vec2 uv)
{
    if (uDebugMode == 2)
    {
        uvec2 h = normalHandles[frag_in.tileIndex];
        if (!IsValid(h)) return MISSING_TEX.rgb;
        return texture(sampler2D(h), uv).rgb;
    }
    else if (uDebugMode == 3)
    {
        bool hasMap;
        vec3 n = SampleNormal(uv, hasMap);
        if (!hasMap) return MISSING_TEX.rgb;
        return n * 0.5 + 0.5;
    }
    else if (uDebugMode == 4)
    {
        if (!gHasSdf) return MISSING_TEX.rgb;
        vec3 c = vec3(0.15, 0.25, 0.15);
        c = mix(c, vec3(0.55, 0.50, 0.45), gMaskPath);
        c = mix(c, vec3(0.60, 0.48, 0.30), gMaskRoad);
        c = mix(c, vec3(0.25, 0.25, 0.30), gMaskMotorway);
        c = mix(c, vec3(0.20, 0.45, 0.75), gMaskWater);
        c = mix(c, vec3(0.90, 0.80, 0.40), gMaskRiverBank * 0.6);
        return c;
    }
    else if (uDebugMode == 5)
    {
        return IndexColor(frag_in.tileIndex);
    }
    else if (uDebugMode == 1)
    {
        float v = frag_in.debugValue;
        if (v < -2.5) return vec3(0.5);
        if (v < -1.5) return vec3(1.0, 0.0, 1.0);
        if (v < -0.5) return vec3(1.0, 0.0, 0.0);
        if (v >  1.5) return vec3(1.0, 1.0, 0.0);
        if (v >  0.5) return vec3(0.0, 1.0, 0.0);
        return vec3(0.0, v, 1.0 - v);
    }

    vec2  checker = floor(uv * 9.0);
    float c       = mod(checker.x + checker.y, 2.0);
    return vec3(0.3 + c * 0.3);
}

// ═════════════════════════════════════════════════════════════
// §4. main
// ═════════════════════════════════════════════════════════════

void main()
{
    InitFeatureCache();

    vec2 uv       = frag_in.patchUV;
    vec3 worldPos = frag_in.fragPos.xyz;

    bool hasNormalMap;
    vec3 normalWorld = SampleNormal(uv, hasNormalMap);

    // ── 중거리(Mid) 법선 ─────────────────────────────────────
    vec2  midUV = (worldPos.xy - uMidWorldOrigin) / uMidWorldSize;
    float midW  = 0.0;

    if (IsValid(uMidNormalHandle)
        && uMidWorldSize.x > 0.0
        && all(greaterThanEqual(midUV, vec2(0.0)))
        && all(lessThanEqual   (midUV, vec2(1.0))))
    {
        vec2 dEdge = min(midUV, 1.0 - midUV);
        midW = smoothstep(0.0, 0.04, min(dEdge.x, dEdge.y));

        if (midW > 0.0)
        {
            vec3 midN = normalize(
                texture(sampler2D(uMidNormalHandle), midUV).rgb * 2.0 - 1.0);
            normalWorld  = normalize(mix(normalWorld, midN, midW));
            hasNormalMap = true;
        }
    }

    // ── 외곽 링 법선 블렌딩 ──────────────────────────────────
    if (frag_in.outerBlendT > 0.0 && IsValid(uFarNormalHandle))
    {
        vec2 farUV   = (worldPos.xy - uFarWorldOrigin) / uFarWorldSize;
        vec3 farNorm = normalize(
            texture(sampler2D(uFarNormalHandle), clamp(farUV, 0.0, 1.0)).rgb * 2.0 - 1.0);
        normalWorld = normalize(mix(normalWorld, farNorm, frag_in.outerBlendT));
    }

    vec3 albedo;
    vec3 outNormal;

    if (uDebugMode == MODE_NORMAL)
    {
        float waterFade = 1.0 - smoothstep(0.1, 0.3, 1.0 - normalWorld.z);

        FeatureMasks masks;
        masks.water     = gMaskWater;
        masks.motorway  = gMaskMotorway;
        masks.road      = gMaskRoad;
        masks.path      = gMaskPath;
        masks.riverBank = gMaskRiverBank;

        albedo = BlendTerrain(worldPos, normalWorld, masks, waterFade).rgb;

        if (any(isnan(albedo)) || any(isinf(albedo)))
            albedo = vec3(1.0, 0.0, 1.0);

        // ── 수면 법선 애니메이션 ─────────────────────────────
        if (gMaskWater > 0.0)
        {
            vec2 scrollUV = frag_in.patchUV + vec2(time * 0.0015, time * 0.0008);
            bool hasMap;
            vec3 waterN = SampleNormal(scrollUV, hasMap);
            if (hasMap) normalWorld = mix(normalWorld, waterN, gMaskWater);

            vec2  p    = frag_in.fragPos.xy * 0.002 + time * 0.15;
            vec2  p2   = frag_in.fragPos.xy * 0.005 - time * 0.22;
            float wave = (noise2d(p)  - 0.5) * 0.7
                       + (noise2d(p2) - 0.5) * 0.3;
            wave *= uWaterNormalStrength * gMaskWater;

            normalWorld.x += wave;
            normalWorld.y += wave * 0.8;
            normalWorld    = normalize(normalWorld);
        }

        outNormal = normalWorld;

        // ── 신규 타일 페이드인 ───────────────────────────────
        if (frag_in.isNewTile != 0 && frag_in.fadeT < 1.0
            && IsValid(uFarHeightHandle) && IsValid(uFarNormalHandle))
        {
            vec3 farAlbedo, farNormal;
            FarTerrainSurface(worldPos, farAlbedo, farNormal);

            float t   = smoothstep(0.0, 1.0, frag_in.fadeT);
            albedo    = mix(farAlbedo, albedo, t);
            outNormal = normalize(mix(farNormal, outNormal, t));
        }
    }
    else if (uDebugMode == MODE_LIT)
    {
        albedo    = vec3(0.5);
        outNormal = normalWorld;
    }
    else
    {
        albedo    = DebugAlbedo(uv);
        outNormal = vec3(0.0, 0.0, 1.0);
    }

    gAlbedo    = vec4(albedo, 1.0);
    gPosition  = vec4(worldPos, 1.0);
    gNormal    = vec4(outNormal, 1.0);
    gDepth     = frag_in.viewDepth / DEPTH_SCALE;
    gStructure = CalculateStructureOutput(frag_in.viewPosOut.z);

    if (uShowGridLines != 0)
    {
        if (uv.x < 0.001 || uv.x > 0.999 || uv.y < 0.001 || uv.y > 0.999)
            gAlbedo = vec4(1.0, 0.0, 1.0, 1.0);
    }
}