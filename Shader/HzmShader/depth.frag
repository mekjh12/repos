#version 420

// ============================================================================
// HiZ 깊이 버퍼 디버그 시각화 셰이더
// ============================================================================
// 
// [현재 시스템 좌표계]
// - 뷰 공간: 앞쪽 = 양수 Z, 뒤쪽 = 음수 Z (표준 OpenGL과 반대)
// - 깊이 저장: viewPos.z / 10000.0 → [0, 1] 선형 매핑
// - 범위: 0m ~ 10km                              ✅ 100km → 10km

// [깊이 버퍼 형식]
// - R16f (16비트 부동소수점)                      ✅ R32f → R16f
// - 직접 저장: gl_FragDepth = viewPos.z / 10000.0
// - 특징: 선형 분포, 비선형 문제 없음
//
// [색상 구간]
// - 파란색: 0 ~ 100m (매우 가까움)
// - 청록색: 100 ~ 500m (가까움)
// - 초록색: 500 ~ 1000m (중간)
// - 노란~빨강: 1000m 이상 (멀음)
//
// ============================================================================

uniform sampler2D DepthTexture;

in vec2 TexCoord;
out vec4 fragColor;

float GetLinearDepth(vec2 uv)
{
    // HiZ 텍스처에서 깊이 읽기
    // 이미 [0, 1] 범위로 정규화된 선형 깊이
    // 0.0 = 0m, 0.5 = 5km, 1.0 = 10km          
    // ✅ 50km/100km → 5km/10km
    return texture(DepthTexture, uv).r;
}

vec3 DepthToColor(float normalizedDepth)
{
    float depthMeters = normalizedDepth * 100000.0;
    
    vec3 color;
    
    if (depthMeters < 100.0)
    {
        float t = depthMeters / 100.0;
        color = vec3(0.0, t, 1.0);          // 파랑 → 청록
    }
    else if (depthMeters < 500.0)
    {
        float t = (depthMeters - 100.0) / 400.0;
        color = vec3(0.0, 1.0, 1.0 - t);   // 청록 → 초록
    }
    else if (depthMeters < 1000.0)
    {
        float t = (depthMeters - 500.0) / 500.0;
        color = vec3(t, 1.0, 0.0);          // 초록 → 노랑
    }
    else
    {
        float t = clamp((depthMeters - 1000.0) / 9000.0, 0.0, 1.0);
        color = vec3(1.0, 1.0 - t, 0.0);   // 노랑 → 빨강
    }
    
    return color;
}

void main(void)
{
    float depth = clamp(GetLinearDepth(TexCoord), 0.0, 1.0);
    fragColor = vec4(DepthToColor(depth), 1.0);
}