#version 430 core

// =====================================================================
//  StructureInstanced.vert — 놓인 조각을 한꺼번에 그리는 버텍스 셰이더
//
//  StructureCull.comp 가 고른 조각만 그린다. 조각 하나가 두 번 나올 수 있다
//    - 몸체 : 종류별 메시
//    - 기초 : 몸체 밑에서 땅까지 늘인 상자 (visible 값의 맨 위 비트)
// =====================================================================

#include "inc_structure.glsl"

// ── per-vertex (PieceMeshBuilder 레이아웃, stride 15 float) ─────
layout(location = 0) in vec3 aPosition;     // 메시 좌표. 몸체는 윗면이 z = 0, 기초 상자는 -1 ~ 1
layout(location = 1) in vec3 aColor;        // 텍스처에 곱하는 색
layout(location = 2) in vec3 aNormal;       // 바깥쪽
layout(location = 3) in vec3 aTangent;      // 텍스처의 가로 방향
layout(location = 4) in vec3 aMaterial;     // x = 재질 번호 (음수 = 텍스처 없음), yz = 텍스처를 미는 거리 (m)

// ── per-instance (visible 버퍼, divisor 1) ──────────────────────
layout(location = 5) in uint aVisible;      // 조각 번호 | 기초이면 맨 위 비트

const uint FOUNDATION_BIT = 0x80000000u;    // StructureCull.comp 와 같게

// ── 구조체 (std430. C# 의 StructureInstanceBuffer, StructureRenderer 와 같게) ──
struct PieceInstance        // 32 B
{
    vec4 place;             // xy = 존 원점 기준 중심, z = 윗면 높이, w = 기초 바닥 높이
    vec4 turn;              // x = cos, y = sin, z = 모델 번호 (음수 = 빈 자리), w = 존 자리 번호
};

struct ZoneSlot             // 144 B
{
    mat4 viewProj;          // 투영 x 뷰 x 존 원점 이동
    vec4 planes[4];         // 존 원점 기준 프러스텀 평면 (좌, 우, 하, 상). xyz = 안쪽 법선, w = 오프셋
    vec4 eye;               // xyz = 존 원점 기준 카메라 자리, w = 그리는가 (0, 1)
};

struct PieceModel           // 32 B
{
    vec4 size;              // x = 가로 절반, y = 세로 절반, z = 몸체 높이, w = 기초에 입힐 재질 번호
    vec4 bounds;            // x = 메시의 수평 반지름 (처마 포함), y = 텍스처의 세로 기준이 월드 높이인가 (0, 1)
};

layout(std430, binding = 0) readonly buffer Instances { PieceInstance instances[]; };
layout(std430, binding = 2) readonly buffer Zones     { ZoneSlot      zones[];     };
layout(std430, binding = 3) readonly buffer Models    { PieceModel    models[];    };

uniform int  uMarked = -1;                  // 색을 입힐 첫 조각 번호 (지울 조각, 건물이면 첫 부재). 없으면 -1
uniform int  uMarkedCount = 0;              // 거기서부터 이어진 수
uniform vec4 uMarkTint = vec4(0.0);         // 그 색, a = 섞는 비율

out vec3 vWorldPos;                         // 존 원점 기준 위치 (화면 미분용)
out vec3 vColor;
out vec3 vNormal;
out vec3 vTangent;
out vec2 vTexCoord;
out float vViewZ;                           // 뷰 공간 깊이
flat out float vLayer;                      // 재질 번호
flat out vec4 vTint;

void main()
{
    uint index = aVisible & ~FOUNDATION_BIT;
    bool isFoundation = (aVisible & FOUNDATION_BIT) != 0u;
    PieceInstance piece = instances[index];
    PieceModel model = models[int(piece.turn.z)];
    float topZ = piece.place.z;

    // 몸체는 윗면에, 기초는 몸체 밑과 땅 사이에 늘여서 놓는다
    vec3 scale = vec3(1.0);
    float z = topZ;
    vLayer = aMaterial.x;
    if (isFoundation)
    {
        float bodyBottom = topZ - model.size.z;
        scale = vec3(model.size.xy, (bodyBottom - piece.place.w) * 0.5);
        z = (bodyBottom + piece.place.w) * 0.5;
        vLayer = model.size.w;
    }
    vec3 meters = aPosition * scale;

    // 텍스처의 세로 기준: 담장은 월드 높이, 나머지는 조각의 윗면. 반복 한 번 안으로 줄여 정밀도를 지킨다 (무늬는 같다)
    float height = model.bounds.y > 0.5 ? z : z - topZ;
    height -= STRUCTURE_TEXTURE_SIZE * round(height / STRUCTURE_TEXTURE_SIZE);
    vTexCoord = StructureTexCoord(meters + vec3(0.0, 0.0, height), aNormal, aTangent, aMaterial.yz);

    // 수직축 회전 (위에서 볼 때 반시계). 충돌(StructureStore)과 같은 방향이어야 한다
    mat3 turn = mat3(piece.turn.x, piece.turn.y, 0.0,
                    -piece.turn.y, piece.turn.x, 0.0,
                     0.0,          0.0,          1.0);
    vColor = aColor;
    vNormal = turn * aNormal;
    vTangent = turn * aTangent;
    vTint = int(index) >= uMarked && int(index) < uMarked + uMarkedCount ? uMarkTint : vec4(0.0);

    vWorldPos = turn * meters + vec3(piece.place.xy, z);
    gl_Position = zones[int(piece.turn.w)].viewProj * vec4(vWorldPos, 1.0);
    vViewZ = gl_Position.w;
}