#version 430 core
// ══════════════════════════════════════════════════════════════
//  River.frag — 강의 수면
//
//  디퍼드로 그린 화면을 베껴 둔 것(uScene)에서 물 밑의 바닥을 읽어 물의 색을 입히고, 지금 화면에 알파로 덮는다
//  정밀한 땅이 거친 땅으로 바뀌는 곳에서는 먼저 그린 먼 물(FarWater.frag)이 밑에서 이어받는다
//  물가의 선은 그리지 않는다. 땅이 수면보다 높으면 G-버퍼의 깊이가 가까워 저절로 가려진다
//
//  구워 둔 강은 얕은 곳이 많다. 얕은 곳은 물이 엷어지며 젖은 모래로 이어진다
// ══════════════════════════════════════════════════════════════
#include "./../../Shader/DeferredShader/inc_gbuffer.glsl"      // GBufDecodeDepth()
#include "./../../Shader/DeferredShader/inc_water.glsl"        // 물의 색, 공기 원근
#include "inc_structure_ground.glsl"                           // GetHighWeight()

uniform sampler2D gDepth;                   // G-버퍼의 선형 깊이
uniform sampler2D uScene;                   // 물을 그리기 전의 화면
uniform sampler2D uRipple;                  // 잔물결의 기울기 (RG, 되풀이된다)
uniform vec2  uScreenSize = vec2(1920.0, 1080.0);       // 그리는 화면의 크기 (픽셀)
uniform vec2  uZoneEye;                     // 존 원점 기준 카메라 자리
uniform float uZoneBlend = 1.0;             // 존의 로딩 페이드
uniform float uTime = 0.0;                  // 시계 (초)
uniform vec2  uDrift = vec2(0.0);           // 바람이 잔물결을 민 정도 (무늬 한 장이 1)

uniform float uCalmWave = 0.030;            // 흐르지 않는 물의 잔물결 (기울기)
uniform float uFlowWave = 0.055;            // 1 m/s 로 흐를 때 더해지는 잔물결 (기울기)
uniform float uBend     = 0.045;            // 바닥이 일렁이는 정도

layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
    vec4 cameraPos;
} camera;

in vec3  vLocal;
in vec3  vRelative;
in vec3  vFlow;
in float vViewZ;

out vec4 fragColor;

const float RIPPLE_SIZE = 8.0;              // 무늬 한 장의 크기 (m). 존의 크기를 나누어떨어지게 해야 존의 경계가 이어진다
const float FLOW_PERIOD = 3.0;              // 흐름을 따라 무늬를 밀다가 처음으로 돌아오는 간격 (초)
const vec2  SHORE_FADE  = vec2(3.0, 6.5);   // 물가의 바깥으로 이만큼 나가면 수면이 사라진다 (m)
const float THIN_WATER  = 0.22;             // 이보다 얕으면 엷어진다 (m)

/// 흐름을 따라 움직이는 잔물결의 기울기 (-1 ~ 1).
/// 무늬를 계속 밀면 자리마다 빠르기가 달라 늘어난다. 반 박자 어긋난 두 장을 번갈아 보여 주며 돌아가는 순간을 감춘다
vec2 GetRipple(vec2 uv, vec2 flow, float period)
{
    float a = fract(uTime / period), b = fract(uTime / period + 0.5);
    vec2  move = flow * period / RIPPLE_SIZE;
    vec2  first  = texture(uRipple, uv - move * (a - 0.5)).rg;
    vec2  second = texture(uRipple, uv - move * (b - 0.5) + vec2(0.37, 0.61)).rg;
    return mix(first, second, abs(1.0 - 2.0 * a)) * 2.0 - 1.0;
}

/// 화면의 한 자리에서, 수면부터 그 뒤의 바닥까지의 물 깊이 (m). 수면보다 앞에 있는 것이면 음수
float GetDepthBehind(vec2 uv, float upEye)
{
    float sceneZ = GBufDecodeDepth(textureLod(gDepth, uv, 0.0).r);
    return (sceneZ - vViewZ) / vViewZ * length(vRelative) * upEye;
}

void main()
{
    vec2  uv    = gl_FragCoord.xy / uScreenSize;
    vec3  toEye = normalize(-vRelative);
    float depth = GetDepthBehind(uv, toEye.z);
    if (depth <= 0.0 || toEye.z <= 0.0) discard;        // 땅이나 물체에 가려졌거나, 물속에서 올려다본다

    // ── 잔물결 ───────────────────────────────────────────────
    vec2  base   = vLocal.xy / RIPPLE_SIZE;
    vec2  ripple = GetRipple(base + uDrift, vFlow.xy, FLOW_PERIOD)
                 + GetRipple(base * 3.0 - uDrift * 1.7, vFlow.xy * 3.0, FLOW_PERIOD * 0.7) * 0.6;
    float wave   = (uCalmWave + uFlowWave * length(vFlow.xy)) * mix(0.35, 1.0, smoothstep(0.05, 0.6, depth));
    vec3  normal = normalize(vec3(-ripple * wave, 1.0));

    // ── 물 밑 ────────────────────────────────────────────────
    vec2  bent      = uv + ripple * uBend * wave / uCalmWave * min(depth, 1.5) / max(vViewZ, 2.0) * vec2(uScreenSize.y / uScreenSize.x, 1.0);
    bent            = clamp(bent, vec2(0.001), vec2(0.999));
    float bentDepth = GetDepthBehind(bent, toEye.z);
    if (bentDepth <= 0.0)                               // 물 앞에 선 것이 물속에 번지지 않게 한다
    {
        bent = uv;
        bentDepth = depth;
    }
    vec3 body = GetWaterBody(textureLod(uScene, bent, 0.0).rgb, GetWaterPath(bentDepth, toEye.z));

    // ── 비친 하늘과 풍경 ─────────────────────────────────────
    vec3 dir = reflect(-toEye, normal);
    dir.z = abs(dir.z);
    vec2 moved = uv;
    if (uIsReflected != 0)
    {
        // 평평한 수면에서 같은 방향을 비추는 픽셀을 찾아 그쪽으로 옮긴다
        vec3 other = mat3(camera.view) * vec3(dir.xy, -dir.z);
        vec2 place = other.xy / max(other.z, 0.1) * vec2(camera.proj[0][0], camera.proj[1][1]) * 0.5 + 0.5;
        moved = clamp(uv + (place - uv) * uReflectSway, vec2(0.002), vec2(0.998));
    }
    dir = normalize(vec3(dir.xy, dir.z + 0.02));
    vec3 color = MixWater(body, GetMirrored(uv, moved, dir), GetWaterMirror(dot(normal, toEye)), dir);
    color = ApplyAir(color, vRelative, camera.cameraPos.z);

    // ── 가장자리 ─────────────────────────────────────────────
    // 땅이 1 m 간격이라 물가가 계단처럼 꺾인다. 얕은 곳의 깊이를 조금 흔들어 풀어 준다
    float uneven = texture(uRipple, base * 0.6).r + texture(uRipple, base * 2.0 + 0.3).g - 1.0;
    float cover = smoothstep(0.0, THIN_WATER, depth + uneven * 0.10) * (1.0 - smoothstep(SHORE_FADE.x, SHORE_FADE.y, vFlow.z));
    cover *= GetHighWeight(vLocal.xy, uZoneEye, uZoneBlend);        // 정밀한 땅이 거친 땅으로 바뀌는 곳에서 사라진다
    fragColor = vec4(color, cover);
}
