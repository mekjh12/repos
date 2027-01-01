#version 430 core
// ══════════════════════════════════════════════════════════════
//  FogColor.frag — 안개의 색 (1/8 해상도)
//
//  색은 보는 쪽과 산그늘만 따라 아주 천천히 바뀐다. 작은 그림에 구해 두고 FogBlend.frag 가 읽는다
//  텍셀 (x, y) 는 전체 화면의 8 × 8 픽셀을 맡는다
//  밝기는 그쪽 지평선의 하늘빛과 하늘과 해에서 받은 빛에서 구한다. 해 쪽은 밝고 따뜻하며, 밤에는 저절로 어둡다
// ══════════════════════════════════════════════════════════════
#include "./../../Shader/DeferredShader/inc_sky_light.glsl"    // GetAirLight(), ToneMap(), SkyToneMap()
#include "./../../Shader/DeferredShader/inc_sun_shade.glsl"    // GetSunReach() : 산과 구름의 그림자
#include "inc_fog.glsl"                                         // FogBlock

uniform sampler2D gDepth;                   // G-버퍼의 선형 깊이
uniform vec2 uScreenSize = vec2(1920.0, 1080.0);        // 전체 화면의 크기 (픽셀)

layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
    vec4 cameraPos;
} camera;

out vec4 fragColor;

const int   SCALE = 8;                              // 화면보다 작은 비율. FogRenderer.COLOR_SCALE 과 같아야 한다
const float DEPTH_SCALE = 100000.0;                 // inc_gbuffer.glsl 의 GBUF_DEPTH_SCALE
const float SHADE_REACH = 200.0;                    // 이보다 먼 곳은 여기에서 산그늘을 본다 (m). 눈에 보이는 안개는 대개 이 안에 있다
const float BRIGHTEST = 0.86;                       // 안개의 가장 밝은 화면 값
const vec3  COOL = vec3(0.95, 1.00, 1.05);          // 해를 등진 쪽의 빛깔 (밝기 1)
const vec3  WARM = vec3(1.06, 0.988, 0.89);         // 해가 낮을 때 해 쪽의 빛깔

void main()
{
    vec2  center = gl_FragCoord.xy * float(SCALE);              // 이 텍셀이 맡는 픽셀들의 가운데
    float depth = texelFetch(gDepth, min(ivec2(center), ivec2(uScreenSize) - 1), 0).r;

    vec2 ndc = center / uScreenSize * 2.0 - 1.0;
    vec3 ray = transpose(mat3(camera.view)) * vec3(ndc.x / camera.proj[0][0], ndc.y / camera.proj[1][1], 1.0);      // 앞으로 1 m 갈 때 움직이는 거리
    vec3 dir = normalize(ray);

    // ── 안개의 밝기 ──────────────────────────────────────────
    // 그쪽 지평선의 하늘빛과, 물방울이 하늘과 해에서 받은 빛의 가운데이다. 위를 볼 때 갑자기 바뀌지 않게 시선을 눕혀 읽는다
    vec3  sunDir = normalize(lighting.lightDirection.xyz);
    float facing = dot(dir, sunDir) * 0.5 + 0.5;                    // 0 = 해를 등짐, 1 = 해를 마주 봄
    float toward = pow(facing, 6.0);
    float reach  = GetSunReach(camera.cameraPos.xyz + ray * min(depth * DEPTH_SCALE, SHADE_REACH));      // 산그늘에 든 안개는 해의 빛깔이 없다
    vec3  light  = lighting.ambientColor.rgb * lighting.ambientColor.a + lighting.lightColor.rgb * (lighting.lightColor.a * reach) * (0.10 + 0.40 * toward);
    vec3  color  = mix(SkyToneMap(GetAirLight(vec3(dir.xy, max(dir.z, 0.0) * 0.3))), ToneMap(light * 0.8), 0.45);
    float gray   = dot(color, vec3(0.299, 0.587, 0.114));
    float gain   = mix(1.1, 2.0, smoothstep(0.15, 0.45, gray));             // 밤에는 하늘보다 밝아지지 않는다
    float bright = BRIGHTEST * (1.0 - exp(-gray * gain / BRIGHTEST));   // 해 쪽도 하얗게 날아가지 않는다

    // ── 안개의 색 ────────────────────────────────────────────
    // 물방울은 색을 가리지 않으므로 거의 희다. 해가 낮으면 해 쪽은 따뜻하고 반대쪽은 푸르다. 흐린 날에는 어디나 잿빛이다
    float low  = (1.0 - smoothstep(0.08, 0.45, sunDir.z)) * smoothstep(-0.25, 0.0, sunDir.z) * (1.0 - fog.wide.w) * mix(0.35, 1.0, reach);
    vec3  tint = mix(COOL, WARM, facing * facing * low);
    tint  = mix(tint, vec3(0.98, 1.0, 1.02), fog.wide.w);
    color = mix(bright * tint, color * (bright / max(gray, 1e-4)), 0.25 * (1.0 - low));

    fragColor = vec4(color, 1.0);
}
