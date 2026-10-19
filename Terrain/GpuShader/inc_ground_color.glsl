#ifndef INC_GROUND_COLOR_GLSL
#define INC_GROUND_COLOR_GLSL

#include "inc_terrain_params.glsl"

// 높이 구간별 텍스처 블렌딩
// h < H0 : T0 단독
// H0~H1  : T0→T1, H1~H2 : T1→T2, H2~H3 : T2→T3, H3~ : T3→T4

uniform sampler2D uTextureHeight0;  // 최저 고도 (물/모래)
uniform sampler2D uTextureHeight1;  // 저지대   (풀/흙)
uniform sampler2D uTextureHeight2;  // 중간 고도 (암석)
uniform sampler2D uTextureHeight3;  // 고지대   (바위)
uniform sampler2D uTextureHeight4;  // 최고 고도 (눈/빙하)

// h : 월드 높이값, uv : 텍스처 좌표 → 고도에 맞게 블렌딩된 RGBA 반환
vec4 GroundColor(float h, vec2 uv)
{
    if (h < uHeight0)
        return texture(uTextureHeight0, uv);

    if (h < uHeight1)  // T0 → T1
        return mix(texture(uTextureHeight0, uv), texture(uTextureHeight1, uv),
                   (h - uHeight0) / (uHeight1 - uHeight0));

    if (h < uHeight2)  // T1 → T2
        return mix(texture(uTextureHeight1, uv), texture(uTextureHeight2, uv),
                   (h - uHeight1) / (uHeight2 - uHeight1));

    if (h < uHeight3)  // T2 → T3
        return mix(texture(uTextureHeight2, uv), texture(uTextureHeight3, uv),
                   (h - uHeight2) / (uHeight3 - uHeight2));

    // T3 → T4 (clamp : uHeight4 초과 시 T4 단독 고정)
    return mix(texture(uTextureHeight3, uv), texture(uTextureHeight4, uv),
               clamp((h - uHeight3) / (uHeight4 - uHeight3), 0.0, 1.0));
}

#endif // INC_GROUND_COLOR_GLSL