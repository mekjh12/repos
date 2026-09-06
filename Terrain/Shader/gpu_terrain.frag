#version 460 core

in TES_OUT {
    vec2  texCoord;
    vec3  worldPos;
    float height;
} fs_in;

out vec4 fragColor;

uniform float uHeightScale;

void main()
{
    // 높이 기반 단순 컬러 (디버깅용)
    float t = clamp(fs_in.height / uHeightScale, 0.0, 1.0);
    vec3 col = mix(vec3(0.2, 0.5, 0.1), vec3(0.8, 0.8, 0.8), t);
    fragColor = vec4(col, 1.0);
}