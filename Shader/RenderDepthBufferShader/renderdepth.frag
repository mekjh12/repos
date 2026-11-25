#version 420

// ============================================================================
// G-buffer 선형 깊이(RT2, R32F) 히트맵 시각화
// ============================================================================
// 저장 형식: viewZ / GBUF_DEPTH_SCALE (inc_gbuffer.glsl), 시선 방향 거리
// 클리어 값 1.0 = 아무것도 안 그려진 픽셀(하늘)
//
// 색상 구간
//   0 ~ 100m      파랑 -> 청록
//   100 ~ 500m    청록 -> 초록
//   500 ~ 1000m   초록 -> 노랑
//   1000m 이상    노랑 -> 빨강
//   하늘          어두운 회색
// ============================================================================

#include "./../DeferredShader/inc_gbuffer.glsl"

uniform sampler2D DepthTexture;

in vec2 TexCoord;
out vec4 fragColor;

vec3 DepthToColor(float depthMeters)
{
    if (depthMeters < 100.0)
    {
        float t = depthMeters / 100.0;
        return vec3(0.0, t, 1.0);
    }
    if (depthMeters < 500.0)
    {
        float t = (depthMeters - 100.0) / 400.0;
        return vec3(0.0, 1.0, 1.0 - t);
    }
    if (depthMeters < 1000.0)
    {
        float t = (depthMeters - 500.0) / 500.0;
        return vec3(t, 1.0, 0.0);
    }
    float t = clamp((depthMeters - 1000.0) / 99000.0, 0.0, 1.0);
    return vec3(1.0, 1.0 - t, 0.0);
}

void main(void)
{
    float depth = texture(DepthTexture, TexCoord).r;

    // 하늘(클리어 값 1.0)은 빨강과 구분되도록 회색 처리
    if (depth > 0.9999)
    {
        fragColor = vec4(0.12, 0.12, 0.12, 1.0);
        return;
    }

    fragColor = vec4(DepthToColor(GBufDecodeDepth(clamp(depth, 0.0, 1.0))), 1.0);
}