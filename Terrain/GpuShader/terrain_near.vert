#version 450 core
#extension GL_ARB_bindless_texture : require

// ══════════════════════════════════════════════════════════════
//  근거리(존) 지형 — 버텍스 셰이더
//  GPU Driven(mid) 과 달리 SSBO 인스턴싱 없이 존 하나씩 드로우한다.
//  존 AABB / 핸들은 C# 이 드로우콜마다 uniform 으로 올린다.
//
//  패치 메시 : 16×16 쿼드 패치 (aPos.xy ∈ [0,1]), gl_PrimitiveID → 셀(cx, cy)
//  존 크기   : 256m → 셀 16m
// ══════════════════════════════════════════════════════════════

layout(location = 0) in vec3 aPos;  // 0~1 범위 (쿼드 패치 정점)

// 존 하나의 월드 AABB — 드로우콜마다 업로드
uniform vec3  uWMin;
uniform vec3  uWMax;
uniform uvec2 uHeightHandle;    // 존 고도맵 (R32f 257×257)
uniform uvec2 uCurvHandle;      // 존 오차 맵 (RGBA8 17×17, Inner 상한)
uniform uvec2 uEdgeHandle;      // 존 엣지 레벨 맵 (RGBA8 16×16, Outer 하한)

out VS_OUT {
    vec3  wMin;         // 존 AABB 최솟값 (월드)
    vec3  wMax;         // 존 AABB 최댓값 (월드)
    vec2  uv;           // 패치 정점 UV (0~1)
    uvec2 handle;       // 고도맵 핸들 (TES)
    uvec2 curvHandle;   // 오차 맵 핸들 (TCS)
    uvec2 edgeHandle;   // 엣지 레벨 맵 핸들 (TCS)
} vs_out;

void main()
{
    vs_out.wMin       = uWMin;
    vs_out.wMax       = uWMax;
    vs_out.uv         = aPos.xy;
    vs_out.handle     = uHeightHandle;
    vs_out.curvHandle = uCurvHandle;
    vs_out.edgeHandle = uEdgeHandle;

    gl_Position = vec4(aPos.xy, 0.0, 1.0);
}
