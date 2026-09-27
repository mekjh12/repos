#version 450 core
layout(location = 0) in vec3 position;   // 리전 로컬 [0, 9216], z=0

const float REGION_SIZE = 9216.0;        // = FarTerrainMesh.MAP_SIZE

uniform int regionX;
uniform int regionY;

out VS_OUT {
    vec2 worldXY;
} vs_out;

void main()
{
    vs_out.worldXY = position.xy + REGION_SIZE * vec2(regionX - 4, regionY - 4);
    gl_Position    = vec4(vs_out.worldXY, 0.0, 1.0);
}