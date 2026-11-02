#ifndef INC_TERRAIN_PARAMS
#define INC_TERRAIN_PARAMS

layout(std140, binding = 3) uniform TerrainParamBlock
{
    float uHeight0;                 // 텍스처 구간 경계 고도 0 (최저)
    float uHeight1;                 // 텍스처 구간 경계 고도 1
    float uHeight2;                 // 텍스처 구간 경계 고도 2
    float uHeight3;                 // 텍스처 구간 경계 고도 3
    float uHeight4;                 // 텍스처 구간 경계 고도 4 (최고)
    float uColorTexcoordScaling;    // 색상 텍스처 UV 스케일
    float uSlopeBlendEdge0;         // 경사 블렌딩 시작 각도(rad)
    float uSlopeBlendEdge1;         // 경사 블렌딩 종료 각도(rad)
    float uFaultMapScale;           // 단층 텍스처 UV 스케일
    float uFaultDisplacementScale;  // 단층 수직 변위 최대값(m)
    float uFaultZoneWidth;          // 단층 영향 구역 폭(m)
    float uFaultZoneIntensity;      // 단층 구역 효과 강도 승수
    float uWaterNormalStrength;     // 수면 법선 파형 진폭
    float uNearNormalStrength;      // near 타일 노멀맵 XY 강도
    float uMidNormalStrength;       // mid 노멀맵 XY 강도
    float uFarNormalStrength;       // far 노멀맵 XY 강도
    int   uIsDetailMap;             // 디테일 맵 활성 여부 (0/1)
    int   uDebugMode;               // 디버그 렌더 모드 (MODE_* 참조)
    int   uShowGridLines;           // 격자선 오버레이 표시 여부 (0/1)
    int   _pad;                     // std140 패딩 (80바이트 정렬)
};

// ── 전역 상수 ─────────────────────────────────────────────────
const float DEPTH_SCALE             = 100000.0;     // 깊이값 정규화 스케일
const float TRIPLANAR_FADE_DISTANCE = 2500.0;       // 트라이플래너 전환 시작 거리(m)
const float SDF_RANGE               = 500.0;        // SDF 텍스처 최대 표현 거리(m)
const vec4  MISSING_TEX             = vec4(1.0, 0.0, 1.0, 1.0); // 누락 텍스처 표시색 (마젠타)
const int   MODE_LIT                = 6;            // 디버그 : 라이팅 결과
const int   MODE_NORMAL             = 7;            // 디버그 : 노멀 벡터 시각화

const float REGION_SIZE        = 9216.0;                    // 리전 한 변의 크기(m)
const float FAR_WORLD_ORIGIN   = -4.0 * REGION_SIZE;        // 월드 원점 (리전 4 기준 좌하단)
const float FAR_WORLD_SIZE     =  9.0 * REGION_SIZE;        // 전체 월드 크기(m), 9×9 리전

// ── 피처 색상 상수 ────────────────────────────────────────────
const vec3 WATERWAY_COLOR  = vec3(0.15, 0.35, 0.65); // 수로 (파란계열)
const vec3 ROAD_HIGH_COLOR = vec3(0.3);               // 고속도로 (어두운 회색)
const vec3 ROAD_MID_COLOR  = vec3(0.5);               // 주요도로 (중간 회색)
//const vec3 ROAD_LOW_COLOR  = vec3(0.65, 0.62, 0.58); // 일반도로 (밝은 황토색)
const vec3 ROAD_LOW_COLOR  = vec3(1, 0, 0); // 일반도로 (밝은 황토색)

#endif // INC_TERRAIN_PARAMS