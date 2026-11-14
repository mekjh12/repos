#version 430 core

// =====================================================================
//  TreeImpostorBake.frag — 나무 임포스터 굽기
//
//  location 0 : 조명 없는 기본색, a = 1 (잎은 알파 테스트로 discard)
//  location 1 : 모델 공간 법선 × 0.5 + 0.5 (뒷면이면 뒤집음), a = 깊이 0~1
// =====================================================================

in vec3  vNormal;
in vec2  vTexCoord;
in float vDepth;

layout(binding = 0) uniform sampler2D uTex;   // 텍스처 유닛 0 (줄기 / 잎)

uniform int   uHasTex;          // 0 = 텍스처 없음 → 단색
uniform int   uLeafPass;
uniform float uAlphaCutoff;

layout(location = 0) out vec4 outAlbedo;
layout(location = 1) out vec4 outNormalDepth;

void main()
{
    vec4 c;
    if (uHasTex == 1)
        c = texture(uTex, vTexCoord);
    else
        c = uLeafPass == 1 ? vec4(0.18, 0.52, 0.12, 1.0) : vec4(0.45, 0.30, 0.15, 1.0);   // 숲 셰이더와 같은 단색

    if (uLeafPass == 1 && c.a < uAlphaCutoff) discard;

    vec3 n = normalize(vNormal);
    if (!gl_FrontFacing) n = -n;          // 잎 뒷면: 카메라 쪽 법선

    outAlbedo      = vec4(c.rgb, 1.0);
    outNormalDepth = vec4(n * 0.5 + 0.5, vDepth);
}
