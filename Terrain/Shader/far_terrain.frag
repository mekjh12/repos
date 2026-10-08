#version 450 core
layout(location = 0) out vec4  gAlbedo;
layout(location = 1) out vec4  gPosition;
layout(location = 2) out vec4  gNormal;
layout(location = 3) out float gDepth;

layout(std140, binding = 0) uniform CameraBlock {
    mat4 view; mat4 proj; mat4 vp; mat4 invVp; vec4 cameraPos;
} camera;

// TES 에서 전달: vUv = (worldXY - FAR_WORLD_ORIGIN) / FAR_WORLD_SIZE
// → uv.x=0, uv.y=0 은 월드 남서(X최소, Y최소) 코너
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
uniform sampler2D gFaultTexture;
uniform bool      gHasFaultMap = false;

// ═══════════════════════════════════════════════════════════════
//  SDF 피처맵  RGBA8, GL_LINEAR, 비-sRGB
//
//  R = waterway 중심선 거리   byte = clamp(d / SDF_RANGE, 0,1) * 255
//  G = motorway 중심선 거리   (동일)
//  B = primary  중심선 거리   (동일)
//  A = water    부호 거리     byte = clamp(0.5 + d/(2*SDF_RANGE), 0,1) * 255
//                             128 = 경계, 0 = SDF_RANGE 안쪽, 255 = SDF_RANGE 바깥
//
//  SDF 빌더(sdf_builder.html)는 row 0 = 북쪽으로 저장한다.
//  TES mapUV는 y=0 이 남쪽이다 → SDF 샘플 시 Y 반전 필요.
// ═══════════════════════════════════════════════════════════════
uniform sampler2D uFeatureSDF;

const float SDF_RANGE = 160.0;   // m — sdf_builder 의 SDF범위와 반드시 동일

// SDF 텍셀 1개의 월드 크기(m).  9*9216 / 2048 ≈ 40.5
uniform float gSdfTexelM = 40.5;

// 실제 세계 반폭(m).  해상도 하한(텍셀*0.6 ≈ 24m)보다 작으면
// 하한 폭으로 그리되 진하기를 줄여 잉크 양을 보존한다 → 끊기지 않고 옅어짐.
uniform float gWaterwayHalfWidthM = 10.0;
uniform float gMotorwayHalfWidthM = 15.0;
uniform float gPrimaryHalfWidthM  = 10.0;
uniform float gWaterEdgeOffsetM   =  0.0;  // + 넓게, − 좁게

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

uniform float gTime = 0.0;                  // 애니메이션용 시간 (초)
uniform float gWaterNormalStrength = 0.04;  // 물결 진폭

// 피처색 ↔ 지형색 혼합  (0 = 피처색만, 1 = 지형색만)
uniform float gRoadTerrainBlend     = 0.3;
uniform float gWaterTerrainBlend    = 0.1;
uniform float gWaterwayTerrainBlend = 0.2;

uniform float uFarNormalStrength = 2.0;

const float TRIPLANAR_FADE_DISTANCE = 2500.0;
const float DEPTH_SCALE             = 100000.0;

const vec3 WATERWAY_COLOR  = vec3(0.15, 0.35, 0.65);
const vec3 WATER_COLOR     = vec3(0.20, 0.45, 0.75);
const vec3 ROAD_HIGH_COLOR = vec3(0.10);
const vec3 ROAD_MID_COLOR  = vec3(0.20);

// ═══════════════════════════════════════════════════════════════
//  SDF UV 변환
//  TES: uv.y=0 → 남쪽(Y 최소)
//  SDF: row0  → 북쪽(Y 최대)
//  → 1.0 - uv.y 로 Y 반전해야 같은 방향
// ═══════════════════════════════════════════════════════════════
vec2 ToSdfUV(vec2 uv)
{
    return vec2(uv.x, 1.0 - uv.y);
}

// ═══════════════════════════════════════════════════════════════
//  선 피처 마스크  — 커버리지 보존 AA
//
//  d         : 중심선까지 거리 (m)
//  halfWidthM: 실제 반폭 (m)
//  pixelM    : 화면 1픽셀이 덮는 월드 거리 (m)
//
//  drawHW = max(halfWidthM, 해상도 하한, 화면 0.5픽셀)
//  ink    = halfWidthM / drawHW  ← 넓힌 만큼 진하기 감소 (≤1)
//  → 선이 하한보다 가늘어도 구슬처럼 끊기지 않고 옅어지며 소멸
// ═══════════════════════════════════════════════════════════════
float LineMask(float d, float halfWidthM, float pixelM)
{
    float resLimit = 0.6 * gSdfTexelM;          // 데이터 해상도 하한 (≈ 24m)
    float drawHW   = max(halfWidthM, max(resLimit, 0.5 * pixelM));
    float ink      = clamp(halfWidthM / drawHW, 0.0, 1.0);
    float aa       = 0.5 * pixelM;
    return (1.0 - smoothstep(drawHW - aa, drawHW + aa, d)) * ink;
}

