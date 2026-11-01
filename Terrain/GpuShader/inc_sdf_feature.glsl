//? #version 450 core
#extension GL_ARB_bindless_texture : require

#ifndef INC_SDF_FEATURE_GLSL
#define INC_SDF_FEATURE_GLSL

#include "inc_terrain_params.glsl"
#include "inc_feature_masks.glsl"

// ── SDF 관련 uniform ──────────────────────────────────────────
uniform uvec2 uSdfHandle;

uniform float uSdfTexelM          = 10.12;  // SDF 텍셀 크기 (m)
uniform float uWaterwayHalfWidthM = 10.0;   // 수로 반폭 (m)
uniform float uMotorwayHalfWidthM =  20.0;   // 고속도로 반폭 (m)
uniform float uPrimaryHalfWidthM  =  10.3;   // 주요도로 반폭 (m)
uniform float uLowroadHalfWidthM  =  6.5;   // 소로 반폭 (m)

uniform float uRoadInkMin         =  1.0;   // 도로 최소 ink (1=항상 불투명, 0=면적보존)

uniform bool  uWaterwayFadeEnabled = false;
uniform float uWaterwayFadeStartM  = 32000.0;
uniform float uWaterwayFadeEndM    = 38000.0;
uniform bool  uMotorwayFadeEnabled = false;
uniform float uMotorwayFadeStartM  = 35000.0;
uniform float uMotorwayFadeEndM    = 38000.0;
uniform bool  uPrimaryFadeEnabled  = false;
uniform float uPrimaryFadeStartM   = 33000.0;
uniform float uPrimaryFadeEndM     = 39000.0;
uniform bool  uLowroadFadeEnabled  = false;
uniform float uLowroadFadeStartM   = 33000.0;
uniform float uLowroadFadeEndM     = 39000.0;

// ── 함수 ─────────────────────────────────────────────────────

vec2 ToSdfUV(vec2 uv) { return uv; }

// 거리 페이드 (시작=1, 종료=0)
float CalcDistFade(float camDist, bool enabled, float startM, float endM)
{
    if (!enabled) return 1.0;
    return 1.0 - smoothstep(startM, endM, camDist);
}

// d          : SDF 거리값 (m)
// halfWidthM : 선 반폭 (m)
// perpPixelM : 선에 수직인 방향의 픽셀 1개 크기 (m)
// inkMin     : 최소 ink (0=면적보존, 1=항상 불투명)
float LineMask(float d, float halfWidthM, float perpPixelM, float inkMin)
{
    float resLimit = 0.3 * uSdfTexelM;
    float drawHW   = max(halfWidthM, max(resLimit, 0.5 * perpPixelM));
    float ink      = clamp(halfWidthM / drawHW, inkMin, 1.0);
    float aa       = 0.5 * perpPixelM;
    return (1.0 - smoothstep(drawHW - aa, drawHW + aa, d)) * ink;
}

// ── SDF 디코딩 ───────────────────────────────────────────────
// 반환: 미터 단위 거리
//   r = 수계     signed SDF   (음수=수면 안쪽)
//   g = 고속도로 unsigned SDF
//   b = 주요도로 unsigned SDF
//   a = 소로     unsigned SDF
vec4 SdfDistances(vec2 uv)
{
    vec4 t = texture(sampler2D(uSdfHandle), ToSdfUV(uv));
    return vec4((t.r - 0.5) * 2.0 * SDF_RANGE,
                t.g * SDF_RANGE,
                t.b * SDF_RANGE,
                t.a * SDF_RANGE);
}

// ── SampleFeatureMasks (채널별 픽셀 크기 버전) ───────────────
//
// fwidth()는 프래그먼트 셰이더 전용이라 이 파일에서는 쓰지 않는다.
// frag에서 아래처럼 계산해 넘긴다:
//   vec4 sdfDist = SdfDistances(uv);
//   vec4 sdfPP   = clamp(fwidth(sdfDist), vec4(1e-3), vec4(pixelM));
//
// fwidth(d)는 "선에 수직인 방향으로 픽셀 1개가 덮는 미터 수"이므로
// 수평 시점에서도 도로 방향에 맞게 폭이 계산된다.
//
// dist : SdfDistances() 결과 (m)
// pp   : 채널별 선 수직 방향 픽셀 크기 (m)
FeatureMasks SampleFeatureMasks(vec4 dist, vec4 pp, float waterFade, float camDist)
{
    FeatureMasks m;

    m.water    = LineMask(dist.r, uWaterwayHalfWidthM, pp.r, 0.0) * waterFade
               * CalcDistFade(camDist, uWaterwayFadeEnabled, uWaterwayFadeStartM, uWaterwayFadeEndM);

    m.motorway = LineMask(dist.g, uMotorwayHalfWidthM, pp.g, uRoadInkMin)
               * CalcDistFade(camDist, uMotorwayFadeEnabled, uMotorwayFadeStartM, uMotorwayFadeEndM);

    m.road     = LineMask(dist.b, uPrimaryHalfWidthM,  pp.b, uRoadInkMin)
               * CalcDistFade(camDist, uPrimaryFadeEnabled,  uPrimaryFadeStartM,  uPrimaryFadeEndM);

    m.path     = LineMask(dist.a, uLowroadHalfWidthM,  pp.a, uRoadInkMin)
               * CalcDistFade(camDist, uLowroadFadeEnabled,  uLowroadFadeStartM,  uLowroadFadeEndM);

    m.riverBank = 0.0;

    return m;
}

// ── SampleFeatureMasks (기존 시그니처) ───────────────────────
// TES 등 fwidth를 쓸 수 없는 곳용. 모든 채널에 pixelM을 동일하게 적용한다.
FeatureMasks SampleFeatureMasks(vec2 uv, float pixelM, float waterFade, float camDist)
{
    return SampleFeatureMasks(SdfDistances(uv), vec4(pixelM), waterFade, camDist);
}

#endif // INC_SDF_FEATURE_GLSL