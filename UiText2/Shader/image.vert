#version 420

in vec2 in_position;   // NDC 위치
in vec2 in_uv;         // 텍스처 좌표 (위쪽이 v=0)

out vec2 uv;

void main(void)
{
    uv = in_uv;
    gl_Position = vec4(in_position, 0.0, 1.0);
}