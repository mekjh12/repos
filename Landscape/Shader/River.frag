#version 430 core
// ══════════════════════════════════════════════════════════════
//  River.frag — 강의 수면
//
//  디퍼드로 그린 화면을 베껴 둔 것(uScene)에서 물 밑의 바닥을 읽어 물의 색을 입히고, 지금 화면에 알파로 덮는다
//  정밀한 땅이 거친 땅으로 바뀌는 곳에서는 먼저 그린 먼 물(FarWater.frag)이 밑에서 이어받는다
//  물가의 선은 그리지 않는다. 땅이 수면보다 높으면 G-버퍼의 깊이가 가까워 저절로 가려진다
//
//  구워 둔 강은 얕은 곳이 많다. 얕은 곳은 물이 엷어지며 젖은 모래로 이어진다
//
//  여울   : 물이 가파르게 내려가는 곳(vRapid)이다. 물결이 거칠고, 흘러가는 거품이 덮는다. 바위 둘레의 거품은 RiverWake.frag 가 그린다
//  물가   : 수면보다 조금 높은 땅은 버리지 않고 어둡게 덮는다. 젖은 모래가 된다
// ══════════════════════════════════════════════════════════════
#include "./../../Shader/DeferredShader/inc_gbuffer.glsl"      // GBufDecodeDepth()
#include "./../../Shader/DeferredShader/inc_water.glsl"        // 물의 색, 공기 원근
#include "./../../Structures/Shader/inc_structure_ground.glsl"                           // GetHighWeight()
#include "inc_water_hull.glsl"                      // IsInHull()

uniform sampler2D gDepth;                   // G-버퍼의 선형 깊이
uniform sampler2D uScene;                   // 물을 그리기 전의 화면
uniform sampler2D uRipple;                  // RG = 잔물결의 기울기, B = 거품의 무늬 (되풀이된다)
uniform vec2  uScreenSize = vec2(1920.0, 1080.0);       // 그리는 화면의 크기 (픽셀)
uniform vec2  uZoneEye;                     // 존 원점 기준 카메라 자리
uniform float uZoneBlend = 1.0;             // 존의 로딩 페이드
uniform float uTime = 0.0;                  // 시계 (초)
uniform vec2  uDrift = vec2(0.0);           // 바람이 잔물결을 민 정도 (무늬 한 장이 1)

uniform float uCalmWave = 0.030;            // 흐르지 않는 물의 잔물결 (기울기)
uniform float uFlowWave = 0.055;            // 1 m/s 로 흐를 때 더해지는 잔물결 (기울기)
uniform float uBend     = 0.045;            // 바닥이 일렁이는 정도
uniform float uFoam     = 0.46;             // 여울의 거품의 양 (0 ~ 1)
uniform float uWetHeight = 0.20;            // 수면보다 이만큼 높은 땅까지 젖어 있다 (m)
uniform float uWetDark  = 0.36;             // 젖은 땅이 어두운 정도 (0 ~ 1)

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
in float vRapid;
in float vViewZ;

out vec4 fragColor;

const float RIPPLE_SIZE = 8.0;              // 무늬 한 장의 크기 (m). 존의 크기를 나누어떨어지게 해야 존의 경계가 이어진다
const float FLOW_PERIOD = 3.0;              // 흐름을 따라 무늬를 밀다가 처음으로 돌아오는 간격 (초)
const vec2  SHORE_FADE  = vec2(3.0, 6.5);   // 물가의 바깥으로 이만큼 나가면 수면이 사라진다 (m)
const float THIN_WATER  = 0.22;             // 이보다 얕으면 엷어진다 (m)
const vec2  WET_FADE    = vec2(90.0, 160.0);        // 젖은 땅은 이 거리에서 옅어져 없어진다 (m)
const float FOAM_DETAIL = 45.0;             // 이보다 가까운 거품에는 잔거품을 더한다 (m)
const float MAX_BEND    = 2.2;              // 거친 물에서도 바닥이 이 배까지만 일렁인다. 자갈이 뒤틀려 보이지 않게 한다
const float TAU         = 6.28318531;

