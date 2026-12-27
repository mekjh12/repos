#version 430 core
// ══════════════════════════════════════════════════════════════
//  FarWater.vert — 화면 전체를 덮는 삼각형 하나 (RiverRenderer)
//
//  꼭짓점 버퍼가 없다. 번호로 자리를 정한다
// ══════════════════════════════════════════════════════════════

void main()
{
    vec2 corner = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2);
    gl_Position = vec4(corner * 2.0 - 1.0, 0.0, 1.0);
}
