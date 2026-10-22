#ifndef INC_SDF_FEATURE_GLSL
#define INC_SDF_FEATURE_GLSL

#include "inc_terrain_params.glsl"

// ============================================================
// SDF 기반 지형 피처(수로·도로) 마스크 생성
// 텍스처 채널 구성:
//   R : 수로 (signed SDF, 0.5 기준)
//   G : 고속도로, B : 주요도로, A : 일반도로 (unsigned SDF)
// ============================================================

// ── SDF 관련 uniform ──────────────────────────────────────────
uniform uvec2 uSdfHandle;

uniform float uSdfTexelM;          //= 20.25; // SDF 텍셀 1픽셀이 나타내는 실제 거리(m)
uniform float uWaterwayHalfWidthM; //= 10.0;  // 수로 반폭(m)
uniform float uMotorwayHalfWidthM; //=  3.0;  // 고속도로 반폭(m)
uniform float uPrimaryHalfWidthM;  //=  2.0;  // 주요도로 반폭(m)
uniform float uLowroadHalfWidthM;  //=  1.0;  // 일반도로 반폭(m)

// 카메라 거리에 따른 페이드 아웃 (startM~endM 구간에서 1→0)
uniform bool  uWaterwayFadeEnabled; //= false;
uniform float uWaterwayFadeStartM;  //=  2000.0;
uniform float uWaterwayFadeEndM;    //=  8000.0;
uniform bool  uMotorwayFadeEnabled; //= false;
uniform float uMotorwayFadeStartM;  //=  5000.0;
uniform float uMotorwayFadeEndM;    //=  8000.0;
uniform bool  uPrimaryFadeEnabled;  //= true;
uniform float uPrimaryFadeStartM;   //=  3000.0;
uniform float uPrimaryFadeEndM;     //= 13000.0;
uniform bool  uLowroadFadeEnabled;  //= true;
uniform float uLowroadFadeStartM;   //=  3000.0;
uniform float uLowroadFadeEndM;     //=  9000.0;

// ── 함수 ─────────────────────────────────────────────────────

// SDF 텍스처 UV 변환 (현재는 패스스루, 향후 오프셋·스케일 확장용)
vec2 ToSdfUV(vec2 uv)
{
    return vec2(uv.x, uv.y);
}

// 거리 페이드 가중치 반환 (비활성 시 1.0, startM~endM 구간에서 1→0)
float CalcDistFade(float camDist, bool enabled, float startM, float endM)
{
    if (!enabled) return 1.0;
    return 1.0 - smoothstep(startM, endM, camDist);
}

// SDF 거리 d를 선분 마스크(0~1)로 변환
// - 해상도 한계(resLimit) 이하 선폭은 clamp 후 ink로 농도 보정
// - aa : 픽셀 1개 너비 앤티앨리어싱
float LineMask(float d, float halfWidthM, float pixelM, float inkMin)
{
    float resLimit = 0.3 * uSdfTexelM;                      // SDF 해상도 최소 표현 한계
    float drawHW   = max(halfWidthM, max(resLimit, 0.5 * pixelM)); // 실제 렌더 반폭
    float ink      = clamp(halfWidthM / drawHW, inkMin, 1.0);      // 폭 축소 시 농도 보정
    float aa       = 0.5 * pixelM;                          // 엣지 소프트닝 범위
    return (1.0 - smoothstep(drawHW - aa, drawHW + aa, d)) * ink;
}

// 피처 SDF 텍스처를 샘플링해 4종 마스크를 out 반환
// pixelM    : 화면 1픽셀 = 몇 미터 (AA 계산용)
// waterFade : 수위 등 외부 페이드 인자 (수로 전용 추가 승수)
void SampleFeatureMasks(vec2 uv, float pixelM, float waterFade, float camDist,
                        out float maskWaterway,
                        out float maskMotorway,
                        out float maskPrimary,
                        out float maskLowroad)
{
    vec4 t = texture(sampler2D(uSdfHandle), ToSdfUV(uv));

    // R : signed SDF  [0,1] → [-SDF_RANGE, +SDF_RANGE]  (0.5=경계, 음수=내부, 양수=외부)
    float signedDistR = (t.r - 0.5) * 2.0 * SDF_RANGE;

    // G·B·A : unsigned SDF  [0,1] → [0, SDF_RANGE]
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

#endif // INC_SDF_FEATURE_GLSL