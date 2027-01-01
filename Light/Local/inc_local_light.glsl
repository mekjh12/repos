// 점광원과 스폿광의 목록. Light.LocalLightRenderer 의 LightData 와 1:1 (6 x vec4)
#ifndef INC_LOCAL_LIGHT_GLSL
#define INC_LOCAL_LIGHT_GLSL

const int MAX_LIGHTS = 128;         // LocalLightRenderer.MAX_LIGHTS

struct LocalLight
{
    vec4 positionRadius;    // xyz = 카메라 상대 위치, w = 반지름 (m)
    vec4 colorCone;         // rgb = 색 x 밝기, a = 원뿔 바깥 각의 코사인 (-2 = 점광원)
    vec4 axisCone;          // xyz = 원뿔의 축, w = 안쪽 각의 코사인
    vec4 rect;              // 화면의 사각형 (NDC x0, y0, x1, y1)
    vec4 depth;             // x = 가장 가까운 깊이, y = 가장 먼 깊이 (m), z = 네모의 NDC 깊이, w = 그림자의 진하기
    vec4 shadow;            // xyz = 섀도맵을 그린 자리 (카메라 상대), w = 자리 번호 (-1 = 그림자 없음)
};

layout(std140, binding = 11) uniform LocalLightBlock {
    LocalLight uLights[MAX_LIGHTS];
};

#endif
