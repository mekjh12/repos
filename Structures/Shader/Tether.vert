#version 430 core

// =====================================================================
//  Tether.vert — 가축을 매어 두는 말뚝과 줄, 말 등의 짐
//  말뚝과 줄의 꼭짓점은 CPU 가 카메라 기준으로 만든다 (TetherRenderer). 원점에서 멀어도 가는 줄이 떨리지 않는다
//  짐은 짐의 좌표로 담아 두고 uModel 로 말의 등에 옮긴다 (PackLoadMesh)
// =====================================================================

layout(location = 0) in vec3 aPosition;     // 카메라에서의 자리 (월드 축, m). 짐은 등에서의 자리
layout(location = 1) in vec3 aNormal;       // 법선
layout(location = 2) in vec3 aColor;        // 색 (감마). 재질이 있으면 그림의 색에 곱한다
layout(location = 3) in vec3 aTexture;      // xy 텍스처 좌표, z 재질 번호 (음수 = 그림 없음)

uniform mat4 uViewProj = mat4(1.0);         // 카메라의 자리를 뺀 뷰-투영 행렬
uniform mat4 uModel = mat4(1.0);            // 꼭짓점 -> 카메라 기준의 자리

out vec3 vNormal;
out vec3 vColor;
out vec3 vPosition;                         // 카메라에서의 자리
out vec2 vTexCoord;
flat out float vLayer;                      // 재질 번호
out float vViewZ;                           // 뷰 공간 깊이

void main()
{
    vec4 position = uModel * vec4(aPosition, 1.0);
    gl_Position = uViewProj * position;
    vPosition = position.xyz;
    vTexCoord = aTexture.xy;
    vLayer = aTexture.z;
    vNormal = mat3(uModel) * aNormal;
    vColor = aColor;
    vViewZ = gl_Position.w;
}
