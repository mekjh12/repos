//? #version 450 core
#extension GL_ARB_bindless_texture : require

#ifndef INC_TRIPLANAR_GLSL
#define INC_TRIPLANAR_GLSL

#include "inc_terrain_params.glsl"
#include "inc_camera.glsl"

bool IsValid(uvec2 h) { return (h.x | h.y) != 0u; }

vec4 GetTriplanar(sampler2D tex, vec3 p, vec3 n, float scale, vec3 camPos, float fadeDistance)
{
    vec3 w = pow(abs(n), vec3(4.0));
    w /= (w.x + w.y + w.z);

    float camDist = length(camPos - p);
    float fade    = clamp(camDist / fadeDistance, 0.0, 1.0);
    float s       = mix(scale, scale * 0.1, fade);

    return texture(tex, p.zy * s) * w.x
         + texture(tex, p.xz * s) * w.y
         + texture(tex, p.xy * s) * w.z;
}

// bindless 오버로드
vec4 GetTriplanar(uvec2 handle, vec3 p, vec3 n, float scale)
{
    if (!IsValid(handle)) return MISSING_TEX;
    float camDist = length(cameraPos - p);
    float fade    = clamp(camDist / TRIPLANAR_FADE_DISTANCE, 0.0, 1.0);
    float s       = mix(scale, scale * 0.1, fade);

    vec3 w = pow(abs(n), vec3(4.0));
    w /= (w.x + w.y + w.z);

    sampler2D tex = sampler2D(handle);
    return texture(tex, p.zy * s) * w.x
         + texture(tex, p.xz * s) * w.y
         + texture(tex, p.xy * s) * w.z;
}

#endif