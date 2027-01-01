#version 430 core
// ══════════════════════════════════════════════════════════════
//  RiverSplash.frag — 물결과 물방울
//
//  물결은 수면을 다시 칠하지 않는다. 물결의 앞면과 뒷면이 하늘을 더, 또는 덜 비추는 만큼 밝고 어두운 띠를 얇게 덮는다
//  가려졌는지는 G-버퍼의 깊이로 본다
// ══════════════════════════════════════════════════════════════
#include "./../../Shader/DeferredShader/inc_gbuffer.glsl"      // GBufDecodeDepth()
#include "./../../Shader/DeferredShader/inc_water.glsl"        // GetFoamColor(), 공기 원근

uniform sampler2D gDepth;                   // G-버퍼의 선형 깊이
uniform vec2  uScreenSize = vec2(1920.0, 1080.0);       // 그리는 화면의 크기 (픽셀)
uniform float uRingLight = 0.55;            // 물결의 밝은 띠의 짙기 (0 ~ 1)
uniform float uRingDark = 0.40;             // 물결의 어두운 띠의 짙기 (0 ~ 1)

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
flat in float vKind;
flat in float vStrength;
flat in float vReach;
flat in float vWidth;

out vec4 fragColor;

const float TAU = 6.2831853;

void main()
{
    waterSunReach = GetSunReach(camera.cameraPos.xyz + vRelative);
    float sceneZ = GBufDecodeDepth(textureLod(gDepth, gl_FragCoord.xy / uScreenSize, 0.0).r);
    if (sceneZ <= vViewZ) discard;
    if (vKind > 0.5)
    {
        float edge = dot(vPlace, vPlace);
        if (edge > 1.0) discard;
        vec3 drop = GetFoamColor() * mix(0.75, 1.15, clamp(vPlace.y * 0.5 + 0.5, 0.0, 1.0));       // 위쪽이 하늘빛을 받아 밝다
        fragColor = vec4(ApplyAir(drop, vRelative, camera.cameraPos.z), vStrength * (1.0 - edge * edge));
        return;
    }

    vec3 toEye = normalize(-vRelative);
    if (toEye.z <= 0.0) discard;
    float r = length(vPlace);
    float d = (r - vReach) / vWidth;
    float slope = sin(d * TAU * 0.8) * exp(-d * d * 1.1);                  // 물결의 비탈. 퍼진 자리에 마루가 둘쯤 선다
    vec2  outward = vPlace / max(r, 0.001);
    vec2  light = normalize(lighting.lightDirection.xy + toEye.xy * 0.5 + 0.0001);
    slope *= mix(0.35, 1.0, abs(dot(outward, light))) * (dot(outward, light) < 0.0 ? -1.0 : 1.0);     // 해와 눈 쪽으로 기운 면이 밝다

    float depth = (sceneZ - vViewZ) / vViewZ * length(vRelative) * toEye.z;
    float cover = vStrength * smoothstep(0.0, 0.06, depth);                // 물가의 선에서 끊기지 않게 한다
    vec3  bright = GetFoamColor();
    vec3  color = slope > 0.0 ? bright : bright * vec3(0.10, 0.17, 0.17);
    fragColor = vec4(ApplyAir(color, vRelative, camera.cameraPos.z), abs(slope) * cover * (slope > 0.0 ? uRingLight : uRingDark));
}
