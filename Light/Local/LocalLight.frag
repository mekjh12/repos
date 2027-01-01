#version 430 core
// 광원 하나가 이 픽셀에 주는 빛 (선형 HDR, 알베도를 곱하기 전). 섞기(ONE, ONE)로 더한다
#include "./../../Shader/DeferredShader/inc_gbuffer.glsl"
#include "inc_local_light.glsl"

layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
    vec4 cameraPos;
} camera;

uniform sampler2D gNormal;
uniform sampler2D gDepth;
uniform sampler2DArrayShadow uPointShadow;     // 점광원: 자리마다 6장
uniform sampler2DArrayShadow uSpotShadow;      // 스폿광: 자리마다 1장

flat in int vLight;
out vec3 fragLight;

const float SOFTEN = 0.25;      // 광원 바로 앞에서 끝없이 밝아지지 않게 거리의 제곱에 더한다 (m2)

const float SHADOW_NEAR = 0.1;      // LocalShadowMaps.NEAR
const float BORDER      = 4.0;      // LocalShadowMaps.BORDER
const float MAX_SPOT_TAN = 4.0;     // LocalShadowMaps.MAX_SPOT_TAN

// 점광원의 면을 고른다. LocalShadowMaps.FACES 와 같다
int FaceBasis(vec3 v, out vec3 forward, out vec3 right, out vec3 up)
{
    vec3 a = abs(v);
    up = vec3(0.0, 0.0, 1.0);
    if (a.x >= a.y && a.x >= a.z)
    {
        forward = vec3(sign(v.x), 0.0, 0.0);
        right   = vec3(0.0, -sign(v.x), 0.0);
        return v.x >= 0.0 ? 0 : 1;
    }
    if (a.y >= a.z)
    {
        forward = vec3(0.0, sign(v.y), 0.0);
        right   = vec3(sign(v.y), 0.0, 0.0);
        return v.y >= 0.0 ? 2 : 3;
    }
    forward = vec3(0.0, 0.0, sign(v.z));
    right   = vec3(1.0, 0.0, 0.0);
    up      = vec3(0.0, sign(v.z), 0.0);
    return v.z >= 0.0 ? 4 : 5;
}

// 네 모서리와 가운데의 다섯 번. 하드웨어 비교 샘플링이 텍셀 사이를 잇는다
float Filter(sampler2DArrayShadow map, vec2 uv, float layer, float depth)
{
    vec2 step = 0.75 / vec2(textureSize(map, 0).xy);
    float lit = texture(map, vec4(uv, layer, depth));
    lit += texture(map, vec4(uv + vec2( step.x,  step.y), layer, depth));
    lit += texture(map, vec4(uv + vec2(-step.x,  step.y), layer, depth));
    lit += texture(map, vec4(uv + vec2( step.x, -step.y), layer, depth));
    lit += texture(map, vec4(uv + vec2(-step.x, -step.y), layer, depth));
    return lit * 0.2;
}

// 빛이 닿는 정도 (0 = 그림자). position 은 카메라 상대 위치
float ShadowFactor(LocalLight light, vec3 position, vec3 normal, bool isFoliage)
{
    bool  isSpot = light.colorCone.a > -1.5;
    float size   = float(isSpot ? textureSize(uSpotShadow, 0).x : textureSize(uPointShadow, 0).x);
    vec3  v      = position - light.shadow.xyz;

    vec3  forward, right, up;
    float scale = (size - BORDER) / size;
    float layer = light.shadow.w;
    if (isSpot)
    {
        forward = light.axisCone.xyz;
        vec3 reference = abs(forward.z) > 0.99 ? vec3(1.0, 0.0, 0.0) : vec3(0.0, 0.0, 1.0);
        right = normalize(cross(reference, forward));
        up    = cross(forward, right);
        float cosine = max(light.colorCone.a, 1e-3);
        scale /= min(sqrt(max(1.0 - cosine * cosine, 0.0)) / cosine, MAX_SPOT_TAN);
    }

    // 자기 그림자를 피한다: 법선 쪽으로 텍셀 크기만큼 옮겨서 잰다. 식생은 법선을 믿을 수 없어 깊이만 넉넉히 민다
    float distanceAhead = isSpot ? max(dot(forward, v), SHADOW_NEAR) : max(max(abs(v.x), abs(v.y)), abs(v.z));
    float texel = 2.0 * distanceAhead / (scale * size);
    if (!isFoliage) v += normal * (texel * 1.5);

    if (!isSpot) layer = light.shadow.w * 6.0 + float(FaceBasis(v, forward, right, up));

    float m = dot(forward, v);
    if (m <= SHADOW_NEAR) return 1.0;

    vec2 uv = vec2(dot(right, v), dot(up, v)) * scale / m * 0.5 + 0.5;
    if (isSpot && (any(lessThan(uv, vec2(0.0))) || any(greaterThan(uv, vec2(1.0))))) return 1.0;

    float far    = light.positionRadius.w;
    float biased = max(m - texel * (isFoliage ? 3.0 : 1.0), SHADOW_NEAR);
    float depth  = far / (far - SHADOW_NEAR) * (1.0 - SHADOW_NEAR / biased);

    return isSpot ? Filter(uSpotShadow, uv, layer, depth) : Filter(uPointShadow, uv, layer, depth);
}

void main()
{
    LocalLight light = uLights[vLight];
    ivec2 pixel = ivec2(gl_FragCoord.xy);

    float viewZ = GBufDecodeDepth(texelFetch(gDepth, pixel, 0).r);
    if (viewZ < light.depth.x || viewZ > light.depth.y) discard;     // 하늘도 여기서 걸러진다

    // 카메라 상대 위치를 복원한다
    vec2 ndc  = (vec2(pixel) + 0.5) / vec2(textureSize(gDepth, 0)) * 2.0 - 1.0;
    vec3 seen = vec3(ndc.x / camera.proj[0][0], ndc.y / camera.proj[1][1], 1.0) * viewZ;
    vec3 position = transpose(mat3(camera.view)) * seen;

    vec3  toLight  = light.positionRadius.xyz - position;
    float squared  = dot(toLight, toLight);
    float radius   = light.positionRadius.w;
    if (squared >= radius * radius) discard;

    vec3  normal;
    int   model;
    float param;
    GBufUnpackNormal(texelFetch(gNormal, pixel, 0), normal, model, param);

    vec3  direction = toLight * inversesqrt(max(squared, 1e-6));
    float nDotL     = dot(normal, direction);
    // 식생은 법선을 믿을 수 없어 하프 램버트로 한다 (디퍼드의 햇빛과 같다)
    float diffuse = model == GM_FOLIAGE ? (nDotL * 0.5 + 0.5) * (nDotL * 0.5 + 0.5) : max(nDotL, 0.0);
    if (diffuse <= 0.0) discard;

    // 역제곱에 반지름에서 0 이 되는 창을 곱한다
    float ratio  = squared / (radius * radius);
    float window = 1.0 - ratio * ratio;
    float falloff = window * window / (squared + SOFTEN);

    if (light.colorCone.a > -1.5)
        falloff *= smoothstep(light.colorCone.a, light.axisCone.w, dot(-direction, light.axisCone.xyz));
    if (falloff <= 0.0) discard;

    if (light.shadow.w >= 0.0)
        falloff *= mix(1.0, ShadowFactor(light, position, normal, model == GM_FOLIAGE), light.depth.w);

    fragLight = light.colorCone.rgb * (falloff * diffuse);
}
