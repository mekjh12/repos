//? #version 450 core
#extension GL_ARB_bindless_texture : require

#ifndef INC_GROUND_COLOR_GLSL
#define INC_GROUND_COLOR_GLSL

#include "inc_terrain_params.glsl"
#include "inc_noise.glsl"

uniform float uBandJitterAmp   = 200.0;    // [경계 흔들림 폭 m] 올리면 띠가 깨짐. 너무 크면 텍스처가 고도와 무관해 보임. 0 = 기존 동작
uniform float uBandNoiseScale  = 0.0045;  // [노이즈 주파수 1/m] 낮추면 굴곡이 커지고 느리게 바뀜. 높이면 잘게 빠르게 바뀜. 0.0045 ≈ 220m 파장
uniform float uBandFineRatio   = 0.3;     // [고주파 옥타브 비중 0~0.5] 올리면 경계 가장자리에 잔 프린지 추가
uniform float uBandDetailBlend = 0.7;     // [높이 블렌딩 비율] 0 = 순수 선형 mix, 1 = 완전 높이 블렌딩. 밝기 편향 심하면 낮춤
uniform float uBandSharpness   = 0.12;    // [전이 폭] 낮추면 경계 날카로움. 너무 낮으면 계단처럼 보일 수 있음
uniform float uBandHeightGain  = 1.0;     // [휘도→유사높이 대비] 낮추면 밝기 편향 감소. 어두운 텍스처가 밝은 쪽에 밀리면 0.5 이하로

const float BAND_JITTER_GUARD = 0.45;       // 인접 경계가 각각 최대 0.45 간격만큼 움직여도 합이 0.9 < 1.0 이라 역전이 없다

// 노이즈 2장만 뽑고 경계별로 다른 계수를 섞는다
// 경계마다 독립 샘플링하면 sin() 호출이 네 배가 된다
vec4 BandJitterCoeffs(vec2 worldXY)
{
    vec2  p  = worldXY * uBandNoiseScale;
    float nA = Fbm2Signed(p,                          uBandFineRatio);
    float nB = Fbm2Signed(p * 1.37 + vec2(91.3, 5.1), uBandFineRatio);

    return vec4(
        clamp( 1.00 * nA + 0.45 * nB, -0.5, 0.5),   // uHeight0
        clamp(-0.80 * nA + 0.60 * nB, -0.5, 0.5),   // uHeight1
        clamp( 0.60 * nA - 0.85 * nB, -0.5, 0.5),   // uHeight2
        clamp(-0.35 * nA + 1.00 * nB, -0.5, 0.5));  // uHeight3
}

// 간격이 좁은 구간에서는 진폭을 줄여 경계 역전을 막는다
float JitterEdge(float edge, float prevGap, float nextGap, float coeff)
{
    float amp = min(uBandJitterAmp,
                    BAND_JITTER_GUARD * max(min(prevGap, nextGap), 0.0));
    return edge + coeff * 2.0 * amp;
}

// 알베도 휘도를 유사 높이로 삼아 돌출된 디테일이 경계를 먼저 넘어오게 한다
// 한계 : 평균 휘도가 낮은 텍스처는 밝은 텍스처에 밀린다
vec4 HeightBlend(vec4 a, vec4 b, float t)
{
    vec4 linear = mix(a, b, t);
    if (uBandDetailBlend <= 0.0) return linear;

    const vec3 LUMA = vec3(0.299, 0.587, 0.114);
    float ha = 0.5 + (dot(a.rgb, LUMA) - 0.5) * uBandHeightGain;
    float hb = 0.5 + (dot(b.rgb, LUMA) - 0.5) * uBandHeightGain;

    float ma = ha + (1.0 - t);
    float mb = hb + t;

    float sharp = max(uBandSharpness, 1e-3);
    float peak  = max(ma, mb) - sharp;
    float wa    = max(ma - peak, 0.0);
    float wb    = max(mb - peak, 0.0);

    vec4 hgt = (a * wa + b * wb) / max(wa + wb, 1e-5);
    return mix(linear, hgt, clamp(uBandDetailBlend, 0.0, 1.0));
}

