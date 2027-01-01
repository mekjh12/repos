#version 430 core

// =====================================================================
//  StructureInstanced.vert — 놓인 조각을 한꺼번에 그리는 버텍스 셰이더
//
//  StructureCull.comp 가 고른 조각만 그린다. 조각 하나가 두 번 나올 수 있다
//    - 몸체 : 종류별 메시
//    - 기초 : 몸체 밑에서 땅까지 늘인 상자 (visible 값의 맨 위 비트)
// =====================================================================

#include "inc_structure.glsl"
#include "inc_structure_ground.glsl"
#include "inc_structure_look.glsl"
#include "inc_structure_door.glsl"

// ── per-vertex (PieceMesher 레이아웃, stride 18 float) ─────
layout(location = 0) in vec3 aPosition;     // 메시 좌표. 몸체는 윗면이 z = 0, 기초 상자는 -1 ~ 1
layout(location = 1) in vec3 aColor;        // 텍스처에 곱하는 색
layout(location = 2) in vec3 aNormal;       // 바깥쪽
layout(location = 3) in vec3 aTangent;      // 텍스처의 가로 방향
layout(location = 4) in vec3 aMaterial;     // x = 재질 번호 (음수 = 텍스처 없음), yz = 텍스처를 미는 거리 (m)

// ── per-instance (visible 버퍼, divisor 1) ──────────────────────
layout(location = 5) in uint aVisible;      // 조각 번호 | LOD << LOD_SHIFT | 기초이면 맨 위 비트

const uint FOUNDATION_BIT = 0x80000000u;    // StructureCull.comp 와 같게
const uint LOD_SHIFT      = 29u;            // StructureCull.comp 와 같게

// ── 구조체 (std430. C# 의 StructureInstanceBuffer, StructureRenderer 와 같게) ──
struct PieceInstance        // 48 B
{
    vec4 place;             // xy = 존 원점 기준 중심, z = 윗면 높이, w = 기초 바닥 높이
    vec4 turn;              // x = cos, y = sin, z = 모델 번호와 이은 수 (음수 = 빈 자리), w = 존 자리 번호 (12비트)와 건물의 겉모습 (GetLook)
    vec4 lift;              // x = 거친 땅까지 옮기는 거리, yz = 묶음의 자리 (존 원점 기준. 바위는 기울기), w = 거친 땅에서 기초를 더 내리는 깊이
};

struct ZoneSlot             // 144 B
{
    mat4 viewProj;          // 투영 x 뷰 x 존 원점 이동
    vec4 planes[4];         // 존 원점 기준 프러스텀 평면 (좌, 우, 하, 상). xyz = 안쪽 법선, w = 오프셋
    vec4 eye;               // xyz = 존 원점 기준 카메라 자리, w = 0 이면 그리지 않는다, 아니면 1 + 존의 로딩 페이드
};

struct PieceModel           // 80 B
{
    vec4 size;              // x = 가로 절반, y = 세로 절반, z = 몸체 높이, w = 기초에 입힐 재질 번호
    vec4 bounds;            // x = 메시의 수평 반지름 (처마 포함), y = 텍스처의 세로 기준이 월드 높이인가 (0, 1), z = LOD2 에서 다음으로 갈 때 없어지는 세부의 크기 (m), w = 바위인가 (0, 1)
    vec4 lod;               // xy = LOD0, LOD1 에서 다음으로 갈 때 없어지는 세부의 크기 (m), z = 나무 면, w = 그 밖의 면의 깊이 순서 (GetDepthOrder)
    vec4 boxMin;            // 쓰지 않는다 (StructureCull.comp)
    vec4 boxMax;            // 쓰지 않는다
};

// turn.z 를 푼다: 모델 번호 7비트, 가로로 이은 수 - 1 이 9비트, 세로로 이은 수 - 1. (StructureInstanceBuffer.PackModel)
int GetModel(float code)  { return int(code) & 127; }
int GetSlot(float code)   { return int(code) & 4095; }       // turn.w 의 존 자리 번호 (StructureInstanceBuffer.PackSlot)
int GetLook(float code)   { return int(code) >> 12; }        // turn.w 의 겉모습 번호 (Building.Look). 0 = 색을 바꾸지 않는다
ivec2 GetCount(float code) { return ivec2((int(code) >> 7) & 511, int(code) >> 16) + 1; }

