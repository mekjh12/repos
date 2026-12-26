#version 450 core

#include "./../GpuShader/inc_camera.glsl"
#include "./../Plant/inc_plant.glsl"

// ══════════════════════════════════════════════════════════════
//  plant.vert — 고른 포기를 제자리에 놓는다. 메시는 PlantMeshBuilder 가 만든다
// ══════════════════════════════════════════════════════════════

layout(location = 0) in vec3 aPosition;     // 메시 좌표 (m). 뿌리가 z = 0
layout(location = 1) in vec3 aNormal;       // 잎의 법선
layout(location = 2) in vec4 aParam;        // x = 뿌리에서 끝까지의 비율, y = 밝기, z = 부분 (0 잎, 1 대, 2 이삭), w = 잎마다의 난수
layout(location = 3) in uint aVisible;      // 포기 번호 (divisor 1)

layout(std430, binding = 12) readonly buffer Plants { Plant     plants[]; };
layout(std430, binding = 13) readonly buffer Cells  { PlantCell cells[];  };

uniform vec3 uCenter;                       // 캐릭터 (월드)

out vec3 vWorldPos;
out vec3 vNormal;
out vec4 vParam;
out float vDry;
out float vViewDepth;

void main()
{
    Plant plant = plants[aVisible];
    PlantLook look = UnpackPlantLook(plant.look);
    vec3 root = vec3(cells[aVisible / PLANT_CELL_CAPACITY].bounds.xy + unpackUnorm2x16(plant.place) * PLANT_CELL_SIZE, plant.height);

    float eyeDistance = distance(root, cameraPos);
    vec2  size = GetPlantSize(GetPlantHash(plant.place), distance(root.xy, uCenter.xy), eyeDistance) * look.scale;
    size.y *= smoothstep(0.5, 1.6, distance(cameraPos, root + vec3(0.0, 0.0, look.scale)));     // 카메라를 덮는 포기는 줄인다

    float c = cos(look.yaw), s = sin(look.yaw);
    vec3 p = aPosition * vec3(size.x, size.x, size.y);
    p.xy = vec2(c * p.x - s * p.y, s * p.x + c * p.y);
    p.z += dot(unpackSnorm2x16(plant.slope) * 2.0, p.xy) * mix(1.0, 0.4, aParam.x);             // 뿌리는 땅의 기울기를 따르고 끝은 덜 따른다

    vWorldPos  = root + p;
    vNormal    = vec3(c * aNormal.x - s * aNormal.y, s * aNormal.x + c * aNormal.y, aNormal.z);
    vParam     = aParam;
    vDry       = look.dry;
    vViewDepth = (camera.view * vec4(vWorldPos, 1.0)).z;
    gl_Position = camera.vp * vec4(vWorldPos, 1.0);
}