// 높이마다 텍스처가 바뀌는 네 경계의 높이 (흔들린 뒤). jitter = BandJitterCoeffs
vec4 GetBandEdges(vec4 jitter)
{
    if (uBandJitterAmp <= 0.0) return vec4(uHeight0, uHeight1, uHeight2, uHeight3);

    float g0 = uHeight1 - uHeight0;
    float g1 = uHeight2 - uHeight1;
    float g2 = uHeight3 - uHeight2;
    float g3 = uHeight4 - uHeight3;
    return vec4(JitterEdge(uHeight0, g0, g0, jitter.x),     // 최하단 — 위쪽 간격만 참조
                JitterEdge(uHeight1, g0, g1, jitter.y),
                JitterEdge(uHeight2, g1, g2, jitter.z),
                JitterEdge(uHeight3, g2, g3, jitter.w));
}

// 근거리 지형용. GroundColor 와 같은 색이고, 다른 점은 둘이다
//   흔들림을 꼭짓점에서 구해 받는다 : 굴곡이 40 m 넘게 넓어, 16 m 간격의 꼭짓점 사이를 이어도 모습이 같다. 화소마다 노이즈 4장을 뽑지 않는다
//   미분을 받는다 : 다른 것이 다 덮는 곳을 건너뛰는 분기 안에서 부를 수 있다
vec4 GroundColorAt(uvec2 handles[5], float h, vec2 uv, vec2 dx, vec2 dy, vec4 jitter)
{
    vec4 e = GetBandEdges(jitter);
    if (h < e.x)
        return textureGrad(sampler2D(handles[0]), uv, dx, dy);

    if (h < e.y)
        return HeightBlend(textureGrad(sampler2D(handles[0]), uv, dx, dy),
                           textureGrad(sampler2D(handles[1]), uv, dx, dy),
                           (h - e.x) / max(e.y - e.x, 1e-4));

    if (h < e.z)
        return HeightBlend(textureGrad(sampler2D(handles[1]), uv, dx, dy),
                           textureGrad(sampler2D(handles[2]), uv, dx, dy),
                           (h - e.y) / max(e.z - e.y, 1e-4));

    if (h < e.w)
        return HeightBlend(textureGrad(sampler2D(handles[2]), uv, dx, dy),
                           textureGrad(sampler2D(handles[3]), uv, dx, dy),
                           (h - e.z) / max(e.w - e.z, 1e-4));

    return HeightBlend(textureGrad(sampler2D(handles[3]), uv, dx, dy),
                       textureGrad(sampler2D(handles[4]), uv, dx, dy),
                       clamp((h - e.w) / max(uHeight4 - e.w, 1e-4), 0.0, 1.0));
}

// worldXY : 월드 XY 좌표 (m) — 경계 지터 노이즈 입력
// 노이즈 입력이 월드 XY라서 near/mid/far 가 같은 경계를 얻는다
vec4 GroundColor(uvec2 handles[5], float h, vec2 uv, vec2 worldXY)
{
    vec4  edges = GetBandEdges(uBandJitterAmp > 0.0 ? BandJitterCoeffs(worldXY) : vec4(0.0));
    float e0 = edges.x;
    float e1 = edges.y;
    float e2 = edges.z;
    float e3 = edges.w;
    float e4 = uHeight4;

    if (h < e0)
        return texture(sampler2D(handles[0]), uv);

    if (h < e1)
        return HeightBlend(texture(sampler2D(handles[0]), uv),
                           texture(sampler2D(handles[1]), uv),
                           (h - e0) / max(e1 - e0, 1e-4));

    if (h < e2)
        return HeightBlend(texture(sampler2D(handles[1]), uv),
                           texture(sampler2D(handles[2]), uv),
                           (h - e1) / max(e2 - e1, 1e-4));

    if (h < e3)
        return HeightBlend(texture(sampler2D(handles[2]), uv),
                           texture(sampler2D(handles[3]), uv),
                           (h - e2) / max(e3 - e2, 1e-4));

    return HeightBlend(texture(sampler2D(handles[3]), uv),
                       texture(sampler2D(handles[4]), uv),
                       clamp((h - e3) / max(e4 - e3, 1e-4), 0.0, 1.0));
}

#endif // INC_GROUND_COLOR_GLSL
