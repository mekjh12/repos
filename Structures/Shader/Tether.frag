#version 430 core

// =====================================================================
//  Tether.frag — 가축을 매어 두는 말뚝과 줄, 말 등의 짐 (불투명) → G버퍼
//  조명은 디퍼드 셰이더가 한다 (레이아웃은 inc_gbuffer.glsl)
// =====================================================================

#include "./../../Shader/DeferredShader/inc_gbuffer.glsl"

in vec3 vNormal;
in vec3 vColor;
in float vViewZ;

layout(location = 0) out vec4  gAlbedo;
layout(location = 1) out vec4  gNormal;
layout(location = 2) out float gDepth;

void main()
{
    gAlbedo = vec4(vColor, 1.0);
    gNormal = GBufPackNormal(normalize(vNormal), GM_OPAQUE, 0.0);
    gDepth  = GBufEncodeDepth(vViewZ);
}
