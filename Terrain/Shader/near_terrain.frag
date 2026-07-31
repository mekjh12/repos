#version 450 core

// G-Buffer MRT 출력
layout(location = 0) out vec4 gAlbedo;
layout(location = 1) out vec4 gPosition;
layout(location = 2) out vec4 gNormal;
layout(location = 3) out float gDepth;
layout(location = 4) out vec4 gStructure;

// UBO: 카메라
layout(std140, binding = 0) uniform CameraBlock { 
    mat4 view; mat4 proj; mat4 vp; vec4 cameraPos; 
} camera;

// 입력 (TES에서 전달)
in vec2 Tex3;
in vec4 fragPos;
in float viewDepth;
in vec3 viewPosOut;

// 텍스처들
uniform bool useHighRes;
uniform sampler2D heightTextureMap;
uniform sampler2D gNormalMap;
uniform usampler2D gFeatureMap;
uniform sampler2D gTextureHeight0;
uniform sampler2D gTextureHeight1;
uniform sampler2D gTextureHeight2;
uniform sampler2D gTextureHeight3;
uniform sampler2D gTextureHeight4;
uniform sampler2D gDetailMap;
uniform bool gIsDetailMap = true;

// 계곡 감지 파라미터
uniform float gValleyDetectionRadius = 5.0;  // 계곡 감지 반경 (텍셀 단위)
uniform float gValleyThreshold = 0.02;       // 계곡 판단 임계값
uniform bool gShowValleyDebug = true;        // 디버그 모드 ON/OFF

// 기존 파라미터들
uniform float gHeight0 = 100;
uniform float gHeight1 = 200;
uniform float gHeight2 = 500;
uniform float gHeight3 = 800;
uniform float gHeight4 = 1200;

// 지층맵 유니폼
uniform sampler2D gRockTexture;
uniform sampler2D gFaultMap;
uniform float gFaultMapScale = 0.0001f;
uniform float gFaultDisplacementScale = 80.0f;
uniform float gFaultZoneWidth = 0.05f;
uniform float gFaultZoneIntensity = 0.7f;

// 강유역 유니폼
uniform sampler2D gRiverMap;
uniform sampler2D gMossRockTexture;
uniform float gValleyBlendStart = 0.3;    // 블렌딩 시작 지점
uniform float gValleyBlendEnd = 0.7;      // 블렌딩 종료 지점 (완전히 계곡 텍스처)
uniform float gValleyTexScale = 2000.0f;  // 계곡 텍스처 스케일

// 도로 텍스처 유니폼
uniform sampler2D gRoadTexture;

uniform float gColorTexcoordScaling = 800.0f;
uniform mat3 normalMatrix;
uniform bool onFunc = true;
uniform float gTime;

uniform float gSlopeBlendEdge0 = 0.35;   // smoothstep 시작 (평지→바위 전환 시작)
uniform float gSlopeBlendEdge1 = 0.60;  // smoothstep 끝   (완전 바위 전환 완료)

//-----------------------------------------------------------------------------
// 함수 선언
//-----------------------------------------------------------------------------
vec4 BlendTerrainTexturesAdvanced(vec3 worldPos, vec3 normalWorld, float height, float dist);
vec4 ApplyFeatureTexturing(vec3 pos, vec3 normal, uint featureBit, sampler2D featureTex, float uvScale, vec4 baseColor);
vec3 ApplyFaultSystem(vec3 worldPos, out float faultZoneMask);
vec4 CalculateStructureOutput(float z);
vec4 GetTriplanarTextureAdvanced(sampler2D tex, vec3 worldPos, vec3 normal, float scale);

//-----------------------------------------------------------------------------
// 헬퍼 함수: 노이즈
//-----------------------------------------------------------------------------
float hash21(vec2 p)
{
    return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453123);
}

float noise2d(vec2 p)
{
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash21(i), hash21(i + vec2(1.0, 0.0)), f.x),
               mix(hash21(i + vec2(0.0, 1.0)), hash21(i + vec2(1.0, 1.0)), f.x), f.y);
}

//-----------------------------------------------------------------------------
// Feature 비트 체크 (gFeatureMap: bit0=강, bit1=도로)
//-----------------------------------------------------------------------------
bool HasFeature(vec2 uv, uint bit) {
    uint code = uint(texture(gFeatureMap, uv).r * 255.0 + 0.5);
    return (code & bit) != 0u;
}

const uint FEATURE_RIVER = 1u;
const uint FEATURE_ROAD  = 2u;
const uint FEATURE_RIVER_EDGE = 4u;

