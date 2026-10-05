// terrain_zone.frag
// 고해상도 존 렌더링 전용 프래그먼트 셰이더.
// terrain_gpu.frag 에서 아래 항목을 제거/교체:
//   - NormalMapHandles SSBO  → uNormalHandle 유니폼
//   - FeatureMapHandles SSBO → uFeatureHandle 유니폼 (없으면 0)
//   - fadeT / isNewTile 페이드 로직
//   - tileIdx flat 입력
// 나머지 텍스처 블렌딩(높이·경사·단층·도로·강·디테일)은 동일하게 유지.
#version 450 core
#extension GL_ARB_bindless_texture : require

// ── G-Buffer 출력 ─────────────────────────────────────────────
layout(location = 0) out vec4  gAlbedo;
layout(location = 1) out vec4  gPosition;
layout(location = 2) out vec4  gNormal;
layout(location = 3) out float gDepth;
layout(location = 4) out vec4  gStructure;

// ── 카메라 UBO ────────────────────────────────────────────────
layout(std140, binding = 0) uniform CameraBlock {
    mat4 view; mat4 proj; mat4 vp; mat4 invVp; vec4 cameraPos;
} camera;

// ── 공통 지형 텍스처 핸들 UBO (binding 7) ────────────────────
layout(std140, binding = 7) uniform TerrainTexHandles { uvec2 terrainHandles[12]; };

#define H_GROUND0      0
#define H_GROUND1      1
#define H_GROUND2      2
#define H_GROUND3      3
#define H_GROUND4      4
#define H_ROCK         5
#define H_MOSS_ROCK    6
#define H_ROAD         7
#define H_RIVER        8
#define H_FAULT        9
#define H_DETAIL       10
#define H_WATER_NORMAL 11

// ── TES 입력 ──────────────────────────────────────────────────
in TES_OUT {
    vec2  uv;
    vec4  fragPos;
    float viewDepth;
    vec3  viewPosOut;
} frag_in;

// ── 존별 바인드리스 핸들 유니폼 ──────────────────────────────
// GPU Driven 과 달리 SSBO 없이 드로우콜마다 C# 에서 직접 업로드
uniform uvec2 uNormalHandle;   // 법선맵 핸들 (없으면 0)
uniform uvec2 uFeatureHandle;  // 피처맵 핸들 (없으면 0)

// ── 공통 uniform ──────────────────────────────────────────────
uniform float gColorTexcoordScaling   = 800.0;
uniform float gSlopeBlendEdge0        = 0.35;
uniform float gSlopeBlendEdge1        = 0.60;
uniform float gFaultMapScale          = 0.0001;
uniform float gFaultDisplacementScale = 80.0;
uniform float gFaultZoneWidth         = 0.05;
uniform float gFaultZoneIntensity     = 0.7;
uniform int   gRiverEdgeDist          = 14;
uniform bool  gIsDetailMap            = true;
uniform float gHeight0 = 100.0;
uniform float gHeight1 = 300.0;
uniform float gHeight2 = 500.0;
uniform float gHeight3 = 800.0;
uniform float gHeight4 = 1200.0;

uniform int   uDebugMode = 7;

const int MODE_LIT    = 6;
const int MODE_NORMAL = 7;
const float DEPTH_SCALE = 100000.0;
const vec4  MISSING_TEX = vec4(1.0, 0.0, 1.0, 1.0);

// ── 피처맵 비트 레이아웃 ─────────────────────────────────────
const uint ROAD_BIT        = 0x01u;
const uint ROAD_TYPE_MASK  = 0x06u;
const uint WATER_BIT       = 0x08u;
const uint WATER_DIST_MASK = 0xF0u;

// ── 헬퍼 ─────────────────────────────────────────────────────
bool IsValid(uvec2 h) { return (h.x | h.y) != 0u; }

vec4 SafeTexture(uvec2 h, vec2 uv)
{
    if (!IsValid(h)) return MISSING_TEX;
    return texture(sampler2D(h), uv);
}

// ── 법선 샘플링 (유니폼 핸들 사용) ──────────────────────────
vec3 SampleNormal(vec2 uv, out bool hasMap)
{
    hasMap = IsValid(uNormalHandle);
    if (!hasMap) return vec3(0.0, 0.0, 1.0);
    return normalize(texture(sampler2D(uNormalHandle), uv).rgb * 2.0 - 1.0);
}

// ── 피처맵 샘플링 (유니폼 핸들 사용) ────────────────────────
uint SampleFeature(vec2 uv)
{
    if (!IsValid(uFeatureHandle)) return 0u;
    return texture(usampler2D(uFeatureHandle), uv).r;
}

uint SampleFeatureDbg(vec2 uv, out bool hasMap)
{
    hasMap = IsValid(uFeatureHandle);
    if (!hasMap) return 0u;
    return texture(usampler2D(uFeatureHandle), uv).r;
}

// ── Structure 버퍼 ────────────────────────────────────────────
vec4 CalculateStructureOutput(float z)
{
    uint  zBits = floatBitsToUint(z);
    uint  hBits = zBits & 0xFFFFE000u;
    float h     = uintBitsToFloat(hBits);
    float dzdx  = dFdxFine(z) * 64.0;
    float dzdy  = dFdyFine(z) * 64.0;
    return vec4(dzdx, dzdy, h, z - h);
}

