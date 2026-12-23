#version 430 core

// =====================================================================
//  Structure.frag — 구조물 (불투명) → G버퍼
//  버텍스 셰이더는 Structure.vert (미리보기) 또는 StructureInstanced.vert (놓인 조각)
//  조명은 디퍼드 셰이더가 한다. 여기서는 표면 정보만 쓴다 (레이아웃은 inc_gbuffer.glsl)
//
//  재질 번호가 0 이상 : 텍스처 배열의 색(꼭짓점 색을 곱한다)과 법선
//  재질 번호가 음수   : 꼭짓점 색과 면의 법선 (화면 미분)
// =====================================================================

#include "./../../Shader/DeferredShader/inc_gbuffer.glsl"

in vec3 vWorldPos;
in vec3 vColor;
in vec3 vNormal;
in vec3 vTangent;
in vec2 vTexCoord;
in float vViewZ;
flat in float vLayer;
flat in vec4 vTint;                         // 섞을 색, a = 섞는 비율 (미리보기, 지울 조각)

layout(binding = 0) uniform sampler2DArray uColorMaps;      // 텍스처 유닛 0: 색 (RGB) + 높이 (A, 아직 쓰지 않음)
layout(binding = 1) uniform sampler2DArray uNormalMaps;     // 텍스처 유닛 1: 법선 (R = 오른쪽, G = 위쪽, B = 바깥쪽)

layout(location = 0) out vec4  gAlbedo;
layout(location = 1) out vec4  gNormal;
layout(location = 2) out float gDepth;

void main()
{
    // 화면 미분으로 구한 면의 법선. 늘 카메라를 향한다
    vec3 N = cross(dFdx(vWorldPos), dFdy(vWorldPos));
    float len = length(N);
    N = len > 0.0000001 ? N / len : vec3(0.0, 0.0, 1.0);

    // 밉 레벨을 바르게 고르도록 분기 밖에서 읽는다
    vec3 coord = vec3(vTexCoord, max(vLayer, 0.0));
    vec3 texColor = texture(uColorMaps, coord).rgb;
    vec3 texNormal = texture(uNormalMaps, coord).xyz * 2.0 - 1.0;

    vec3 baseColor = vColor;
    if (vLayer >= 0.0)
    {
        vec3 face = normalize(vNormal);
        vec3 right = normalize(vTangent);
        float side = dot(face, N) < 0.0 ? -1.0 : 1.0;       // 뒷면을 보고 있으면 뒤집는다
        N = normalize(right * texNormal.x + cross(face, right) * texNormal.y + face * texNormal.z) * side;
        baseColor *= texColor;
    }
    baseColor = mix(baseColor, vTint.rgb, vTint.a);

    gAlbedo = vec4(baseColor, 1.0);
    gNormal = GBufPackNormal(N, GM_OPAQUE, 0.0);
    gDepth  = GBufEncodeDepth(vViewZ);
}