#version 430 core

layout (location = 0) in vec3 position;
layout (location = 1) in vec4 color;

uniform mat4 mvp = mat4(1.0);

out vec4 vertexColor;

void main()
{
    gl_Position = mvp * vec4(position, 1.0);
    vertexColor = color;
}