// 면 피처 마스크
float AreaMask(float d, float pixelM)
{
    float aa = 0.5 * pixelM;
    return 1.0 - smoothstep(-aa, aa, d);
}

// ═══════════════════════════════════════════════════════════════
//  SDF 샘플링 — 텍스처 페치 1회
//  waterFade : 경사 기반 수면 억제값 (0=완전억제, 1=그대로)
// ═══════════════════════════════════════════════════════════════
void SampleFeatureMasks(vec2 uv, float pixelM, float waterFade,
                        out float maskWaterway,
                        out float maskMotorway,
                        out float maskPrimary,
                        out float maskWater)
{
    // Y 반전 후 샘플 — 하드웨어 bilinear 가 거리값을 매끄럽게 보간
    vec4 t = texture(uFeatureSDF, ToSdfUV(uv));

    // 디코딩: byte → 거리(m)
    vec3  dLine  = t.rgb * SDF_RANGE;
    float dWater = (t.a - 0.5) * (2.0 * SDF_RANGE) - gWaterEdgeOffsetM;

    // 도로 마스크는 경사와 무관하게 유지, 수면/강만 fade 적용
    maskMotorway = LineMask(dLine.g, gMotorwayHalfWidthM, pixelM);
    maskPrimary  = LineMask(dLine.b, gPrimaryHalfWidthM,  pixelM);
    maskWaterway = LineMask(dLine.r, gWaterwayHalfWidthM, pixelM) * waterFade;
    maskWater    = AreaMask(dWater,  pixelM)                      * waterFade;
}

// ═══════════════════════════════════════════════════════════════
//  지형 함수
// ═══════════════════════════════════════════════════════════════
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

vec3 ApplyFaultSystem(vec3 p, out float faultZoneMask)
{
    faultZoneMask = 0.0;
    if (!gHasFaultMap) return p;

    vec3 fd = texture(gFaultTexture, p.xy * gFaultMapScale).rgb;
    faultZoneMask = 1.0 - smoothstep(0.0, gFaultZoneWidth, fd.g);
    p.z += (fd.r * 2.0 - 1.0) * gFaultDisplacementScale;
    return p;
}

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

// ═══════════════════════════════════════════════════════════════
//  지형 + 피처 합성
//  waterFade : 경사 기반 수면 억제값, SampleFeatureMasks 로 전달
// ═══════════════════════════════════════════════════════════════
vec4 BlendTerrainTextures(vec3 worldPos, vec3 normalWorld, vec2 mapUV, float pixelM, float waterFade)
{
    float worldTexScale = gColorTexcoordScaling * 0.00001;
    vec2  topDownUV     = worldPos.xy * worldTexScale;

    // ── 높이·경사 기반 지형색 ──
    vec4  heightColor = GroundColor(worldPos.z, topDownUV);
    float slope       = 1.0 - clamp(normalWorld.z, 0.0, 1.0);
    float slopeBlend  = smoothstep(gSlopeBlendEdge0, gSlopeBlendEdge1, slope);
    vec4  rockColor   = GetTriplanar(gRockTexture, worldPos, normalWorld, worldTexScale);

    // ── 단층·지층 ──
    float camDist = length(camera.cameraPos.xyz - worldPos);
    float faultZoneMask;
    vec3  displacedPos = ApplyFaultSystem(worldPos, faultZoneMask);

    float distBlendFactor = 1.0 - smoothstep(200.0, 300.0, camDist);
    float strataInput     = (displacedPos.z + displacedPos.y * 0.2) * 10.0;
    float strataPattern   = 0.9 + 0.1 * sin(strataInput) * distBlendFactor
                          + sin(displacedPos.z * 2.0 + displacedPos.x * 0.5) * 0.05;

    vec3 strataColor = mix(vec3(0.9, 0.8, 0.7), vec3(1.0), strataPattern);
    strataColor      = mix(strataColor, vec3(0.45, 0.4, 0.35),
                           faultZoneMask * gFaultZoneIntensity);
    rockColor.rgb   *= strataPattern * strataColor;

    // ── 경사 혼합 후 디테일맵 적용 ──
    vec4 finalColor = mix(heightColor, rockColor, slopeBlend);
    if (gIsDetailMap)
        finalColor *= texture(gDetailMap, topDownUV * 15.0);

    // ── SDF 피처 마스크 (waterFade 전달) ──
    float maskWaterway, maskMotorway, maskPrimary, maskWater;
    SampleFeatureMasks(mapUV, pixelM, waterFade,
                       maskWaterway, maskMotorway, maskPrimary, maskWater);

    // ── 피처색 (합성 전 지형색 기준으로 섞기) ──
    vec3 terrainColor    = finalColor.rgb;
    vec3 blendedPrimary  = mix(ROAD_MID_COLOR,  terrainColor, gRoadTerrainBlend);
    vec3 blendedMotorway = mix(ROAD_HIGH_COLOR, terrainColor, gRoadTerrainBlend);
    vec3 blendedWater    = mix(WATER_COLOR,     terrainColor, gWaterTerrainBlend);
    vec3 blendedWaterway = mix(WATERWAY_COLOR,  terrainColor, gWaterwayTerrainBlend);

    // ── 합성: 국도 → 고속도로 → 수면 → 강줄기 ──
    finalColor.rgb = mix(finalColor.rgb, blendedPrimary,  maskPrimary);
    finalColor.rgb = mix(finalColor.rgb, blendedMotorway, maskMotorway);
    finalColor.rgb = mix(finalColor.rgb, blendedWaterway, maskWaterway);
    finalColor.rgb = mix(finalColor.rgb, blendedWater,    maskWater);

    return finalColor;
}

