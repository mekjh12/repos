#version 430 core

// =====================================================================
//  Tether.frag — 가축을 매어 두는 말뚝과 줄, 말 등의 짐 (불투명) → G버퍼
//  재질 번호가 0 이상이면 구조물의 재질 그림을 입힌다. 짚가리, 초가지붕과 같은 빛깔이 된다
//  조명은 디퍼드 셰이더가 한다 (레이아웃은 inc_gbuffer.glsl)
// =====================================================================

#include "./../../Shader/DeferredShader/inc_gbuffer.glsl"

in vec3 vNormal;
in vec3 vColor;
in vec3 vPosition;                          // 카메라에서의 자리
in vec2 vTexCoord;
flat in float vLayer;                       // 재질 번호 (음수 = 그림 없음)
in float vViewZ;

layout(binding = 0) uniform sampler2DArray uColorMaps;      // 텍스처 유닛 0: 색 (RGB)
layout(binding = 1) uniform sampler2DArray uNormalMaps;     // 텍스처 유닛 1: 법선 (R = 오른쪽, G = 위쪽, B = 바깥쪽)

layout(location = 0) out vec4  gAlbedo;
layout(location = 1) out vec4  gNormal;
layout(location = 2) out float gDepth;

void main()
{
    // 밉 레벨을 바르게 고르도록 분기 밖에서 읽는다
    vec3 coord = vec3(vTexCoord, max(vLayer, 0.0));
    vec3 texColor = texture(uColorMaps, coord).rgb;
    vec3 bump = texture(uNormalMaps, coord).xyz * 2.0 - 1.0;
    vec3 px = dFdx(vPosition), py = dFdy(vPosition);
    vec2 tx = dFdx(vTexCoord), ty = dFdy(vTexCoord);

    vec3 N = normalize(vNormal);
    vec3 color = vColor;
    float area = tx.x * ty.y - tx.y * ty.x;
    if (vLayer >= 0.0)
    {
        color *= texColor;

        // 그림의 오른쪽과 위쪽이 놓인 방향. 텍스처의 세로는 아래쪽이 + 이다
        if (abs(area) > 1.0e-14)
        {
            vec3 right = normalize((px * ty.y - py * tx.y) * sign(area));
            vec3 up = normalize((px * ty.x - py * tx.x) * sign(area));
            N = normalize(right * bump.x + up * bump.y + N * max(bump.z, 0.2));
        }
    }

    gAlbedo = vec4(color, 1.0);
    gNormal = GBufPackNormal(N, GM_OPAQUE, 0.0);
    gDepth  = GBufEncodeDepth(vViewZ);
}