bool IsRoad(vec2 uv)  { return HasFeature(uv, FEATURE_ROAD); }
bool IsRiver(vec2 uv) { return HasFeature(uv, FEATURE_RIVER); }
bool IsRiverEdge(vec2 uv) { return !HasFeature(uv, FEATURE_RIVER_EDGE); }

//-----------------------------------------------------------------------------
// 메인 함수
//-----------------------------------------------------------------------------
void main()
{
    // 높이 샘플링
    float height = texture(heightTextureMap, Tex3).r;
    
    // 법선 로드
    vec3 normalTangent = texture(gNormalMap, Tex3).rgb * 2.0 - 1.0;
    //vec3 normalWorld = normalize(normalMatrix * normalTangent);
    vec3 normalWorld = normalize(texture(gNormalMap, Tex3).rgb * 2.0 - 1.0);

    // normalWorld = vec3(0, 0, 1);
    // gNormal에 raw RGB 그대로 출력

    // 카메라와의 거리
    float dist = length(fragPos.xyz - camera.cameraPos.xyz);
    
    // 기본 지형 텍스처 블렌딩
    vec4 texColor = BlendTerrainTexturesAdvanced(fragPos.xyz, normalWorld, height, dist);

    if (useHighRes) 
    {
        //texColor *= vec4(1, 1, 0, 1); // 고해상도 텍스처 샘플링 시 빨간색으로 강조 (디버그용)
    }

    // G-Buffer 출력
    gAlbedo   = vec4(texColor.rgb , 1.0);
    gPosition = vec4(fragPos.xyz, 1.0);
    gNormal   = vec4(normalWorld, 1.0);
    gDepth    = viewDepth / 100000.0;

    // Structure에 기록하기
    float z = viewPosOut.z;
    gStructure = CalculateStructureOutput(z);
}


