#version 430 core
// ══════════════════════════════════════════════════════════════
//  RiverWake.frag — 바위 둘레의 물살
//
//  거품의 양을 세 가지로 정하고, 흘러가는 무늬에서 그만큼만 하얗게 남긴다
//    띠   : 바위를 두른다. 물이 부딪히는 앞쪽이 짙다
//    갈래 : 바위의 양옆에서 하류로 벌어지며 옅어진다
//    뒤   : 바위 바로 뒤에서 물이 되말린다
//  바위에 가려지는 곳은 G-버퍼의 깊이로 버린다. 그래서 바위가 둥글지 않아도 거품이 겉면에 붙는다
// ══════════════════════════════════════════════════════════════
#include "./../../Shader/DeferredShader/inc_gbuffer.glsl"      // GBufDecodeDepth()
#include "./../../Shader/DeferredShader/inc_water.glsl"        // GetFoam(), GetFoamColor(), 공기 원근
#include "inc_water_hull.glsl"                      // IsInHull()

uniform sampler2D gDepth;                   // G-버퍼의 선형 깊이
uniform sampler2D uRipple;                  // B = 거품의 무늬 (되풀이된다)
uniform vec2  uScreenSize = vec2(1920.0, 1080.0);       // 그리는 화면의 크기 (픽셀)
uniform float uFoam = 0.90;                 // 거품이 가장 짙은 곳의 양 (0 ~ 1)

layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
    vec4 cameraPos;
} camera;

in vec2  vPlace;
in vec3  vRelative;
in float vViewZ;
flat in float vRadius;
flat in float vMove;
flat in float vTail;
flat in float vSeed;
flat in float vStrength;

out vec4 fragColor;

const float PATTERN_SIZE = 3.2;             // 무늬 한 장의 크기 (m)
const float SPREAD = 0.14;                  // 갈래가 벌어지는 정도 (1 m 에 이만큼). RiverWake.vert 와 같게

void main()
{
    waterSunReach = GetSunReach(camera.cameraPos.xyz + vRelative);
    vec3  toEye  = normalize(-vRelative);
    float sceneZ = GBufDecodeDepth(textureLod(gDepth, gl_FragCoord.xy / uScreenSize, 0.0).r);
    float depth  = (sceneZ - vViewZ) / vViewZ * length(vRelative) * toEye.z;
    if (depth <= 0.0 || toEye.z <= 0.0) discard;
    if (uHullCount > 0 && IsInHull(vRelative * (sceneZ / vViewZ))) discard;        // 배의 속

    vec2  p = vPlace / vRadius;             // 반지름이 1 인 자리
    float r = length(p);
    float front = 0.5 - 0.5 * p.x / max(r, 0.01);           // 1 = 상류 쪽

    // ── 거품의 양 ────────────────────────────────────────────
    float ring  = (1.0 - smoothstep(1.0, 1.55 + 0.35 * front, r)) * mix(0.55, 1.0, front);
    float touch = (1.0 - smoothstep(0.03, 0.30, depth)) * (1.0 - smoothstep(1.3, 1.8, r)) * 0.9;     // 겉면이 바로 밑에 있는 곳
    float away  = (abs(p.y) - (0.85 + SPREAD * p.x)) / (0.30 + 0.04 * max(p.x, 0.0));
    float side  = exp(-away * away) * smoothstep(-0.5, 0.5, p.x) * exp(-max(p.x, 0.0) / vTail);
    float churn = exp(-p.y * p.y * 1.6) * smoothstep(0.0, 0.8, p.x) * exp(-max(p.x - 0.8, 0.0) / vTail * 1.4);
    float amount = max(max(ring, touch), max(side * 1.05, churn * 0.95)) * vStrength * uFoam;
    amount *= 1.0 - smoothstep(0.75, 1.0, p.x / (1.0 + 2.6 * vTail));        // 네모의 끝이 드러나지 않게 한다
    if (amount < 0.02) discard;

    // ── 흘러가는 무늬 ────────────────────────────────────────
    vec2  uv = (vPlace + vec2(vSeed * 57.0, vSeed * 91.0)) / PATTERN_SIZE;
    float move = vMove / PATTERN_SIZE;
    float noise = texture(uRipple, uv * vec2(0.7, 1.0) - vec2(move * 0.6, 0.0)).b * 0.55
                + texture(uRipple, uv * vec2(1.7, 2.3) - vec2(move * 1.5, 0.37)).b * 0.45;
    float foam = GetFoam(amount, noise, vViewZ);

    fragColor = vec4(ApplyAir(GetFoamColor() * (0.84 + 0.16 * noise), vRelative, camera.cameraPos.z), foam * 0.92);
}
