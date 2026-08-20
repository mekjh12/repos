#version 450 core
layout(location = 0) out vec4 fragColor;

in vec2 vTexCoord;
in vec4 vClipSpacePos;

layout(binding = 0) uniform sampler2D uReflectionTex; // Unit 0: 반사

void main()
{
    // NDC → 스크린 UV
    vec2 ndc      = vClipSpacePos.xy / vClipSpacePos.w;
    vec2 screenUV = ndc * 0.5 + 0.5;
    // 반사는 Y축 반전
    vec2 reflUV = vec2(screenUV.x, 1.0 - screenUV.y);
    fragColor = texture(uReflectionTex, reflUV);
}