// 바위의 크기 (배). 바위는 겉모습 대신 크기(%)를 담는다. 나머지는 언제나 1 (StructureInstanceBuffer.PackSlot)
float GetScale(PieceInstance piece, PieceModel model) { return model.bounds.w > 0.5 ? float(int(piece.turn.w) >> 12) * 0.01 : 1.0; }
// 땅을 따라 기운 정도 (월드 x, y 로 1 m 갈 때 오르는 높이). 바위는 묶음의 자리 대신 이것을 담는다 (StructureInstanceBuffer.GetPieceLift)
vec2 GetTilt(PieceInstance piece, PieceModel model)   { return model.bounds.w > 0.5 ? piece.lift.yz : vec2(0.0); }
// 묶음의 자리 (존 원점 기준). 바위는 제 자리
vec2 GetAnchor(PieceInstance piece, PieceModel model) { return model.bounds.w > 0.5 ? piece.place.xy : piece.lift.yz; }

layout(std430, binding = 0) readonly buffer Instances { PieceInstance instances[]; };
layout(std430, binding = 2) readonly buffer Zones     { ZoneSlot      zones[];     };
layout(std430, binding = 3) readonly buffer Models    { PieceModel    models[];    };
layout(std430, binding = 5) readonly buffer Doors     { float         doors[];     };    // 조각마다 문이 열린 정도 (0 = 닫힘, 1 = 활짝)

uniform int  uMarked = -1;                  // 색을 입힐 첫 조각 번호 (지울 조각, 건물이면 첫 부재). 없으면 -1
uniform int  uMarkedCount = 0;              // 거기서부터 이어진 수
uniform vec4 uMarkTint = vec4(0.0);         // 그 색, a = 섞는 비율
uniform int  uShowLod = 0;                  // 1 이면 LOD 마다 색을 입힌다 (확인용). 0 초록, 1 노랑, 2 빨강, 3 보라, 기초 파랑

out vec3 vWorldPos;                         // 존 원점 기준 위치 (화면 미분용)
out vec3 vColor;
out vec3 vNormal;
out vec3 vTangent;
out vec2 vTexCoord;
out vec3 vToEye;                            // 표면에서 눈까지 (m)
out float vViewZ;                           // 뷰 공간 깊이
flat out float vLayer;                      // 재질 번호
flat out vec4 vTint;

// 멀리서는 깊이의 눈금이 얇은 부재의 간격보다 굵어진다 (NEAR 0.1 m 이면 300 m 에서 약 5 cm).
// 겹쳐 붙은 면끼리 다투지 않게 눈금 몇 칸만큼 순서를 준다. 가까이에서는 1 mm 도 안 되므로 모양이 바뀌지 않는다
const float DEPTH_STEP       = 5.0e-7;      // 순서 하나의 크기 (NDC). 깊이 눈금(2^-24)의 네 배쯤
const float LAYER_WOOD       = 4.0;         // KoreaPieceBuilder.MATERIALS 의 순서
const float LAYER_GATE_PLANK = 6.0;
const float LAYER_ROOF_TILE  = 8.0;         // 여기부터 볏짚까지 지붕의 겉면
const float LAYER_THATCH     = 10.0;
const float LAYER_RED_WOOD   = 17.0;        // 여기부터 빗살창(20)까지 궁의 나무
const float LAYER_LATTICE    = 20.0;

// 앞에서부터: 지붕의 겉면과 벽의 나무 뼈대 (1) -> 회벽, 바닥 (0) -> 처마 밑과 지붕 속의 나무 (-1)
float GetDepthOrder(float layer, vec2 order)
{
    if (aNormal.z < -0.3) return -1.0;
    if (layer == LAYER_WOOD || layer == LAYER_GATE_PLANK || (layer >= LAYER_RED_WOOD && layer <= LAYER_LATTICE)) return order.x;
    return layer >= LAYER_ROOF_TILE && layer <= LAYER_THATCH ? 1.0 : order.y;
}