/// 흐름을 따라 움직이는 무늬. xy = 잔물결의 기울기 (-1 ~ 1), z = 거품의 무늬 (0 ~ 1).
/// 무늬를 계속 밀면 자리마다 빠르기가 달라 늘어난다. 반 박자 어긋난 두 장을 번갈아 보여 주며 돌아가는 순간을 감춘다
vec3 GetRipple(vec2 uv, vec2 flow, float period)
{
    float a = fract(uTime / period), b = fract(uTime / period + 0.5);
    vec2  move = flow * period / RIPPLE_SIZE;
    vec3  first  = texture(uRipple, uv - move * (a - 0.5)).rgb;
    vec3  second = texture(uRipple, uv - move * (b - 0.5) + vec2(0.37, 0.61)).rgb;
    vec3  both   = mix(first, second, abs(1.0 - 2.0 * a));
    return vec3(both.xy * 2.0 - 1.0, both.z);
}

/// 흐름을 따라 움직이는 잔거품 (0 ~ 1). lod = 읽을 밉맵
float GetFoamDetail(vec2 uv, vec2 flow, float period, float lod)
{
    float a = fract(uTime / period), b = fract(uTime / period + 0.5);
    vec2  move = flow * period / RIPPLE_SIZE;
    return mix(textureLod(uRipple, uv - move * (a - 0.5), lod).b, textureLod(uRipple, uv - move * (b - 0.5) + vec2(0.37, 0.61), lod).b, abs(1.0 - 2.0 * a));
}

/// 화면의 한 자리에서, 수면부터 그 뒤의 바닥까지의 물 깊이 (m). 수면보다 앞에 있는 것이면 음수
float GetDepthBehind(vec2 uv, float upEye)
{
    float sceneZ = GBufDecodeDepth(textureLod(gDepth, uv, 0.0).r);
    return (sceneZ - vViewZ) / vViewZ * length(vRelative) * upEye;
}

/// 젖은 땅의 색 (화면 값). dry = 마른 땅, wet = 젖은 정도 (0 ~ 1). 붉은빛이 덜 어두워진다
vec3 GetWetGround(vec3 dry, float wet)
{
    return dry * (1.0 - uWetDark * wet * vec3(0.92, 1.0, 1.08));
}

/// 수면보다 조금 높은 땅을 젖은 색으로 덮는다. rise = 수면보다 높은 정도 (m), uneven = 젖은 선을 구불거리게 하는 무늬 (-0.5 ~ 0.5)
void PaintWetGround(vec2 uv, float rise, float uneven)
{
    float wet = (1.0 - smoothstep(uWetHeight * 0.45, uWetHeight, rise + uneven * uWetHeight * 0.4))
              * (1.0 - smoothstep(SHORE_FADE.x, SHORE_FADE.y, vFlow.z)) * (1.0 - smoothstep(WET_FADE.x, WET_FADE.y, vViewZ));
    if (wet < 0.01) discard;
    fragColor = vec4(GetWetGround(textureLod(uScene, uv, 0.0).rgb, 1.0), wet * GetHighWeight(vLocal.xy, uZoneEye, uZoneBlend));
}

