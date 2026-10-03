#version 430

layout(location = 0) in vec3 aPos;  // 0~1 범위 (쿼드 패치 정점)

out vec2 vUV;

void main()
{
    gl_Position = vec4(aPos.xy, 0.0, 1.0);
    vUV = aPos.xy;
}
