#version 430 core

// =====================================================================
//  Cliff.frag — 절벽 메시 → G버퍼
//  겉면은 바위와 같다 (inc_structure_rock.glsl). 여기서는 절벽에만 있는 것을 더한다
//    - 틈과 처마 밑의 그늘, 벽을 타고 흐른 물때
//    - 턱 위와 벽 밑의 흙과 마른 풀
//    - 정밀한 땅이 거친 땅으로 바뀌는 곳에서 점점이 사라지기
// =====================================================================

#include "./../../Shader/DeferredShader/inc_gbuffer.glsl"
#include "./../../Structures/Shader/inc_structure_rock.glsl"
#include "./../../Structures/Shader/inc_structure_ground.glsl"

in vec3 vPosition;
in vec3 vNormal;
in vec3 vShade;
in float vViewZ;

layout(binding = 0) uniform sampler2DArray uColorMaps;      // 구조물의 재질 (StructureTextureArray)
layout(binding = 1) uniform sampler2DArray uNormalMaps;

uniform vec2  uZoneEye = vec2(0.0);         // 존 원점 기준 카메라 자리
uniform float uZoneBlend = 1.0;             // 존의 로딩 페이드 (0 ~ 1)
uniform vec3  uLedgeColor = vec3(0.215, 0.205, 0.100);      // 턱에 앉은 흙과 마른 풀의 색

layout(location = 0) out vec4  gAlbedo;
layout(location = 1) out vec4  gNormal;
layout(location = 2) out float gDepth;

const float CREVICE_DARK = 0.80;            // 가장 깊은 틈이 어두워지는 정도
const float STREAK_DARK  = 0.45;            // 물때가 어두워지는 정도

const float HIGH_FROM    = 0.75;            // 땅의 정밀한 높이가 이 비율보다 적게 섞인 곳에는 절벽을 그리지 않는다

float GetBayer(ivec2 p)
{
    const float TABLE[16] = float[](0.0, 8.0, 2.0, 10.0, 12.0, 4.0, 14.0, 6.0, 3.0, 11.0, 1.0, 9.0, 15.0, 7.0, 13.0, 5.0);
    return (TABLE[(p.y & 3) * 4 + (p.x & 3)] + 0.5) / 16.0;
}

void main()
{
    // 땅이 거친 높이로 바뀌어 가는 곳에서는 땅이 절벽 앞뒤로 몇 m 씩 어긋난다. 거의 정밀한 높이일 때만 그린다
    float high = GetHighWeight(vPosition.xy, uZoneEye, uZoneBlend);
    if (smoothstep(HIGH_FROM, 1.0, high) < GetBayer(ivec2(gl_FragCoord.xy))) discard;

    vec3 face = normalize(vNormal);
    vec3 color = vec3(1.0);
    vec3 N = GetRockSurface(uColorMaps, uNormalMaps, vPosition, face, color);

    // 벽을 타고 흐른 물때: 가로로만 바뀌는 무늬를 벽을 따라 읽는다
    float along = abs(face.x) > abs(face.y) ? vPosition.y : vPosition.x;
    float streak = textureLod(uColorMaps, vec3(along / 64.0, vPosition.z / 256.0, LAYER_ROCK), 3.0).g
                 / max(textureLod(uColorMaps, vec3(0.5, 0.5, LAYER_ROCK), 12.0).g, 0.01);
    float wall = 1.0 - smoothstep(0.25, 0.6, abs(face.z));
    color *= 1.0 - STREAK_DARK * wall * smoothstep(1.05, 0.70, streak);

    // 턱 위와 벽 밑의 흙
    float ledge = smoothstep(0.62, 0.86, face.z) * smoothstep(0.45, 0.8, vShade.x + 0.25);
    float foot = 1.0 - smoothstep(0.1, 1.3, vShade.y);
    color = mix(color, uLedgeColor * (0.55 + 1.4 * color.g), max(ledge * 0.70, foot * 0.55));

    color *= vShade.z;
    color *= mix(1.0 - CREVICE_DARK, 1.0, smoothstep(0.0, 0.85, vShade.x));

    gAlbedo = vec4(color, 1.0);
    gNormal = GBufPackNormal(N, GM_OPAQUE, 0.0);
    gDepth  = GBufEncodeDepth(vViewZ);
}
