#version 430 core

// =====================================================================
//  Structure.vert — 구조물 버텍스 셰이더
//
//  꼭짓점에 UV 를 두지 않고 미터 단위 위치에서 구한다. 한 변 TEXTURE_SIZE 미터마다 반복된다
//    - 가로 = 접선 방향, 세로 = 위에서 아래로
//    - 가로는 조각의 가운데, 세로는 uTextureSpace.w 가 정한 높이가 기준이다
//    - 늘여 그리는 기초도 미터로 바꾼 뒤에 구하므로 무늬의 크기가 같다
//    - aMaterial 의 뒤 두 값만큼 민다 (휜 지붕의 기와 줄을 잇는 데 쓴다)
// =====================================================================

// ── per-vertex (PieceMeshBuilder 레이아웃, stride 15 float) ─────
layout(location = 0) in vec3 aPosition;     // 메시 좌표. 윗면이 z = 0
layout(location = 1) in vec3 aColor;        // 텍스처에 곱하는 색
layout(location = 2) in vec3 aNormal;       // 바깥쪽
layout(location = 3) in vec3 aTangent;      // 텍스처의 가로 방향
layout(location = 4) in vec3 aMaterial;     // x = 재질 번호 (음수 = 텍스처 없음), yz = 텍스처를 미는 거리 (m)

uniform mat4  uViewProj;                    // 투영 x 뷰 x 존 원점 이동
uniform mat4  uModel;                       // 존 원점 기준
uniform vec4  uTextureSpace = vec4(1.0, 1.0, 1.0, 0.0);     // xyz = 메시 좌표를 미터로 바꾸는 배율, w = 세로 기준에서 메시 원점까지의 높이 (m)
uniform float uLayerOverride = -1.0;        // 0 이상이면 꼭짓점의 재질 번호 대신 쓴다 (기초)

out vec3 vWorldPos;                         // 존 원점 기준 위치 (화면 미분용)
out vec3 vColor;
out vec3 vNormal;
out vec3 vTangent;
out vec2 vTexCoord;
out float vViewZ;                           // 뷰 공간 깊이
flat out float vLayer;                      // 재질 번호

const float TEXTURE_SIZE = 2.4;             // 텍스처 한 변의 실제 길이 (m). StructureShader.cs 와 같아야 한다

void main()
{
    vec3 meters = aPosition * uTextureSpace.xyz + vec3(0.0, 0.0, uTextureSpace.w);
    vec3 up = cross(aNormal, aTangent);
    vTexCoord = (vec2(dot(meters, aTangent), -dot(meters, up)) + aMaterial.yz) / TEXTURE_SIZE;
    vLayer = uLayerOverride >= 0.0 ? uLayerOverride : aMaterial.x;

    vColor = aColor;
    vNormal = mat3(uModel) * aNormal;
    vTangent = mat3(uModel) * aTangent;

    vec4 world = uModel * vec4(aPosition, 1.0);
    vWorldPos = world.xyz;
    gl_Position = uViewProj * world;
    vViewZ = gl_Position.w;
}