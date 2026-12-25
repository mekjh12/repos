#version 430 core

// =====================================================================
//  StructureDepth.frag — 놓인 조각의 깊이만 기록한다 (HiZ)
// =====================================================================

in float vViewZ;            // 뷰 공간 깊이 (m)

const float HIZ_DEPTH_RANGE = 100000.0;     // 깊이 1 이 되는 거리 (m). hiz_terrain.frag 와 같게

void main()
{
    gl_FragDepth = clamp(vViewZ / HIZ_DEPTH_RANGE, 0.0, 1.0);
}