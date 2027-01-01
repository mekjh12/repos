#version 430 core

// =====================================================================
//  StructureDepth.vert — 놓인 조각의 깊이만 그리는 버텍스 셰이더 (HiZ, 섀도맵)
//
//  StructureCull.comp 가 고른 조각을 StructureInstanced.vert 와 똑같은 자리에 놓는다.
//  자리가 다르면 화면에 보이는 틈이 HiZ 에서 막혀 그 뒤의 것이 사라진다. 한쪽을 바꾸면 함께 바꾼다
// =====================================================================

#include "inc_structure_ground.glsl"
#include "inc_structure_door.glsl"

layout(location = 0) in vec3 aPosition;     // 메시 좌표. 몸체는 윗면이 z = 0, 기초 상자는 -1 ~ 1
layout(location = 5) in uint aVisible;      // 조각 번호 | LOD << LOD_SHIFT | 기초이면 맨 위 비트

const uint FOUNDATION_BIT = 0x80000000u;    // StructureCull.comp 와 같게
const uint LOD_SHIFT      = 29u;            // StructureCull.comp 와 같게

// ── 구조체 (StructureInstanced.vert 와 같게) ──
struct PieceInstance        // 48 B
{
    vec4 place;             // xy = 존 원점 기준 중심, z = 윗면 높이, w = 기초 바닥 높이
    vec4 turn;              // x = cos, y = sin, z = 모델 번호와 이은 수, w = 존 자리 번호 (12비트)와 건물의 겉모습
    vec4 lift;              // x = 거친 땅까지 옮기는 거리, yz = 묶음의 자리 (존 원점 기준. 바위는 기울기), w = 거친 땅에서 기초를 더 내리는 깊이
};

struct ZoneSlot             // 144 B
{
    mat4 viewProj;          // 투영 x 뷰 x 존 원점 이동
    vec4 planes[4];         // 쓰지 않는다
    vec4 eye;               // xyz = 존 원점 기준 카메라 자리, w = 1 + 존의 로딩 페이드
};

struct PieceModel           // 80 B
{
    vec4 size;              // x = 가로 절반, y = 세로 절반, z = 몸체 높이, w = 쓰지 않는다
    vec4 bounds;            // w = 바위인가 (0, 1). 나머지는 쓰지 않는다
    vec4 lod;               // 쓰지 않는다
    vec4 boxMin;            // 쓰지 않는다 (StructureCull.comp)
    vec4 boxMax;            // 쓰지 않는다
};

int GetModel(float code)   { return int(code) & 127; }
int GetSlot(float code)    { return int(code) & 4095; }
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
layout(std430, binding = 5) readonly buffer Doors     { float         doors[];     };    // 조각마다 문이 열린 정도

out float vViewZ;           // 뷰 공간 깊이 (m). 섀도맵에서는 쓰지 않는다

void main()
{
    uint index = aVisible & ((1u << LOD_SHIFT) - 1u);
    PieceInstance piece = instances[index];
    PieceModel model = models[GetModel(piece.turn.z)];
    ZoneSlot zone = zones[GetSlot(piece.turn.w)];
    bool isFoundation = (aVisible & FOUNDATION_BIT) != 0u;

    // 지형이 거친 높이로 그려지는 만큼 옮긴다
    float low = 1.0 - GetHighWeight(GetAnchor(piece, model), zone.eye.xy, zone.eye.w - 1.0);
    piece.place.zw += piece.lift.x * low;
    if (isFoundation) piece.place.w -= piece.lift.w * low;

    // 몸체는 윗면에, 기초는 몸체 밑과 땅 사이에 늘여서 놓는다
    vec3 scale = vec3(GetScale(piece, model));
    float z = piece.place.z;
    if (isFoundation)
    {
        float bodyBottom = piece.place.z - model.size.z;
        scale = vec3(model.size.xy, (bodyBottom - piece.place.w) * 0.5);
        z = (bodyBottom + piece.place.w) * 0.5;
    }
    scale.xy *= vec2(GetCount(piece.turn.z));
    vec3 meters = SwingPosition(aPosition * scale, isFoundation ? 0.0 : doors[index]);

    vec2 turned = vec2(piece.turn.x * meters.x - piece.turn.y * meters.y,
                       piece.turn.y * meters.x + piece.turn.x * meters.y);
    gl_Position = zone.viewProj * vec4(turned + piece.place.xy, meters.z + z + dot(GetTilt(piece, model), turned), 1.0);
    vViewZ = gl_Position.w;
}