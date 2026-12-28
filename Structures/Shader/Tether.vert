#version 430 core

// =====================================================================
//  Tether.vert — 가축을 매어 두는 말뚝과 줄, 말 등의 짐
//  말뚝과 줄의 꼭짓점은 CPU 가 카메라 기준으로 만든다 (TetherRenderer). 원점에서 멀어도 가는 줄이 떨리지 않는다
//  짐은 짐의 좌표로 담아 두고 uModel 로 말의 등에 옮긴다 (PackLoadMesh)
// =====================================================================

layout(location = 0) in vec3 aPosition;     // 카메라에서의 자리 (월드 축, m). 짐은 등에서의 자리
layout(location = 1) in vec3 aNormal;       // 법선
layout(location = 2) in vec3 aColor;        // 색 (감마)

uniform mat4 uViewProj = mat4(1.0);         // 카메라의 자리를 뺀 뷰-투영 행렬
uniform mat4 uModel = mat4(1.0);            // 꼭짓점 -> 카메라 기준의 자리

out vec3 vNormal;
out vec3 vColor;
out float vViewZ;                           // 뷰 공간 깊이

void main()
{
    gl_Position = uViewProj * (uModel * vec4(aPosition, 1.0));
    vNormal = mat3(uModel) * aNormal;
    vColor = aColor;
    vViewZ = gl_Position.w;
}