// ═══════════════════════════════════════════════════════════════
//  물 노이즈 함수
// ═══════════════════════════════════════════════════════════════

// 간단한 2D 해시 (0~1)
float Hash21(vec2 p)
{
    p = fract(p * vec2(127.1, 311.7));
    p += dot(p, p + 19.19);
    return fract(p.x * p.y);
}

// 값 노이즈 (부드러운 해시)
float ValueNoise(vec2 p)
{
    vec2 i = floor(p);
    vec2 f = fract(p);
    vec2 u = f * f * (3.0 - 2.0 * f); // smoothstep

    return mix(mix(Hash21(i + vec2(0,0)), Hash21(i + vec2(1,0)), u.x),
               mix(Hash21(i + vec2(0,1)), Hash21(i + vec2(1,1)), u.x), u.y);
}

// ═══════════════════════════════════════════════════════════════
//  main
// ═══════════════════════════════════════════════════════════════
void main()
{
    float height   = texture(uHeightMap, vUv).r;
    vec3  worldPos = vec3(fragPos.xy, height);

    vec2  fw     = fwidth(fragPos.xy);
    float pixelM = max(0.5 * (fw.x + fw.y), 1e-3);

    // ── 노말 샘플링 (수면 UV 스크롤 전에 경사 계산이 필요하므로 먼저 샘플) ──
    vec3 rawNormal = texture(uNormalMap, vUv).rgb * 2.0 - 1.0;
    rawNormal.xy  *= uFarNormalStrength;
    vec3 normal    = normalize(rawNormal);

    // ── 경사 기반 수면 억제 (절벽/강변 솟은 지형 제외) ──
    // normal.z 가 작을수록(경사가 클수록) waterSlopeFade → 0
    float waterSlopeFade = 1.0 - smoothstep(0.1, 0.3, 1.0 - normal.z);

    // ── 수면/강 마스크 ──
    float _mWW, _mMW, _mPW, waterMask;
    SampleFeatureMasks(vUv, pixelM, waterSlopeFade, _mWW, _mMW, _mPW, waterMask);
    float combinedWaterMask = clamp(waterMask + _mWW, 0.0, 1.0);

    // ── 수면 영역 UV 스크롤 → 노말 재샘플 ──
    if (combinedWaterMask > 0.001)
    {
        vec2 waterScrollUV = vUv + vec2(gTime * 0.0015, gTime * 0.0008) * combinedWaterMask;
        vec2 normalUV      = mix(vUv, waterScrollUV, combinedWaterMask);

        rawNormal    = texture(uNormalMap, normalUV).rgb * 2.0 - 1.0;
        rawNormal.xy *= uFarNormalStrength;
        normal       = normalize(rawNormal);

        // ── 수면 노말 노이즈 (해시 기반 불규칙 물결) ──
        vec2  p  = worldPos.xy * 0.002 + gTime * 0.15;  // 주 방향
        vec2  p2 = worldPos.xy * 0.005 - gTime * 0.22;  // 반대 방향 잔물결

        float wave = (ValueNoise(p)  - 0.5) * 0.7
                   + (ValueNoise(p2) - 0.5) * 0.3;
        wave *= gWaterNormalStrength;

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
