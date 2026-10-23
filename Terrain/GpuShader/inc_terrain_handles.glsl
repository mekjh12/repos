//? #version 450 core
#extension GL_ARB_bindless_texture : require

#ifndef INC_TERRAIN_HANDLES_GLSL
#define INC_TERRAIN_HANDLES_GLSL

#include "inc_terrain_slots.glsl"
#include "inc_terrain_params.glsl"
#include "inc_ground_color.glsl"
#include "inc_triplanar.glsl"

layout(std140, binding = 7) uniform TerrainTexHandles { uvec2 terrainHandles[H_SLOT_COUNT]; };

uvec2[5] GroundHandles()
{
    uvec2 h[5];
    h[0] = terrainHandles[H_GROUND0];
    h[1] = terrainHandles[H_GROUND1];
    h[2] = terrainHandles[H_GROUND2];
    h[3] = terrainHandles[H_GROUND3];
    h[4] = terrainHandles[H_GROUND4];
    return h;
}

#endif