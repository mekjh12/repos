// 고해상도 존(Zone) 렌더링 전용 버텍스 셰이더.
// GPU Driven 방식의 SSBO 인스턴싱 없이,
// 존 하나씩 루프하며 유니폼으로 wMin/wMax/handle을 받는다.
#version 430 core
#extension GL_ARB_bindless_texture : require

layout(location = 0) in vec3 aPos;  // 0~1 범위 (쿼드 패치 정점)

// 존 하나의 월드 AABB — C# 에서 매 드로우콜마다 업로드
uniform vec3  uWMin;
uniform vec3  uWMax;
uniform uvec2 uHeightHandle;  // Bindless 높이맵 핸들
uniform uvec2 uCurvHandle;

out VS_OUT {
    vec3  wMin;
    vec3  wMax;
    vec2  uv;
    uvec2 handle;
    uvec2 curvHandle;
} vs_out;

void main()
{
    vs_out.wMin   = uWMin;
    vs_out.wMax   = uWMax;
    vs_out.uv     = aPos.xy;
    vs_out.handle = uHeightHandle;
    vs_out.curvHandle = uCurvHandle;
    gl_Position = vec4(aPos.xy, 0.0, 1.0);
}
