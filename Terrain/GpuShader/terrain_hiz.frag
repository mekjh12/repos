#version 450 core

// ══════════════════════════════════════════════════════════════
//  terrain_hiz.frag — HiZ 에 근거리 지형의 깊이를 그린다
//
//  vert, tcs, tes 는 화면에 그리는 것과 같다 (TerrainZoneShader). 그래서 HiZ 의 땅과 화면의 땅이 어긋나지 않는다
//  전에는 HiZ 만의 메시를 거리와 상관없이 1 m 간격으로 쪼개, 멀리서 보면 삼각형이 백만 개를 넘었다
// ══════════════════════════════════════════════════════════════

in TES_OUT {
    vec2  uv;
    vec4  fragPos;
    float viewDepth;    // 뷰 공간 깊이 (m)
    vec3  viewPosOut;
    float hiWeight;
    vec4  bandJitter;
} frag_in;

const float HIZ_DEPTH_RANGE = 100000.0;     // 깊이 1 이 되는 거리 (m). inc_hiz_test.glsl 과 같게

void main()
{
    gl_FragDepth = clamp(frag_in.viewDepth / HIZ_DEPTH_RANGE, 0.0, 1.0);
}