//-----------------------------------------------------------------------------
// 지형 텍스처 블렌딩
//-----------------------------------------------------------------------------
vec4 BlendTerrainTexturesAdvanced(vec3 worldPos, vec3 normalWorld, float height, float dist)
{
    // 높이 기반 텍스처 좌표 계산
    float worldTexScale = gColorTexcoordScaling * 0.00001f; 
    vec2 topDownUV = worldPos.xy * worldTexScale; 

    vec4 heightColor;
    
    // 높이 기반 기본 색상
    if (height < gHeight0) {
        heightColor = texture(gTextureHeight0, topDownUV);
    } else if (height < gHeight1) {
        float Factor = (height - gHeight0) / (gHeight1 - gHeight0);
        heightColor = mix(texture(gTextureHeight0, topDownUV), texture(gTextureHeight1, topDownUV), Factor);
    } else if (height < gHeight2) {
        float Factor = (height - gHeight1) / (gHeight2 - gHeight1);
        heightColor = mix(texture(gTextureHeight1, topDownUV), texture(gTextureHeight2, topDownUV), Factor);
    } else if (height < gHeight3) {
        float Factor = (height - gHeight2) / (gHeight3 - gHeight2);
        heightColor = mix(texture(gTextureHeight2, topDownUV), texture(gTextureHeight3, topDownUV), Factor);
    } else { 
        float Factor = clamp((height - gHeight3) / (gHeight4 - gHeight3), 0.0, 1.0);
        heightColor = mix(texture(gTextureHeight3, topDownUV), texture(gTextureHeight4, topDownUV), Factor);
    }

    // 경사도 계산
    // normalWorld.z = cos(θ) 이므로, slope = 1.0 - cos(θ)
    //
    // 각도 →  slope 값 대응표
    // ──────────────────────────
    //   0°  → 0.000  (완전 평지)
    //  10°  → 0.015
    //  20°  → 0.060
    //  30°  → 0.134
    //  40°  → 0.234
    //  50°  → 0.357
    //  60°  → 0.500
    //  70°  → 0.658
    //  80°  → 0.826
    //  90°  → 1.000  (완전 수직 절벽)
    // ──────────────────────────
    float slope = 1.0 - clamp(normalWorld.z, 0.0, 1.0);

    // 고도 노이즈 변조 (slope 가중치 추가)
    float noiseScale  = 0.01;
    float noiseWeight = mix(60.0, 150.0, slope); // 경사가 급할수록 노이즈 변동폭 증가
    float noiseVal    = noise2d(fragPos.xy * noiseScale);

    // 경사도 기반 고도 오프셋: 경사가 급할수록 바위 텍스처를 끌어옴
    float slopeOffset    = slope * 250.0;
    float finalModHeight = height + (noiseVal - 0.5) * noiseWeight + slopeOffset;

    // slope:  0.0──────0.010──────────────0.06──────1.0
    // b:      0.0       0.0   t²(3-2t)    1.0       1.0
    //                    └── t=(slope-0.010)/0.05 ──┘
    float slopeBlend = smoothstep(gSlopeBlendEdge0, gSlopeBlendEdge1, slope);

    // 바위 텍스처
    vec4 rockColor = GetTriplanarTextureAdvanced(gRockTexture, worldPos, normalWorld, worldTexScale);
    
    // 단층 시스템
    float faultZoneMask;
    vec3 displacedPos    = ApplyFaultSystem(worldPos, faultZoneMask);
    float distBlendFactor = 1.0 - smoothstep(200, 300, dist);
    float strataInput    = (displacedPos.z + displacedPos.y * 0.2) * 10.0;
    float strataPattern  = 0.9 + 0.1 * sin(strataInput) * distBlendFactor;
    float variation      = sin(displacedPos.z * 2.0 + displacedPos.x * 0.5) * 0.05;
    strataPattern += variation;
    vec3 strataColor  = mix(vec3(0.9, 0.8, 0.7), vec3(1.0, 1.0, 1.0), strataPattern);
    vec3 brecciaColor = vec3(0.45, 0.4, 0.35);
    strataColor = mix(strataColor, brecciaColor, faultZoneMask * gFaultZoneIntensity);
    rockColor.rgb *= strataPattern;
    rockColor.rgb *= strataColor;
    
    // 최종 합성
    vec4 finalColor = mix(heightColor, rockColor, slopeBlend);

    // 1. 도로 텍스처 적용 (일반 지형과 블렌딩)
    finalColor = ApplyFeatureTexturing(
        worldPos, normalWorld, FEATURE_ROAD, gRoadTexture,
        gColorTexcoordScaling * 0.0002, finalColor);

    // 2. 강 테두리(풀) 텍스처 적용 (if문 제거!)
    // 이제 땅 픽셀뿐만 아니라 '자갈 픽셀'도 이 함수를 지나가며 주변 풀(EDGE)과 블렌딩을 계산합니다.
    finalColor = ApplyFeatureTexturing(
        worldPos, normalWorld, FEATURE_RIVER_EDGE, gRiverMap, 
        gColorTexcoordScaling * 0.0002, finalColor);

    // 3. 강 본류/자갈 적용 (FEATURE_RIVER)
    // 강 바닥 텍스처를 마지막에 얹어줌으로써 풀(EDGE) 영역과 완벽한 상호 블렌딩을 완성합니다.
    finalColor = ApplyFeatureTexturing(
        worldPos, normalWorld, FEATURE_RIVER, gTextureHeight1, // ※ 사용중인 자갈 텍스처 변수명
        gColorTexcoordScaling * 0.0002, finalColor);

    // 디테일 맵 적용 (최종 색상에 곱셈)
    if (gIsDetailMap) {
        vec4 detailMap = texture(gDetailMap, topDownUV * 15.0f);
        finalColor *= detailMap;
    }

    return finalColor;

}

//-----------------------------------------------------------------------------
// Feature(도로/강) 경계 블렌딩 공용 함수
//-----------------------------------------------------------------------------

// 인접 4방향(상하좌우) feature 비트마스크 + 개수
// bitmask: bit0=+X, bit1=-X, bit2=+Y, bit3=-Y
uint SampleAdjacentFeature(uint bit, vec2 texelSize, out int count) {
    const vec2 dirs4[4] = vec2[](vec2(1,0), vec2(-1,0), vec2(0,1), vec2(0,-1));
    uint mask = 0u;
    count = 0;
    for (int i = 0; i < 4; i++) {
        if (HasFeature(Tex3 + dirs4[i] * texelSize, bit)) {
            mask |= (1u << i);
            count++;
        }
    }
    return mask;
}

// 지정한 반경(radius) 내에서 가장 가까운 Feature까지의 거리(텍셀 단위)를 반환
float GetDistanceToFeature(vec2 uv, uint bit, vec2 texelSize, int radius) 
{
    // 이미 해당 Feature 위에 있다면 거리는 0
    if (HasFeature(uv, bit)) return 0.0;

    float minSqDist = float(radius * radius + 1);
    bool found = false;

    // -radius ~ +radius 탐색 (5x5~11x11 반경)
    for (int y = -radius; y <= radius; ++y) 
    {
        for (int x = -radius; x <= radius; ++x) 
        {
            if (x == 0 && y == 0) continue;

            vec2 offsetUV = uv + vec2(x, y) * texelSize;
            if (HasFeature(offsetUV, bit)) 
            {
                float sqDist = float(x * x + y * y);
                minSqDist = min(minSqDist, sqDist);
                found = true;
            }
        }
    }

    if (!found) return float(radius + 1);
    return sqrt(minSqDist); // 텍셀 단위의 실제 피타고라스 거리 반환
}

