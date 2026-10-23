//? #version 450 core
#extension GL_ARB_bindless_texture : require

#ifndef INC_FAR_SURFACE_GLSL
#define INC_FAR_SURFACE_GLSL

#include "inc_terrain_params.glsl"
#include "inc_terrain_handles.glsl"

uniform uvec2 uFarHeightHandle;
uniform uvec2 uFarNormalHandle;
uniform vec2  uFarWorldOrigin;
uniform vec2  uFarWorldSize;
uniform float uFarNormalStrength; //= 2.0;

void FarTerrainSurface(vec3 worldPos, out vec3 farAlbedo, out vec3 farNormal)
{
    vec2  farUV  = (worldPos.xy - uFarWorldOrigin) / uFarWorldSize;
    float height = texture(sampler2D(uFarHeightHandle), farUV).r;

    vec3 n = texture(sampler2D(uFarNormalHandle), farUV).rgb * 2.0 - 1.0;
    n.xy  *= uFarNormalStrength;
    farNormal = normalize(n);

    float slope = 1.0 - clamp(farNormal.z, 0.0, 1.0);
    float h     = height;

    vec2 uv     = worldPos.xy * (uColorTexcoordScaling * 0.00001);
    vec4 albedo = GroundColor(GroundHandles(), h, uv);

    vec4 rock = texture(sampler2D(terrainHandles[H_ROCK]),
                        worldPos.xy * (uColorTexcoordScaling * 0.00001));
    albedo = mix(albedo, rock, smoothstep(uSlopeBlendEdge0, uSlopeBlendEdge1, slope));

    if (IsValid(terrainHandles[H_DETAIL]))
        albedo.rgb *= texture(sampler2D(terrainHandles[H_DETAIL]), uv * 15.0).rgb;

    farAlbedo = albedo.rgb;
}

#endif