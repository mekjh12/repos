#version 450 core
#extension GL_ARB_bindless_texture : require

#include "./../GpuShader/inc_camera.glsl"
#include "./../../Shader/DeferredShader/inc_gbuffer.glsl"   // G-버퍼 쓰기
#include "./../Grass/inc_grass_density.glsl"                // gGrassGround (풀밭 색) — 뿌리의 색

// ══════════════════════════════════════════════════════════════
//  plant.frag — 포기의 색을 G-버퍼에 쓴다. 텍스처와 알파 테스트를 쓰지 않는다
//
//    뿌리는 땅의 풀밭 색에서 시작하고, 마른 정도에 따라 푸른 잎과 마른 잎을 섞는다
//    음영은 식생 모델(GM_FOLIAGE)이고, 이삭은 빛이 잘 비친다
// ══════════════════════════════════════════════════════════════

layout(location = 0) out vec4  gAlbedo;
layout(location = 1) out vec4  gNormal;
layout(location = 2) out float gDepth;

in vec3 vWorldPos;
in vec3 vNormal;
in vec4 vParam;             // x = 뿌리에서 끝까지의 비율, y = 밝기, z = 부분 (0 잎, 1 대, 2 이삭), w = 잎마다의 난수
in float vDry;
in float vViewDepth;

uniform vec3  uLeafColor  = vec3(0.27, 0.33, 0.11);     // 푸른 잎
uniform vec3  uDryColor   = vec3(0.50, 0.41, 0.19);     // 마른 잎
uniform vec3  uStemColor  = vec3(0.45, 0.38, 0.19);     // 대
uniform vec3  uPlumeColor = vec3(0.70, 0.63, 0.50);     // 이삭 (은빛)
uniform float uNormalUp   = 0.5;                        // 법선을 위로 섞는 비율. 서 있는 잎이 땅보다 어두워지지 않게 한다

void main()
{
    vec3 N = normalize(vNormal);
    if (dot(N, cameraPos - vWorldPos) < 0.0) N = -N;    // 양면
    N = normalize(mix(N, vec3(0.0, 0.0, 1.0), uNormalUp));

    float dry   = clamp(vDry * 0.8 + vParam.w * 0.35 + vParam.x * 0.15, 0.0, 1.0);
    vec3  leaf  = mix(uLeafColor, uDryColor, dry);
    vec3  color = vParam.z < 0.5 ? leaf : vParam.z < 1.5 ? uStemColor : uPlumeColor;
    color *= vParam.y * mix(0.88, 1.12, vParam.w);

    // 뿌리 : 땅의 색을 물려받고, 둘레의 잎에 가려 어둡다
    vec3 ground = gGrassRange.w > 0.5 ? gGrassGround.rgb : uLeafColor;
    color = mix(ground, color, smoothstep(0.0, 0.30, vParam.x));
    color *= mix(0.45, 1.0, smoothstep(0.0, 0.45, vParam.x));

    float translucency = vParam.z > 1.5 ? 0.75 : 0.5 * smoothstep(0.1, 0.7, vParam.x);
    gAlbedo = vec4(color, 1.0);
    gNormal = GBufPackNormal(N, GM_FOLIAGE, translucency);
    gDepth  = GBufEncodeDepth(vViewDepth);
}