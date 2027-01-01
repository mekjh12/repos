#version 430 core
// ══════════════════════════════════════════════════════════════
//  WaterReflect.frag — 가까운 수면에 비친 것 (절반 해상도, RiverReflection)
//
//  River.vert 로 수면을 그린다. 결과는 River.frag 가 물결에 흔들어 읽는다
//  a = 1 은 이 픽셀에 비친 것을 구해 두었다는 표시이다
// ══════════════════════════════════════════════════════════════
#include "inc_water_trace.glsl"

in vec3  vLocal;
in vec3  vRelative;
in vec3  vFlow;
in float vViewZ;

out vec4 fragColor;

const float SHORE_LIMIT = 3.0;      // 물가의 바깥으로 이보다 멀면 구하지 않는다 (m). 물결에 흔들려 읽히는 만큼만 둔다
const float HIDDEN      = 4.0;      // 앞에 선 것에 이만큼 넘게 가려지면 구하지 않는다 (m)

void main()
{
    if (vFlow.z > SHORE_LIMIT || GetSceneZ(gl_FragCoord.xy * 2.0 / uScreenSize) < vViewZ - HIDDEN) discard;
    fragColor = vec4(GetReflection(vRelative, 0.0005), 1.0);
}
