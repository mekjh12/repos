//? #version 450 core
#extension GL_ARB_bindless_texture : require

#ifndef INC_SDF_FEATURE_GLSL
#define INC_SDF_FEATURE_GLSL

#include "inc_terrain_params.glsl"
#include "inc_feature_masks.glsl"

// ── SDF 관련 uniform ──────────────────────────────────────────
uniform uvec2 uSdfHandle;

uniform float uSdfTexelM;          //= 20.25
uniform float uWaterwayHalfWidthM; //= 10.0
uniform float uMotorwayHalfWidthM; //=  3.0
uniform float uPrimaryHalfWidthM;  //=  2.0
uniform float uLowroadHalfWidthM;  //=  1.0

uniform bool  uWaterwayFadeEnabled; //= false
uniform float uWaterwayFadeStartM;  //=  2000.0
uniform float uWaterwayFadeEndM;    //=  8000.0
uniform bool  uMotorwayFadeEnabled; //= false
uniform float uMotorwayFadeStartM;  //=  5000.0
uniform float uMotorwayFadeEndM;    //=  8000.0
uniform bool  uPrimaryFadeEnabled;  //= true
uniform float uPrimaryFadeStartM;   //=  3000.0
uniform float uPrimaryFadeEndM;     //= 13000.0
uniform bool  uLowroadFadeEnabled;  //= true
uniform float uLowroadFadeStartM;   //=  3000.0
uniform float uLowroadFadeEndM;     //=  9000.0

// ── 함수 ─────────────────────────────────────────────────────

vec2 ToSdfUV(vec2 uv) { return uv; }

// 시작과 종료 거리를 페이드 거리를 반환한다.(시작거리=1, 종료거리=0)
float CalcDistFade(float camDist, bool enabled, float startM, float endM)
{
    if (!enabled) return 1.0;
    return 1.0 - smoothstep(startM, endM, camDist);
}

float LineMask(float d, float halfWidthM, float pixelM, float inkMin)
{
    float resLimit = 0.3 * uSdfTexelM;
    float drawHW   = max(halfWidthM, max(resLimit, 0.5 * pixelM));
    float ink      = clamp(halfWidthM / drawHW, inkMin, 1.0);
    float aa       = 0.5 * pixelM;
    return (1.0 - smoothstep(drawHW - aa, drawHW + aa, d)) * ink;
}

FeatureMasks SampleFeatureMasks(vec2 uv, float pixelM, float waterFade, float camDist)
{
    FeatureMasks m;

    vec4 t = texture(sampler2D(uSdfHandle), ToSdfUV(uv));

    // R : signed SDF → 미터 변환
    float signedDistR = (t.r - 0.5) * 2.0 * SDF_RANGE;

    // G·B·A : unsigned SDF → 미터 변환
    float distG = t.g * SDF_RANGE;
    float distB = t.b * SDF_RANGE;
    float distA = t.a * SDF_RANGE;

    m.water    = LineMask(signedDistR, uWaterwayHalfWidthM, pixelM, 0.0) * waterFade
               * CalcDistFade(camDist, uWaterwayFadeEnabled, uWaterwayFadeStartM, uWaterwayFadeEndM);

    m.motorway = LineMask(distG, uMotorwayHalfWidthM, pixelM, 1.0)
               * CalcDistFade(camDist, uMotorwayFadeEnabled, uMotorwayFadeStartM, uMotorwayFadeEndM);

    m.road     = LineMask(distB, uPrimaryHalfWidthM, pixelM, 1.0)
               * CalcDistFade(camDist, uPrimaryFadeEnabled, uPrimaryFadeStartM, uPrimaryFadeEndM);

    m.path     = LineMask(distA, uLowroadHalfWidthM, pixelM, 1.0)
               * CalcDistFade(camDist, uLowroadFadeEnabled, uLowroadFadeStartM, uLowroadFadeEndM);

    m.riverBank = 0.0; // far 셰이더에서 미사용

    return m;
}

#endif // INC_SDF_FEATURE_GLSL