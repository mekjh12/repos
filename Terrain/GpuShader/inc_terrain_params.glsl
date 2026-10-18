#ifndef INC_TERRAIN_PARAMS
#define INC_TERRAIN_PARAMS

// ── binding 3 : 지형 공통 파라미터 ───────────────────────────
layout(std140, binding = 3) uniform TerrainParamBlock
{
    float uHeight0;
    float uHeight1;
    float uHeight2;
    float uHeight3;
    float uHeight4;
    float uColorTexcoordScaling;
    float uSlopeBlendEdge0;
    float uSlopeBlendEdge1;
    float uFaultMapScale;
    float uFaultDisplacementScale;
    float uFaultZoneWidth;
    float uFaultZoneIntensity;
    float uWaterNormalStrength;
    int   uIsDetailMap;
    int   uDebugMode;
    int   uShowGridLines;
};

// ── 전역 상수 ─────────────────────────────────────────────────
const float DEPTH_SCALE             = 100000.0;
const float TRIPLANAR_FADE_DISTANCE = 2500.0;
const float SDF_RANGE               = 500.0;
const vec4  MISSING_TEX             = vec4(1.0, 0.0, 1.0, 1.0);
const int   MODE_LIT                = 6;
const int   MODE_NORMAL             = 7;

// ── 피처 색상 상수 ────────────────────────────────────────────
const vec3 WATERWAY_COLOR  = vec3(0.15, 0.35, 0.65);
const vec3 ROAD_HIGH_COLOR = vec3(0.3);
const vec3 ROAD_MID_COLOR  = vec3(0.5);
const vec3 ROAD_LOW_COLOR  = vec3(0.65, 0.62, 0.58);

#endif // INC_TERRAIN_PARAMS