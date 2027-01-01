#version 430 core
// 광원 하나 = 네모 하나 (인스턴스). 화면의 사각형을 광원 공의 가장 먼 깊이에 놓는다. 깊이 검사(GEQUAL)가 그보다 뒤의 픽셀을 거른다
#include "inc_local_light.glsl"

flat out int vLight;

void main()
{
    vLight = gl_InstanceID;
    vec4 rect   = uLights[gl_InstanceID].rect;
    vec2 corner = vec2(gl_VertexID & 1, gl_VertexID >> 1);
    gl_Position = vec4(mix(rect.xy, rect.zw, corner), uLights[gl_InstanceID].depth.z, 1.0);
}
