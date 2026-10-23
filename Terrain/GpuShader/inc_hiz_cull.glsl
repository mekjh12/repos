//? #version 450 core

#ifndef INC_HIZ_CULL_GLSL
#define INC_HIZ_CULL_GLSL

#include "inc_camera.glsl"

uniform int       uHiZMipCount;
uniform sampler2D uHiZ;
uniform float     uDepthRange;      //= 100000.0;

const float HIZ_REL_EPS   = 1.0 / 1024.0;  // R16f 정밀도 여유값
const float HIZ_DEPTH_BIAS = 5.0;           // 오목 지형 오컬링 방지 바이어스 (m)
const int   COARSE_SPAN   = 2;
const int   FINE_SPAN     = 4;

// 픽셀 사각형이 maxSpan 텍셀 이하로 들어오는 가장 세밀한 mip 레벨 반환
int levelForSpan(ivec2 px0, ivec2 px1, int maxSpan)
{
    int lod = 0;
    while (lod < uHiZMipCount - 1)
    {
        ivec2 span = (px1 >> lod) - (px0 >> lod) + 1;
        if (max(span.x, span.y) <= maxSpan) break;
        lod++;
    }
    return lod;
}

bool isOccluded(float boxDepth, float hizMax)
{
    return boxDepth > hizMax * (1.0 + HIZ_REL_EPS);
}

// 지정 레벨의 픽셀 사각형에서 HiZ 최댓값 반환
// visible 확정 텍셀을 만나면 조기 종료
float rectMax(int lod, ivec2 px0, ivec2 px1, float boxDepth)
{
    ivec2 lim = textureSize(uHiZ, lod) - 1;
    ivec2 p0  = min(px0 >> lod, lim);
    ivec2 p1  = min(px1 >> lod, lim);
    float m   = 0.0;
    for (int y = p0.y; y <= p1.y; ++y)
        for (int x = p0.x; x <= p1.x; ++x)
        {
            m = max(m, texelFetch(uHiZ, ivec2(x, y), lod).r);
            if (!isOccluded(boxDepth, m)) return m;
        }
    return m;
}

// AABB가 HiZ에 의해 가려지면 false 반환
// 2단계: 거친(2×2) → 세밀(4×4)
bool passesHiZ(vec3 cellMin, vec3 cellMax)
{
    if (uHiZMipCount <= 0) return true;

    vec2  uvMin    = vec2( 1e30);
    vec2  uvMax    = vec2(-1e30);
    float minViewZ = 1e30;

    for (int i = 0; i < 8; i++)
    {
        vec3 c = vec3(
            (i & 1) != 0 ? cellMax.x : cellMin.x,
            (i & 2) != 0 ? cellMax.y : cellMin.y,
            (i & 4) != 0 ? cellMax.z : cellMin.z);

        vec4 clip = camera.vp * vec4(c, 1.0);
        if (clip.w <= 1e-5) return true;  // near plane 뒤 → 보수적으로 visible

        vec2 uv  = clamp(clip.xy / clip.w, -1.0, 1.0) * 0.5 + 0.5;
        uvMin    = min(uvMin, uv);
        uvMax    = max(uvMax, uv);
        minViewZ = min(minViewZ, (camera.view * vec4(c, 1.0)).z);
    }

    uvMin = clamp(uvMin, 0.0, 1.0);
    uvMax = clamp(uvMax, 0.0, 1.0);

    float boxDepth = max(minViewZ - HIZ_DEPTH_BIAS, 0.0) / uDepthRange;

    ivec2 size0 = textureSize(uHiZ, 0);
    ivec2 px0   = clamp(ivec2(uvMin * vec2(size0)), ivec2(0), size0 - 1);
    ivec2 px1   = clamp(ivec2(uvMax * vec2(size0)), ivec2(0), size0 - 1);

    int   coarseLod = levelForSpan(px0, px1, COARSE_SPAN);
    float hizMax    = rectMax(coarseLod, px0, px1, boxDepth);
    if (isOccluded(boxDepth, hizMax)) return false;

    int fineLod = levelForSpan(px0, px1, FINE_SPAN);
    if (fineLod < coarseLod)
    {
        hizMax = rectMax(fineLod, px0, px1, boxDepth);
        if (isOccluded(boxDepth, hizMax)) return false;
    }

    return true;
}

#endif