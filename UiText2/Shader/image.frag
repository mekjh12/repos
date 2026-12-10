#version 420

uniform sampler2D image;
uniform vec4 tint = vec4(1.0);

in vec2 uv;
out vec4 out_color;

void main(void)
{
    out_color = texture(image, uv) * tint;
}