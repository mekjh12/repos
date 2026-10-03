// hiz_terrain.frag — HiZ 깊이 패스 전용 프래그먼트 셰이더
// viewDepth만 받아 정규화된 깊이값으로 출력한다.
#version 430 core

in float viewDepth;

void main()
{
    gl_FragDepth = clamp((viewDepth) / 100000.0, 0.0, 1.0);
}
