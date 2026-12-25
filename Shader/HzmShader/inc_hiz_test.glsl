//? #version 430 core
// ══════════════════════════════════════════════════════════════
//  inc_hiz_test.glsl — 화면의 사각형이 HiZ 에 통째로 가려졌는지 검사
//
//  구조물처럼 작은 것도 거르는 컴퓨트 셰이더가 include 한다 (StructureCull.comp).
//  중거리 지형의 검사(cull_mid_terrain.comp, inc_hiz_cull.glsl)와 같은 방식이고, 다른 점은 여유 텍셀이다.
//  HiZ 의 깊이는 텍셀 가운데 한 점의 값이라, 경계에서는 텍셀의 절반이 가려지지 않았을 수 있다. 사각형을 한 텍셀 넓혀 살핀다
// ══════════════════════════════════════════════════════════════
#ifndef INC_HIZ_TEST_GLSL
#define INC_HIZ_TEST_GLSL

uniform sampler2D uHiZ;                     // 밉마다 그 자리의 가장 먼 깊이 (거리 m / HIZ_DEPTH_RANGE)
uniform int       uHiZLevels = 0;           // 밉의 수. 0 이면 검사하지 않는다

const float HIZ_DEPTH_RANGE = 100000.0;     // 깊이 1 이 되는 거리 (m). hiz_terrain.frag, StructureDepth.frag 와 같게
const float HIZ_ROUNDING    = 1.0 / 1024.0; // R16f 로 반올림한 만큼의 여유 (비율)
const float HIZ_ROUNDING_NEAR = 1.2e-7;     // 6 m 안에서는 R16f 의 눈금이 비율이 아니라 6 mm 로 일정하다. 그 두 눈금만큼의 여유
const int   HIZ_PADDING     = 1;            // 사각형을 넓히는 텍셀 수 (레벨 0)

// 레벨 0 의 텍셀 사각형이 가로세로 span 칸 안에 들어오는 가장 자세한 레벨
int GetHiZLevel(ivec2 first, ivec2 last, int span)
{
    int level = 0;
    while (level < uHiZLevels - 1)
    {
        ivec2 count = (last >> level) - (first >> level) + 1;
        if (max(count.x, count.y) <= span) break;
        level++;
    }
    return level;
}

// 그 레벨에서 사각형의 모든 텍셀이 depth 보다 가까운가
bool IsHiZNearer(ivec2 first, ivec2 last, int level, float depth)
{
    ivec2 limit = max(textureSize(uHiZ, 0) >> level, ivec2(1)) - 1;     // ! textureSize 에 스레드마다 다른 level 을 주면 틀린 값을 주는 드라이버가 있다
    ivec2 a = min(first >> level, limit);
    ivec2 b = min(last >> level, limit);
    for (int y = a.y; y <= b.y; y++)
        for (int x = a.x; x <= b.x; x++)
            if (depth <= texelFetch(uHiZ, ivec2(x, y), level).r * (1.0 + HIZ_ROUNDING) + HIZ_ROUNDING_NEAR) return false;
    return true;
}

// 화면의 사각형(NDC)에 들어오는 물체가 통째로 가려졌는가. nearest = 물체의 가장 가까운 점까지의 뷰 깊이 (m)
bool IsHiddenByHiZ(vec2 ndcMin, vec2 ndcMax, float nearest)
{
    if (uHiZLevels <= 0) return false;

    ivec2 size = textureSize(uHiZ, 0);
    ivec2 first = clamp(ivec2(clamp(ndcMin * 0.5 + 0.5, 0.0, 1.0) * vec2(size)) - HIZ_PADDING, ivec2(0), size - 1);
    ivec2 last  = clamp(ivec2(clamp(ndcMax * 0.5 + 0.5, 0.0, 1.0) * vec2(size)) + HIZ_PADDING, ivec2(0), size - 1);
    float depth = nearest / HIZ_DEPTH_RANGE;

    // 거친 레벨(4 텍셀 이하)로 먼저 보고, 가려지지 않았으면 자세한 레벨(16 텍셀 이하)로 다시 본다
    int coarse = GetHiZLevel(first, last, 2);
    if (IsHiZNearer(first, last, coarse, depth)) return true;
    int fine = GetHiZLevel(first, last, 4);
    return fine < coarse && IsHiZNearer(first, last, fine, depth);
}

#endif