void main()
{
    vec2  uv    = gl_FragCoord.xy / uScreenSize;
    vec3  toEye = normalize(-vRelative);
    float depth = GetDepthBehind(uv, toEye.z);
    if (toEye.z <= 0.0) discard;                        // 물속에서 올려다본다
    if (depth < -uWetHeight * 1.3 || (depth <= 0.0 && vViewZ > WET_FADE.y)) discard;        // 땅이나 물체에 가려졌다. 젖은 땅만 남긴다

    waterSunReach = GetSunReach(camera.cameraPos.xyz + vRelative);

    // ── 무늬 ─────────────────────────────────────────────────
    // 밉맵을 고르는 읽기는 갈라지기 전에 모두 한다. 한쪽만 읽으면 물가의 선에 점이 튄다
    vec2  base   = vLocal.xy / RIPPLE_SIZE;
    vec3  large  = GetRipple(base + uDrift, vFlow.xy, FLOW_PERIOD);
    vec3  small  = GetRipple(base * 3.0 - uDrift * 1.7, vFlow.xy * 3.0, FLOW_PERIOD * 0.7);
    vec4  still  = texture(uRipple, base * 0.6);                // 움직이지 않는 무늬. 여울은 늘 같은 자리에서 더 부서지고, 물가의 선은 늘 같은 자리에서 굽는다
    float still2 = texture(uRipple, base * 2.0 + 0.3).g;
    if (uHullCount > 0 && IsInHull(vRelative * (GBufDecodeDepth(textureLod(gDepth, uv, 0.0).r) / vViewZ))) discard;     // 배의 속
    if (depth <= 0.0)
    {
        PaintWetGround(uv, -depth, still.b - 0.5);
        return;
    }

    // ── 잔물결 ───────────────────────────────────────────────
    vec2  ripple = large.xy + small.xy * 0.6;
    float wave   = (uCalmWave + uFlowWave * length(vFlow.xy)) * (1.0 + 1.2 * vRapid) * mix(0.35, 1.0, smoothstep(0.05, 0.6, depth));
    vec3  normal = normalize(vec3(-ripple * wave, 1.0));

    // ── 물 밑 ────────────────────────────────────────────────
    vec2  bent      = uv + ripple * uBend * min(wave / uCalmWave, MAX_BEND) * min(depth, 1.5) / max(vViewZ, 2.0) * vec2(uScreenSize.y / uScreenSize.x, 1.0);
    bent            = clamp(bent, vec2(0.001), vec2(0.999));
    float bentDepth = GetDepthBehind(bent, toEye.z);
    if (bentDepth <= 0.0)                               // 물 앞에 선 것이 물속에 번지지 않게 한다
    {
        bent = uv;
        bentDepth = depth;
    }
    // 물가의 바닥은 물 밖의 젖은 모래와 이어지게 어둡다. 깊어지면 물의 색에 맡긴다
    float wetBed = (1.0 - smoothstep(0.15, 0.60, bentDepth)) * (1.0 - smoothstep(WET_FADE.x, WET_FADE.y, vViewZ));
    vec3 under = GetWetGround(textureLod(uScene, bent, 0.0).rgb, wetBed);
    vec3 body = GetWaterBody(under, GetWaterPath(bentDepth, toEye.z));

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

    // ── 여울의 거품 ──────────────────────────────────────────
    if (vRapid > 0.01)
    {
        // 거품은 물결의 앞면에 모인다. 흐름을 가로지르는 줄이 생긴다
        float crest = dot(large.xy + small.xy, vFlow.xy) / max(length(vFlow.xy), 0.1);
        float noise = large.z * 0.28 + small.z * 0.52 + 0.20 * clamp(0.5 + 1.2 * crest, 0.0, 1.0);
        if (vViewZ < FOAM_DETAIL)
        {
            // 가까이에서는 잔거품을 더한다. 갈라진 뒤의 읽기라 밉맵을 거리로 고른다
            float detail = GetFoamDetail(base * 9.0, vFlow.xy * 9.0, FLOW_PERIOD * 0.7, log2(max(vViewZ, 1.0)) - 0.5);
            noise += (detail - 0.5) * 0.34 * (1.0 - vViewZ / FOAM_DETAIL);
        }
        float foam = GetFoam(vRapid * uFoam * (0.4 + 1.2 * still.b), noise, vViewZ);
        color = mix(color, GetFoamColor() * (0.80 + 0.20 * clamp(noise * 1.4 - 0.3, 0.0, 1.0)), foam * 0.92);
    }
    color = ApplyAir(color, vRelative, camera.cameraPos.z);

    // ── 가장자리 ─────────────────────────────────────────────
    // 땅이 1 m 간격이라 물가가 계단처럼 꺾인다. 얕은 곳의 깊이를 조금 흔들어 풀어 준다
    float uneven = still.r + still2 - 1.0;
    uneven += sin(uTime * TAU / 5.0 + uneven * 9.0) * 0.12;         // 물이 찰랑거린다. 시계가 되돌아가는 간격(4,200초)을 나누어떨어지게 하는 주기이다
    float thin  = smoothstep(0.0, THIN_WATER, depth + uneven * 0.10);
    float wetCover = 1.0 - (1.0 - thin) * (1.0 - wetBed);           // 얇은 물 밑으로 젖은 바닥이 드러난다
    color = mix(under, color, thin / max(wetCover, 0.001));
    float cover = wetCover * (1.0 - smoothstep(SHORE_FADE.x, SHORE_FADE.y, vFlow.z));
    cover *= GetHighWeight(vLocal.xy, uZoneEye, uZoneBlend);        // 정밀한 땅이 거친 땅으로 바뀌는 곳에서 사라진다
    fragColor = vec4(color, cover);
}
