#version 430 core
// ══════════════════════════════════════════════════════════════
//  FogBlend.frag — 안개를 화면에 덮는다
//
//  1/4 해상도로 구한 남는 빛(FogTrace.frag)을 깊이가 비슷한 이웃끼리만 섞어 키운다. 그래서 지붕과 나무의 가장자리가 번지지 않는다
//  색은 FogColor.frag 가 1/8 해상도로 구해 둔 것을 읽는다
// ══════════════════════════════════════════════════════════════

uniform sampler2D gDepth;                   // G-버퍼의 선형 깊이
uniform sampler2D uFogTrace;                // FogTrace.frag 의 결과
uniform sampler2D uFogColor;                // FogColor.frag 의 결과 (선형으로 읽는다)

out vec4 fragColor;

const int TRACE_SCALE = 4;                  // 남는 빛의 그림이 화면보다 작은 비율. FogRenderer.TRACE_SCALE 과 같아야 한다
const int COLOR_SCALE = 8;                  // 색의 그림이 화면보다 작은 비율. FogRenderer.COLOR_SCALE 과 같아야 한다

/// 깊이가 비슷한 이웃 넷을 섞은, 남는 빛의 비율. depth = 이 픽셀의 선형 깊이
float GetLeft(ivec2 pixel, float depth)
{
    ivec2 base  = pixel / TRACE_SCALE;
    vec2  part  = vec2(pixel - base * TRACE_SCALE) / float(TRACE_SCALE);

    // 이웃 넷을 한 번에 읽는다. 차례는 왼쪽 위, 오른쪽 위, 오른쪽 아래, 왼쪽 아래이다
    vec2 middle = vec2(base + 1) / vec2(textureSize(uFogTrace, 0));
    vec4 lefts  = textureGather(uFogTrace, middle, 0);
    vec4 depths = textureGather(uFogTrace, middle, 1);
    vec4 near   = vec4(1.0 - part.x, part.x, part.x, 1.0 - part.x) * vec4(part.y, part.y, 1.0 - part.y, 1.0 - part.y);
    vec4 weight = (near + 0.001) / (0.02 + abs(depths - depth) / max(depth, 1e-7));
    return dot(lefts, weight) / dot(weight, vec4(1.0));
}

void main()
{
    ivec2 pixel = ivec2(gl_FragCoord.xy);
    float depth = texelFetch(gDepth, pixel, 0).r;
    float left  = GetLeft(pixel, depth);
    if (left > 0.998) discard;

    vec3 color = textureLod(uFogColor, gl_FragCoord.xy / vec2(textureSize(uFogColor, 0) * COLOR_SCALE), 0.0).rgb;

    // 색이 아주 천천히 바뀌므로 띠가 보이지 않게 한 단계의 반만큼 흩는다
    float dither = fract(52.9829189 * fract(dot(gl_FragCoord.xy, vec2(0.06711056, 0.00583715)))) - 0.5;
    fragColor = vec4(color + dither / 255.0, 1.0 - left);
}
