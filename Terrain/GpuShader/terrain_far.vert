#version 450 core
#include "inc_terrain_params.glsl"

// 리전 로컬 좌표를 월드 XY로 변환하는 패스스루 버텍스 셰이더
// 리전 원점 오프셋 : (regionX - 4, regionY - 4) × REGION_SIZE

layout(location = 0) in vec3 position;  // 리전 로컬 XY [0, 9216], z = 0 (미사용)

uniform int regionX;  // 리전 격자 X 인덱스 (중심 리전 = 4)
uniform int regionY;  // 리전 격자 Y 인덱스 (중심 리전 = 4)

out VS_OUT {
    vec2 worldXY;   // 월드 공간 XY 좌표 (이후 셰이더 단계에서 사용)
} vs_out;

void main()
{
    // 로컬 XY + 리전 오프셋 → 월드 XY
    vs_out.worldXY = position.xy + REGION_SIZE * vec2(regionX - 4, regionY - 4);

    // z=0, w=1 : 후속 단계에서 뷰프로젝션 미적용 (TCS로 그대로 전달)
    gl_Position = vec4(vs_out.worldXY, 0.0, 1.0);
}
