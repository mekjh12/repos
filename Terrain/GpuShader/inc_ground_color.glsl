//? #version 450 core
#extension GL_ARB_bindless_texture : require

#ifndef INC_GROUND_COLOR_GLSL
#define INC_GROUND_COLOR_GLSL

#include "inc_terrain_params.glsl"

// 높이 구간별 텍스처 블렌딩 (bindless)
// h < H0 : T0 단독
// H0~H1  : T0→T1, H1~H2 : T1→T2, H2~H3 : T2→T3, H3~ : T3→T4
//
// handles : terrainHandles[] 배열 (H_GROUND0~H_GROUND4 슬롯)
// h       : 월드 높이값 (미터 단위)
// uv      : 텍스처 좌표
vec4 GroundColor(uvec2 handles[5], float h, vec2 uv)
{
    if (h < uHeight0)
        return texture(sampler2D(handles[0]), uv);

    if (h < uHeight1)
        return mix(texture(sampler2D(handles[0]), uv),
                   texture(sampler2D(handles[1]), uv),
                   (h - uHeight0) / (uHeight1 - uHeight0));

    if (h < uHeight2)
        return mix(texture(sampler2D(handles[1]), uv),
                   texture(sampler2D(handles[2]), uv),
                   (h - uHeight1) / (uHeight2 - uHeight1));

    if (h < uHeight3)
        return mix(texture(sampler2D(handles[2]), uv),
                   texture(sampler2D(handles[3]), uv),
                   (h - uHeight2) / (uHeight3 - uHeight2));

    return mix(texture(sampler2D(handles[3]), uv),
               texture(sampler2D(handles[4]), uv),
               clamp((h - uHeight3) / (uHeight4 - uHeight3), 0.0, 1.0));
}

#endif // INC_GROUND_COLOR_GLSL
