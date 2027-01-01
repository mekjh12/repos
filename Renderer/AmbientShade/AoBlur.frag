#version 430 core
// 구석의 그늘 3: 4x4 를 섞어 무늬를 지운다. 같은 평면의 이웃만 섞는다 (AmbientShade)
#include "./../../Shader/DeferredShader/inc_gbuffer.glsl"

layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
    vec4 cameraPos;
} camera;

uniform sampler2D uValue;               // AoTrace.frag 의 결과
uniform sampler2D gNormal;

out vec2 fragValue;                     // x = 열린 만큼, y = 깊이 (m)

const float PLANE_TOLERANCE = 0.05;     // 평면에서 짐작한 깊이와 다를 수 있는 비율
const float LEAF_RANGE      = 0.6;      // 식생은 이 안에 있는 면의 값을 받는다 (m)
const float LEAF_FAR        = 60.0;     // 이보다 먼 식생은 섞지 않는다 (m)

void main()
{
    ivec2 c    = ivec2(gl_FragCoord.xy);
    vec2  size = vec2(textureSize(uValue, 0));
    vec2  own  = texelFetch(uValue, c, 0).rg;
    float z    = abs(own.y);
    bool  isLeaf = own.y < 0.0;
    if (isLeaf && z > LEAF_FAR)
    {
        fragValue = vec2(1.0, z);
        return;
    }

    vec2  full = vec2(textureSize(gNormal, 0));
    vec3  N;
    int   model;
    float param;
    GBufUnpackNormal(texelFetch(gNormal, c * 2, 0), N, model, param);
    N = mat3(camera.view) * N;

    // 평면 위에서는 1/z 가 화면에서 곧게 바뀐다. 절반 해상도 픽셀 하나에 바뀌는 양을 구한다
    vec2  ndc = (vec2(c * 2) + 0.5) / full * 2.0 - 1.0;
    vec3  ray = vec3(ndc.x / camera.proj[0][0], ndc.y / camera.proj[1][1], 1.0);
    float q   = dot(N, ray);
    vec2  G   = vec2(0.0);
    if (abs(q) > 0.02) G = vec2(N.x / camera.proj[0][0], N.y / camera.proj[1][1]) * 4.0 / full / q / z;
    G = clamp(G * z, -0.2, 0.2) / z;

    float sum = 0.0, total = 0.0;
    for (int y = 0; y < 2; y++)
    for (int x = 0; x < 2; x++)
    {
        ivec2 i = ivec2(x * 2 - 1, y * 2 - 1);
        vec2  uv = vec2(c + i) / size;
        vec4  values = textureGather(uValue, uv, 0);
        vec4  depths = textureGather(uValue, uv, 1);      // 식생인 이웃은 음수라 무게가 0 이 된다
        vec4  ex = vec4(-1, 0, 0, -1) + float(i.x);
        vec4  ey = vec4(0, 0, -1, -1) + float(i.y);
        vec4  predicted = vec4(1.0 / z) + G.x * ex + G.y * ey;
        vec4  differ = isLeaf ? abs(depths - z) / LEAF_RANGE
                              : abs(depths * predicted - 1.0) / PLANE_TOLERANCE;
        vec4  weight = max(vec4(0.0), 1.0 - differ);
        sum   += dot(values, weight);
        total += dot(weight, vec4(1.0));
    }

    fragValue = vec2(total > 0.01 ? sum / total : (isLeaf ? 1.0 : own.x), z);
}
