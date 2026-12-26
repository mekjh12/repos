#version 450 core

#include "./../Plant/inc_plant_pose.glsl"

// ══════════════════════════════════════════════════════════════
//  plant.vert — 고른 포기를 화면에 놓는다. 메시는 PlantMeshBuilder 가 만들고, 눕히는 식은 inc_plant_pose.glsl 에 있다
// ══════════════════════════════════════════════════════════════

out vec3 vWorldPos;
out vec3 vNormal;
out vec4 vParam;
out float vDry;
out float vField;
out float vViewDepth;

void main()
{
    PlantPose pose = GetPlantPose(vec2(1.0e8, 1.0e9));      // 화면에서는 가늘어지지 않는다
    vWorldPos  = pose.world;
    vNormal    = pose.normal;
    vParam     = aParam;
    vParam.y  *= 1.0 + (pose.gust - 0.35) * 0.25 * pose.rise * min(uWindStrength, 1.0) * (1.0 - pose.pressed);     // 돌풍에 뒤집힌 잎이 밝다. 멀리서도 물결이 보인다
    vDry       = pose.dry;
    vField     = pose.field;
    vViewDepth = (camera.view * vec4(vWorldPos, 1.0)).z;
    gl_Position = camera.vp * vec4(vWorldPos, 1.0);
}