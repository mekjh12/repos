// terrain_params.glsl

// ── binding 3 : 지형 공통 파라미터 ──────────────────────────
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

const float DEPTH_SCALE             = 100000.0;
const float TRIPLANAR_FADE_DISTANCE = 2500.0;
const vec4  MISSING_TEX             = vec4(1.0, 0.0, 1.0, 1.0);
const int   MODE_LIT                = 6;
const int   MODE_NORMAL             = 7;