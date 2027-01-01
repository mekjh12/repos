#version 430 core
// 구석의 그늘 2: 한 방향의 양쪽으로 지평선을 재어 하늘이 열린 만큼을 구한다 (GTAO, AmbientShade)
#include "./../../Shader/DeferredShader/inc_gbuffer.glsl"

layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
    vec4 cameraPos;
} camera;

uniform sampler2D gNormal;
uniform sampler2D uDepth;               // AoDepth.frag 의 결과
uniform float uRadius      = 2.5;       // 둘레를 보는 반지름 (m)
uniform float uMaxPixels   = 160.0;     // 화면 반지름의 한계 (절반 해상도 픽셀)

out vec2 fragValue;                     // x = 열린 만큼 (1 을 넘을 수 있다), y = 깊이 (m, 식생은 음수)

const float PI          = 3.14159265;
const float FAR_DEPTH   = 80.0;         // 이보다 먼 곳은 구하지 않는다 (m)
const float DEPTH_LIMIT = 60000.0;      // RG16F 에 담을 수 있는 깊이의 끝
const int   STEPS       = 4;            // 한쪽의 걸음 수

vec3 ViewPosition(vec2 ndc, float z)
{
    return vec3(ndc.x / camera.proj[0][0], ndc.y / camera.proj[1][1], 1.0) * z;
}

// acos 의 어림
float FastAcos(float x)
{
    float r = -0.156583 * abs(x) + PI * 0.5;
    r *= sqrt(1.0 - abs(x));
    return x >= 0.0 ? r : PI - r;
}

void main()
{
    ivec2 c    = ivec2(gl_FragCoord.xy);
    ivec2 size = textureSize(uDepth, 0);
    float z0   = texelFetch(uDepth, c, 0).r;
    float z    = abs(z0);
    if (z > FAR_DEPTH || z0 < 0.0)
    {
        fragValue = vec2(1.0, clamp(z0, -DEPTH_LIMIT, DEPTH_LIMIT));
        return;
    }

    vec2  full = vec2(textureSize(gNormal, 0));
    vec3  N;
    int   model;
    float param;
    GBufUnpackNormal(texelFetch(gNormal, c * 2, 0), N, model, param);
    N = normalize(mat3(camera.view) * N);

    vec3  P      = ViewPosition((vec2(c * 2) + 0.5) / full * 2.0 - 1.0, z);
    vec3  V      = normalize(-P);
    float pixels = min(uRadius * abs(camera.proj[1][1]) / z * float(size.y) * 0.5, uMaxPixels);
    if (pixels < 1.5)
    {
        fragValue = vec2(1.0, z);
        return;
    }

    // 방향과 걸음의 시작을 4x4 픽셀마다 다르게 한다. 섞는 패스가 4x4 를 모아 무늬를 지운다
    float turn  = float(((c.x + c.y) & 3) * 4 + (c.x & 3)) / 16.0;
    float shift = float((c.y - c.x) & 3) * 0.25 + 0.125;
    vec2  dir   = vec2(cos(turn * PI), sin(turn * PI));

    // 방향과 눈이 이루는 평면에 법선을 눕힌다
    vec3  D     = vec3(dir, 0.0);
    vec3  along = D - dot(D, V) * V;
    vec3  axis  = normalize(cross(D, V));
    vec3  flatN = N - axis * dot(N, axis);
    float len   = length(flatN);
    float cosN  = clamp(dot(flatN, V) / max(len, 1e-5), -1.0, 1.0);
    float n     = sign(dot(along, flatN)) * FastAcos(cosN);

    float low0 = cos(n + PI * 0.5), low1 = cos(n - PI * 0.5);
    float h0 = low0, h1 = low1;

    for (int t = 0; t < STEPS; t++)
    {
        float u = (float(t) + shift) / float(STEPS);
        vec2  offset = dir * max(u * u * pixels, float(t) + 1.0);
        for (int side = 0; side < 2; side++)
        {
            ivec2 e = c + ivec2(round(side == 0 ? offset : -offset));
            if (any(lessThan(e, ivec2(0))) || any(greaterThanEqual(e, size))) continue;

            float sampleDepth = texelFetch(uDepth, e, 0).r;
            if (sampleDepth < 0.0) continue;        // 풀과 나뭇잎은 남을 가리지 않는다

            vec3  Q      = ViewPosition((vec2(e * 2) + 0.5) / full * 2.0 - 1.0, sampleDepth) - P;
            float dist   = length(Q);
            float cosine = dot(Q / dist, V);
            float weight = clamp(1.0 - (dist / uRadius) * (dist / uRadius), 0.0, 1.0);
            if (side == 0) h0 = max(h0, mix(low0, cosine, weight));
            else           h1 = max(h1, mix(low1, cosine, weight));
        }
    }

    float H0 = -FastAcos(h1), H1 = FastAcos(h0);
    float value = len * ((cosN + 2.0 * H0 * sin(n) - cos(2.0 * H0 - n))
                       + (cosN + 2.0 * H1 * sin(n) - cos(2.0 * H1 - n))) * 0.25;
    fragValue = vec2(value, z);     // 0 ~ 1 로 자르지 않는다. 자르면 섞은 뒤 열린 땅이 어두워진다
}