// ── 트리플라나 텍스처 (급경사 바위 전용) ─────────────────────
vec4 GetTriplanarTextureAdvanced(uvec2 h, vec3 worldPos, vec3 normal, float scale)
{
    if (!IsValid(h)) return MISSING_TEX;
    sampler2D s = sampler2D(h);

    vec3 blend = abs(normal);
    blend = max(blend - 0.2, 0.0);
    blend /= (blend.x + blend.y + blend.z + 1e-5);

    vec4 cx = texture(s, worldPos.yz * scale);
    vec4 cy = texture(s, worldPos.xz * scale);
    vec4 cz = texture(s, worldPos.xy * scale);
    return cx * blend.x + cy * blend.y + cz * blend.z;
}

// ── 단층 시스템 ──────────────────────────────────────────────
vec3 ApplyFaultSystem(vec3 worldPos, out float faultZoneMask)
{
    uvec2 faultH = terrainHandles[H_FAULT];
    faultZoneMask = 0.0;
    if (!IsValid(faultH)) return worldPos;

    vec2  faultUV   = worldPos.xy * gFaultMapScale;
    vec4  faultSamp = texture(sampler2D(faultH), faultUV);
    float faultVal  = faultSamp.r * 2.0 - 1.0;

    faultZoneMask = 1.0 - smoothstep(0.0, gFaultZoneWidth, abs(faultVal));

    vec3 displaced = worldPos;
    displaced.z += faultVal * gFaultDisplacementScale;
    displaced.x += faultVal * gFaultDisplacementScale * 0.3;
    return displaced;
}

// ── 피처 텍스처 블렌딩 (도로) ────────────────────────────────
vec4 ApplyFeatureTexturing(vec3 worldPos, vec3 normal, uint bit,
                           uvec2 texHandle, float uvScale,
                           vec4 baseColor, float slopeFade)
{
    vec2 uv   = frag_in.uv;
    uint feat = SampleFeature(uv);
    if ((feat & bit) == 0u) return baseColor;

    if (!IsValid(texHandle)) return baseColor;

    vec2  topUV   = worldPos.xy * uvScale;
    vec4  texColor = texture(sampler2D(texHandle), topUV);
    return mix(baseColor, texColor, slopeFade);
}

// ── 강변/강내부 텍스처 ───────────────────────────────────────
vec4 ApplySimpleRiverEdgeTexturing(vec3 worldPos, vec3 normal, vec4 baseColor)
{
    uint feat = SampleFeature(frag_in.uv);
    if ((feat & WATER_BIT) == 0u) return baseColor;

    uvec2 riverH = terrainHandles[H_RIVER];
    if (!IsValid(riverH)) return baseColor;

    vec2 uv       = worldPos.xy * (gColorTexcoordScaling * 0.00001);
    vec4 riverCol = texture(sampler2D(riverH), uv);
    int  dist     = int((feat & WATER_DIST_MASK) >> 4u);
    float t       = clamp(float(dist) / float(gRiverEdgeDist), 0.0, 1.0);
    return mix(baseColor, riverCol, smoothstep(0.0, 1.0, t));
}

vec4 ApplyRiverEdgeTexturing(vec3 worldPos, vec3 normal, vec4 baseColor)
{
    uint feat = SampleFeature(frag_in.uv);
    if ((feat & WATER_BIT) == 0u) return baseColor;

    uvec2 riverH = terrainHandles[H_RIVER];
    if (!IsValid(riverH)) return baseColor;

    vec2 uv   = worldPos.xy * (gColorTexcoordScaling * 0.00001);
    vec4 edgeColor  = baseColor;
    vec4 riverColor = texture(sampler2D(riverH), uv);

    int  dist = int((feat & WATER_DIST_MASK) >> 4u);
    if (dist > gRiverEdgeDist)
        return riverColor;

    float t = clamp(float(dist) / float(gRiverEdgeDist), 0.0, 1.0);
    return mix(edgeColor, riverColor, smoothstep(0.0, 1.0, 1.0 - t));
}

