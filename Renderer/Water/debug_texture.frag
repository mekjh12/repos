#version 450 core
layout(location = 0) out vec4 fragColor;

in vec2 vUV;

layout(binding = 0) uniform sampler2D uTex;
uniform float uAlpha = 1.0;   // 투명도 조절용 (선택)

void main()
{
    fragColor = vec4(texture(uTex, vUV).rgb, uAlpha);
}