// 인접 feature 없을 때: 대각선 방향 블렌드 가중치 계산
float CalcDiagonalBlendFeature(uint bit, vec2 texelSize, float fx, float fy) {
    const vec2 diagDirs[4] = vec2[](vec2(1,1), vec2(-1,1), vec2(-1,-1), vec2(1,-1));
    for (int i = 0; i < 4; i++) {
        if (HasFeature(Tex3 + diagDirs[i] * texelSize, bit)) {
            if      (i == 0) return  fx + fy - 1.0;   // +X+Y
            else if (i == 1) return -fx + fy;          // -X+Y
            else if (i == 2) return -fx - fy + 1.0;   // -X-Y
            else             return  fx - fy;          // +X-Y
        }
    }
    return 0.0;
}

// 인접 feature 개수/방향에 따른 블렌드 가중치 계산
float CalcFeatureBlendWeight(uint mask, int count, float fx, float fy) {
    if (count >= 3) return 1.0;

    if (count == 1) {
        if      ((mask & 1u) != 0u) return fx;          // +X
        else if ((mask & 2u) != 0u) return 1.0 - fx;   // -X
        else if ((mask & 4u) != 0u) return fy;          // +Y
        else                        return 1.0 - fy;   // -Y
    }

    if (count == 2) {
        float ex = (mask & 1u) != 0u ?        fx : (1.0 - fx); // +X or -X
        float ey = (mask & 4u) != 0u ?        fy : (1.0 - fy); // +Y or -Y
        bool hasX = (mask & 3u) != 0u;
        bool hasY = (mask & 12u) != 0u;
        if (hasX && hasY) return min(ex + ey, 1.0);
    }

    return 0.0;
}

vec4 ApplyFeatureTexturing(vec3 pos, vec3 normal, uint featureBit, 
                           sampler2D featureTex, float uvScale, vec4 baseColor)
{
    // 트라이플래너로 featureColor 한 번만 계산
    vec4 featureColor = GetTriplanarTextureAdvanced(featureTex, pos, normal, uvScale);

    // 현재 픽셀이 feature면 즉시 반환
    if (HasFeature(Tex3, featureBit)) {
        return featureColor;
    }

    vec2 texelSize    = 1.0 / vec2(textureSize(gFeatureMap, 0));
    int  count;
    uint mask         = SampleAdjacentFeature(featureBit, texelSize, count);
    vec2  withinTexel = fract(Tex3 / texelSize);
    float fx          = withinTexel.x;
    float fy          = withinTexel.y;

    float blendWeight = (mask == 0u)
        ? CalcDiagonalBlendFeature(featureBit, texelSize, fx, fy)
        : CalcFeatureBlendWeight(mask, count, fx, fy);

    // blendWeight를 smoothstep으로 다듬어 경계를 한층 더 부드럽게 교차시킵니다.
    float smoothWeight = smoothstep(0.0, 1.0, blendWeight);

    return mix(baseColor, featureColor, smoothWeight);
}

//-----------------------------------------------------------------------------
// 단층 시스템
//-----------------------------------------------------------------------------
vec3 ApplyFaultSystem(vec3 worldPos, out float faultZoneMask)
{
    vec2 faultUV     = worldPos.xy * gFaultMapScale;
    vec3 faultData   = texture(gFaultMap, faultUV).rgb;
    float displacement = (faultData.r * 2.0 - 1.0) * gFaultDisplacementScale;
    float edgeDistance = faultData.g;
    faultZoneMask = 1.0 - smoothstep(0.0, gFaultZoneWidth, edgeDistance);
    vec3 displaced = worldPos;
    displaced.z += displacement;
    return displaced;
}


//-----------------------------------------------------------------------------
// Structure 버퍼 출력
//-----------------------------------------------------------------------------
vec4 CalculateStructureOutput(float z)
{
    uint zBits = floatBitsToUint(z);
    uint hBits = zBits & 0xFFFFE000u;
    float h = uintBitsToFloat(hBits);
    
    float dzdx = dFdxFine(z) * 64.0;
    float dzdy = dFdyFine(z) * 64.0;
    
    return vec4(dzdx, dzdy, h, z - h);
}


