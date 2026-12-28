#version 430 core

// =====================================================================
//  Tether.vert — 가축을 매어 두는 말뚝과 줄
//  꼭짓점은 CPU 가 카메라 기준으로 만든다 (TetherRenderer). 원점에서 멀어도 가는 줄이 떨리지 않는다
// =====================================================================

layout(location = 0) in vec3 aPosition;     // 카메라에서의 자리 (월드 축, m)
layout(location = 1) in vec3 aNormal;       // 법선 (월드)
layout(location = 2) in vec3 aColor;        // 색 (감마)

uniform mat4 uViewProj = mat4(1.0);         // 카메라의 자리를 뺀 뷰-투영 행렬

out vec3 vNormal;
out vec3 vColor;
out float vViewZ;                           // 뷰 공간 깊이

void main()
{
    gl_Position = uViewProj * vec4(aPosition, 1.0);
    vNormal = aNormal;
    vColor = aColor;
    vViewZ = gl_Position.w;
}