// ── 지형 텍스처 블렌딩 메인 ──────────────────────────────────
vec4 BlendTerrainTexturesAdvanced(vec3 worldPos, vec3 normalWorld)
{
    float height        = worldPos.z;
    float worldTexScale = gColorTexcoordScaling * 0.00001;
    vec2  topDownUV     = worldPos.xy * worldTexScale;

    // 1. 높이 기반 기본 색상
    vec4 heightColor;
    if (height < gHeight0) {
        heightColor = SafeTexture(terrainHandles[H_GROUND0], topDownUV);
    } else if (height < gHeight1) {
        float f = (height - gHeight0) / (gHeight1 - gHeight0);
        heightColor = mix(SafeTexture(terrainHandles[H_GROUND0], topDownUV),
                          SafeTexture(terrainHandles[H_GROUND1], topDownUV), f);
    } else if (height < gHeight2) {
        float f = (height - gHeight1) / (gHeight2 - gHeight1);
        heightColor = mix(SafeTexture(terrainHandles[H_GROUND1], topDownUV),
                          SafeTexture(terrainHandles[H_GROUND2], topDownUV), f);
    } else if (height < gHeight3) {
        float f = (height - gHeight2) / (gHeight3 - gHeight2);
        heightColor = mix(SafeTexture(terrainHandles[H_GROUND2], topDownUV),
                          SafeTexture(terrainHandles[H_GROUND3], topDownUV), f);
    } else {
        float f = clamp((height - gHeight3) / (gHeight4 - gHeight3), 0.0, 1.0);
        heightColor = mix(SafeTexture(terrainHandles[H_GROUND3], topDownUV),
                          SafeTexture(terrainHandles[H_GROUND4], topDownUV), f);
    }

    // 2. 경사도 기반 바위 블렌딩
    float slope     = 1.0 - clamp(normalWorld.z, 0.0, 1.0);
    float slopeBlend = smoothstep(gSlopeBlendEdge0, gSlopeBlendEdge1, slope);
    vec4  rockColor = GetTriplanarTextureAdvanced(
        terrainHandles[H_ROCK], worldPos, normalWorld, worldTexScale);

    // 3. 단층 시스템
    float camDist      = length(camera.cameraPos.xyz - worldPos);
    float faultZoneMask;
    vec3  displacedPos = ApplyFaultSystem(worldPos, faultZoneMask);
    float distBlend    = 1.0 - smoothstep(200.0, 300.0, camDist);
    float strataInput  = (displacedPos.z + displacedPos.y * 0.2) * 10.0;
    float strata       = 0.9 + 0.1 * sin(strataInput) * distBlend
                       + sin(displacedPos.z * 2.0 + displacedPos.x * 0.5) * 0.05;
    vec3  strataColor  = mix(vec3(0.9, 0.8, 0.7), vec3(1.0), strata);
    strataColor = mix(strataColor, vec3(0.45, 0.4, 0.35),
                      faultZoneMask * gFaultZoneIntensity);
    rockColor.rgb *= strata * strataColor;

    // 4. 높이+바위 합성
    vec4 finalColor = mix(heightColor, rockColor, slopeBlend);

    // 5. 도로 블렌딩
    float slopeFade = smoothstep(0.766, 0.966, normalWorld.z);
    if (slopeFade > 0.0)
    {
        finalColor = ApplyFeatureTexturing(
            worldPos, normalWorld, ROAD_BIT, terrainHandles[H_ROAD],
            gColorTexcoordScaling * 0.0002, finalColor, slopeFade);
    }

    // 6. 강변/강내부 블렌딩
    vec4 riverFine   = ApplyRiverEdgeTexturing(worldPos, normalWorld, finalColor);
    vec4 riverCoarse = ApplySimpleRiverEdgeTexturing(worldPos, normalWorld, finalColor);
    finalColor = riverCoarse * (1.0 - distBlend) + riverFine * distBlend;

    // 7. 디테일 맵
    uvec2 detailH = terrainHandles[H_DETAIL];
    if (gIsDetailMap && IsValid(detailH))
        finalColor *= texture(sampler2D(detailH), topDownUV * 15.0);

    return finalColor;
}

// ── 디버그 알베도 ─────────────────────────────────────────────
vec3 DebugAlbedo(vec2 uv)
{
    if (uDebugMode == 2)
    {
        if (!IsValid(uNormalHandle)) return MISSING_TEX.rgb;
        return texture(sampler2D(uNormalHandle), uv).rgb;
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
        bool hasMap;
        uint feat = SampleFeatureDbg(uv, hasMap);
        if (!hasMap) return MISSING_TEX.rgb;

        if ((feat & WATER_BIT) != 0u)
        {
            float d = float((feat & WATER_DIST_MASK) >> 4u) / 15.0;
            return vec3(0.0, 0.3 + d * 0.5, 1.0);
        }
        if ((feat & ROAD_BIT) != 0u)
        {
            uint t = (feat & ROAD_TYPE_MASK) >> 1u;
            return t == 0u ? vec3(0.6, 0.4, 0.2)
                 : t == 1u ? vec3(0.8, 0.8, 0.8)
                 :           vec3(0.25, 0.25, 0.3);
        }
        return vec3(0.15, 0.25, 0.15);
    }

    // 기타 디버그 모드: 체커보드
    float cx = fract(uv.x * 8.0) > 0.5 ? 1.0 : 0.0;
    float cy = fract(uv.y * 8.0) > 0.5 ? 1.0 : 0.0;
    return vec3(abs(cx - cy));
}

// ============================================================
void main()
{
    vec2 uv       = frag_in.uv;
    vec3 worldPos = frag_in.fragPos.xyz;

    bool hasNormalMap;
    vec3 normalWorld = SampleNormal(uv, hasNormalMap);

    vec3 albedo;
    vec3 outNormal;

    if (uDebugMode == MODE_NORMAL)
    {
        albedo    = BlendTerrainTexturesAdvanced(worldPos, normalWorld).rgb;
        outNormal = normalWorld;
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
}
