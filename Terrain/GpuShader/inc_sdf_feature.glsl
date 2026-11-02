//? #version 450 core
#extension GL_ARB_bindless_texture : require

#ifndef INC_SDF_FEATURE_GLSL
#define INC_SDF_FEATURE_GLSL

#include "inc_terrain_params.glsl"
#include "inc_feature_masks.glsl"
#include "inc_triplanar.glsl"       // IsValid()

// ── SDF 관련 uniform ──────────────────────────────────────────
// far  : 전역 SDF (8192², ±500m)
// near : 존이 속한 mid 타일 SDF (1024², ±160m) — 존마다 C#에서 교체
uniform uvec2 uSdfHandle;

uniform float uSdfTexelM          = 10.12;  // SDF 텍셀 크기 (m)
uniform float uWaterwayHalfWidthM = 10.0;   // 수로 반폭 (m)
uniform float uMotorwayHalfWidthM =  20.0;   // 고속도로 반폭 (m)
uniform float uPrimaryHalfWidthM  =  10.3;   // 주요도로 반폭 (m)
uniform float uLowroadHalfWidthM  =  6.5;   // 소로 반폭 (m)

uniform float uRoadInkMin         =  1.0;   // 도로 최소 ink (1=항상 불투명, 0=면적보존)


// ── 함수 ─────────────────────────────────────────────────────

vec2 ToSdfUV(vec2 uv) { return uv; }

// d          : SDF 거리값 (m)
// halfWidthM : 선 반폭 (m)
// perpPixelM : 선에 수직인 방향의 픽셀 1개 크기 (m)
// inkMin     : 최소 ink (0=면적보존, 1=항상 불투명)
// texelM     : SDF 텍셀 크기 (m) — 텍스처 해상도 한계 아래로 선이 얇아지지 않게 한다
float LineMask(float d, float halfWidthM, float perpPixelM, float inkMin, float texelM)
{
    float resLimit = 0.3 * texelM;
    float drawHW   = max(halfWidthM, max(resLimit, 0.5 * perpPixelM));
    float ink      = clamp(halfWidthM / drawHW, inkMin, 1.0);
    float aa       = 0.5 * perpPixelM;
    return (1.0 - smoothstep(drawHW - aa, drawHW + aa, d)) * ink;
}

// 기존 시그니처 — far 전용 텍셀 크기(uSdfTexelM) 사용
float LineMask(float d, float halfWidthM, float perpPixelM, float inkMin)
{
    return LineMask(d, halfWidthM, perpPixelM, inkMin, uSdfTexelM);
}

// ── SDF 디코딩 ───────────────────────────────────────────────
// 인코딩 (FarTerrainLoader / mid 타일 공통, RGBA8):
//   R = 수계     signed   byte = clamp(0.5 + d/(2·range), 0,1)·255   (음수=수면 안쪽)
//   G = 고속도로 unsigned byte = clamp(d/range, 0,1)·255
//   B = 주요도로 unsigned 동일
//   A = 소로     unsigned 동일
//
// handle : SDF 텍스처 핸들 (0이면 "피처 없음" = 전 채널 range 반환)
// uv     : SDF 텍스처 UV
// rangeM : 인코딩 최대 거리 (m)
// 반환   : 미터 단위 거리 (r=수계 signed, g/b/a=도로 unsigned)
vec4 SdfDecode(uvec2 handle, vec2 uv, float rangeM)
{
    if (!IsValid(handle)) return vec4(rangeM);

    vec4 t = texture(sampler2D(handle), uv);
    return vec4((t.r - 0.5) * 2.0 * rangeM,
                t.g * rangeM,
                t.b * rangeM,
                t.a * rangeM);
}

// 기존 시그니처 — far 전역 SDF (uSdfHandle, SDF_RANGE)
vec4 SdfDistances(vec2 uv)
{
    return SdfDecode(uSdfHandle, ToSdfUV(uv), SDF_RANGE);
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

    m.water    = LineMask(dist.r, uWaterwayHalfWidthM, pp.r, 0.0) * waterFade;
    m.motorway = LineMask(dist.g, uMotorwayHalfWidthM, pp.g, uRoadInkMin);
    m.road     = LineMask(dist.b, uPrimaryHalfWidthM,  pp.b, uRoadInkMin);
    m.path     = LineMask(dist.a, uLowroadHalfWidthM,  pp.a, uRoadInkMin);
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