//-----------------------------------------------------------------------------
// 트라이플래너 매핑
//-----------------------------------------------------------------------------
vec4 GetTriplanarTextureAdvanced(sampler2D tex, vec3 worldPos, vec3 normal, float scale)
{
    float microScale = scale;
    float macroScale = scale * 0.1;
    
    vec3 blendWeights = pow(abs(normal), vec3(4.0));
    blendWeights /= (blendWeights.x + blendWeights.y + blendWeights.z);
    
    vec4 microX = texture(tex, worldPos.zy * microScale);
    vec4 microY = texture(tex, worldPos.xz * microScale);
    vec4 microZ = texture(tex, worldPos.xy * microScale);
    vec4 microColor = microX * blendWeights.x + microY * blendWeights.y + microZ * blendWeights.z;
    
    vec4 macroX = texture(tex, worldPos.zy * macroScale);
    vec4 macroY = texture(tex, worldPos.xz * macroScale);
    vec4 macroZ = texture(tex, worldPos.xy * macroScale);
    vec4 macroColor = macroX * blendWeights.x + macroY * blendWeights.y + macroZ * blendWeights.z;
    
    float dist = length(camera.cameraPos.xyz - worldPos);
    float fade = clamp(dist / 2500.0, 0.0, 1.0);
    return mix(microColor, macroColor, fade);
}


//=============================================================================
// ⬇ DEAD CODE (미사용 — 추후 활용 가능)
//=============================================================================

/*
//-----------------------------------------------------------------------------
// 구버전 노이즈 (hash21/noise2d로 대체됨)
//-----------------------------------------------------------------------------
float hash(vec2 p)
{
    return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
}

float noise(vec2 p)
{
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = hash(i);
    float b = hash(i + vec2(1.0, 0.0));
    float c = hash(i + vec2(0.0, 1.0));
    float d = hash(i + vec2(1.0, 1.0));
    return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
}


//-----------------------------------------------------------------------------
// 계곡 텍스처 적용 (미호출)
//-----------------------------------------------------------------------------
vec4 ApplyValleyTexturing(vec2 uv, vec3 normalWorld, vec3 riverMask, vec4 baseColor)
{
    float valleyFactor = smoothstep(gValleyBlendStart, gValleyBlendEnd, riverMask.r);
    
    if (valleyFactor < 0.001) {
        return baseColor;
    }
    
    vec4 mossRockColor = texture(gMossRockTexture, uv * gValleyTexScale);     
    mossRockColor *= texture(gDetailMap, uv * 10.0); 

    float slope = 1.0 - clamp(normalWorld.z, 0.0, 1.0);
    float slopeFactor = smoothstep(0.6, 0.3, slope);
    valleyFactor *= slopeFactor;
    
    return mix(baseColor, mossRockColor, valleyFactor);
}


//-----------------------------------------------------------------------------
// 강 부드러운 샘플링 (미호출)
//-----------------------------------------------------------------------------
vec4 SampleRiverSmooth(vec2 uv)
{
    vec2 texSize    = vec2(1024.0);
    vec2 texelCoord = uv * texSize - 0.5;
    vec2 f          = fract(texelCoord);
    f = f * f * (3.0 - 2.0 * f);
    vec2 snapped = (floor(texelCoord) + f + 0.5) / texSize;
    return texture(gRiverRoadMap, snapped);
}


//-----------------------------------------------------------------------------
// 계곡 감지 (미호출)
//-----------------------------------------------------------------------------
float DetectValleyCurvature(vec2 uv, float currentHeight)
{
    vec2 texelSize = 1.0 / textureSize(heightMapHighRes, 0);
    float h = texelSize.x * gValleyDetectionRadius;
    
    float h00 = texture(heightMapHighRes, uv + vec2(-h,  h)).r;
    float h01 = texture(heightMapHighRes, uv + vec2( 0,  h)).r;
    float h10 = texture(heightMapHighRes, uv + vec2(-h,  0)).r;
    float h11 = currentHeight;
    float h12 = texture(heightMapHighRes, uv + vec2( h,  0)).r;
    float h21 = texture(heightMapHighRes, uv + vec2( 0, -h)).r;
    
    float d2x = h10 - 2.0 * h11 + h12;
    float d2y = h01 - 2.0 * h11 + h21;
    float curvature = (d2x + d2y) * 0.5;
    
    return smoothstep(-gValleyThreshold, -gValleyThreshold * 2.0, curvature);
}
*/
