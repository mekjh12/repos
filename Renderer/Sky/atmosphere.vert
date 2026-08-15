#version 430 core

layout(location = 0) in vec3 position;
layout(location = 1) in vec2 texCoord;

uniform mat4 mvp;
uniform vec3 u_CameraPos;

out vec3 v_RayDir;
out vec2 v_TexCoord;

void main()
{
    // 스카이돔 버텍스 방향 = 시선 방향
    v_RayDir    = normalize(position);
    v_TexCoord  = texCoord;
    gl_Position = mvp * vec4(position, 1.0);
}