#version 430 core

// =====================================================================
//  Structure.vert — 구조물 하나를 유니폼으로 그리는 버텍스 셰이더
//  놓일 자리 미리보기와 모서리 막대에 쓴다. 놓인 조각은 StructureInstanced.vert 가 한꺼번에 그린다
// =====================================================================

#include "inc_structure.glsl"
#include "inc_structure_door.glsl"

// ── per-vertex (PieceMeshBuilder 레이아웃, stride 18 float) ─────
layout(location = 0) in vec3 aPosition;     // 메시 좌표. 윗면이 z = 0
layout(location = 1) in vec3 aColor;        // 텍스처에 곱하는 색
layout(location = 2) in vec3 aNormal;       // 바깥쪽
layout(location = 3) in vec3 aTangent;      // 텍스처의 가로 방향
layout(location = 4) in vec3 aMaterial;     // x = 재질 번호 (음수 = 텍스처 없음), yz = 텍스처를 미는 거리 (m)

uniform mat4  uViewProj;                    // 투영 x 뷰 x 존 원점 이동
uniform mat4  uModel;                       // 존 원점 기준
uniform vec4  uTextureSpace = vec4(1.0, 1.0, 1.0, 0.0);     // xyz = 메시 좌표를 미터로 바꾸는 배율, w = 세로 기준에서 메시 원점까지의 높이 (m)
uniform float uLayerOverride = -1.0;        // 0 이상이면 꼭짓점의 재질 번호 대신 쓴다 (기초)
uniform vec3  uEye = vec3(0.0);             // 존 원점 기준 카메라 자리
uniform vec4  uTint = vec4(0.0);            // 섞을 색, a = 섞는 비율
uniform float uDoorOpen = 0.0;              // 문이 열린 정도 (0 = 닫힘, 1 = 활짝)

out vec3 vWorldPos;                         // 존 원점 기준 위치 (화면 미분용)
out vec3 vColor;
out vec3 vNormal;
out vec3 vTangent;
out vec2 vTexCoord;
out vec3 vToEye;                            // 표면에서 눈까지 (m)
out float vViewZ;                           // 뷰 공간 깊이
flat out float vLayer;                      // 재질 번호
flat out vec4 vTint;

void main()
{
    vec3 meters = aPosition * uTextureSpace.xyz + vec3(0.0, 0.0, uTextureSpace.w);
    vTexCoord = StructureTexCoord(meters, aNormal, aTangent, aMaterial.yz);
    vLayer = uLayerOverride >= 0.0 ? uLayerOverride : aMaterial.x;

    vColor = aColor;
    vNormal = mat3(uModel) * SwingDirection(aNormal, uDoorOpen);
    vTangent = mat3(uModel) * SwingDirection(aTangent, uDoorOpen);
    vTint = uTint;

    vec4 world = uModel * vec4(SwingPosition(aPosition, uDoorOpen), 1.0);
    vWorldPos = world.xyz;
    vToEye = uEye - vWorldPos;
    gl_Position = uViewProj * world;
    vViewZ = gl_Position.w;
}