void main()
{
    uint index = aVisible & ((1u << LOD_SHIFT) - 1u);
    bool isFoundation = (aVisible & FOUNDATION_BIT) != 0u;
    PieceInstance piece = instances[index];
    PieceModel model = models[GetModel(piece.turn.z)];
    ZoneSlot zone = zones[GetSlot(piece.turn.w)];

    // 지형이 거친 높이로 그려지는 만큼 옮긴다 (StructureCull.comp 와 같게)
    float low = 1.0 - GetHighWeight(GetAnchor(piece, model), zone.eye.xy, zone.eye.w - 1.0);
    piece.place.zw += piece.lift.x * low;
    if (isFoundation) piece.place.w -= piece.lift.w * low;
    float topZ = piece.place.z;

    // 몸체는 윗면에, 기초는 몸체 밑과 땅 사이에 늘여서 놓는다
    vec3 scale = vec3(GetScale(piece, model));
    float z = topZ;
    vLayer = aMaterial.x;
    if (isFoundation)
    {
        float bodyBottom = topZ - model.size.z;
        scale = vec3(model.size.xy, (bodyBottom - piece.place.w) * 0.5);
        z = (bodyBottom + piece.place.w) * 0.5;
        vLayer = model.size.w;
    }
    scale.xy *= vec2(GetCount(piece.turn.z));       // 이어 붙인 만큼 늘인다
    vec3 meters = aPosition * scale;

    // 텍스처의 세로 기준: 담장은 월드 높이, 나머지는 조각의 윗면. 반복 한 번 안으로 줄여 정밀도를 지킨다 (무늬는 같다)
    float height = model.bounds.y > 0.5 ? z : z - topZ;
    height -= STRUCTURE_TEXTURE_SIZE * round(height / STRUCTURE_TEXTURE_SIZE);
    vTexCoord = StructureTexCoord(meters + vec3(0.0, 0.0, height), aNormal, aTangent, aMaterial.yz);

    // 수직축 회전 (위에서 볼 때 반시계). 충돌(StructureStore)과 같은 방향이어야 한다
    mat3 turn = mat3(piece.turn.x, piece.turn.y, 0.0,
                    -piece.turn.y, piece.turn.x, 0.0,
                     0.0,          0.0,          1.0);
    vColor = aColor * GetLookTint(vLayer, GetLook(piece.turn.w));
    float open = isFoundation ? 0.0 : doors[index];
    vNormal = turn * SwingDirection(aNormal, open);
    vTangent = turn * SwingDirection(aTangent, open);
    vTint = int(index) >= uMarked && int(index) < uMarked + uMarkedCount ? uMarkTint : vec4(0.0);
    if (uShowLod != 0 && vTint.a == 0.0)
    {
        uint lod = (aVisible >> LOD_SHIFT) & 3u;
        vec3 lodColor = isFoundation ? vec3(0.2, 0.4, 1.0) : lod == 0u ? vec3(0.1, 1.0, 0.2) : lod == 1u ? vec3(1.0, 0.9, 0.1) : lod == 2u ? vec3(1.0, 0.15, 0.1) : vec3(0.7, 0.2, 1.0);
        vTint = vec4(lodColor, 0.5);
    }

    vWorldPos = turn * SwingPosition(meters, open);
    vec2 tilt = GetTilt(piece, model);
    vWorldPos.z += dot(tilt, vWorldPos.xy);
    vNormal.xy -= tilt * vNormal.z;
    vWorldPos += vec3(piece.place.xy, z);
    vToEye = zone.eye.xyz - vWorldPos;
    gl_Position = zone.viewProj * vec4(vWorldPos, 1.0);
    vViewZ = gl_Position.w;
    gl_Position.z -= GetDepthOrder(aMaterial.x, model.lod.zw) * DEPTH_STEP * gl_Position.w;
}