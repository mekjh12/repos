#version 450 core

uniform sampler2D uCloudTex;    // 1/4 해상도 구름+대기
uniform sampler2D uSceneDepth;  // G-Buffer 깊이
uniform sampler2D uCloudDepthTex;  // ★ 구름 시작 깊이 [0,1]
uniform float uOversampleFactor = 1.3;

// ── UBO ─────────────────────────────────────────────────────────
layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;              // 뷰 행렬
    mat4 proj;              // 투영 행렬
    mat4 vp;                // 뷰-투영 행렬
    mat4 invVp;             // 역 뷰-투영 (ray 생성용)
    vec4 cameraPos;         // 월드 카메라 위치 (w 미사용)
} camera;

layout(std140, binding = 3) uniform CloudBlock {
    vec4  earthCenter;              // 지구 중심 월드 좌표 (w 패딩)
    vec4  windDir;                  // 바람 방향 (정규화, w 패딩)
    float atmosphereInnerRadius;    // 구름 쉘 하단 반경 (지구 반경 + 구름 하단 고도)
    float atmosphereOuterRadius;    // 구름 쉘 상단 반경 (지구 반경 + 구름 상단 고도)
    float cloudScale;               // 노이즈 UVW 스케일
    float globalCoverage;           // 전역 구름 양 [0,1]
    float cloudSpeed;               // 바람 이동 속도 (m/s)
    float eccentricity;             // Henyey-Greenstein 비대칭 계수
    float oversampleFactor;         // 광각 오버샘플 배율 (>1.0)
    float _pad;                     // std140 패딩
    int   sampleCountMin;           // 레이마치 최소 샘플 수
    int   sampleCountMax;           // 레이마치 최대 샘플 수
} cloud;

in  vec2 vTexCoord;
out vec4 fragColor;


void main()
{
    float margin   = (1.0 - 1.0 / uOversampleFactor) * 0.5;
    vec2  cloudUV  = vTexCoord * (1.0 / uOversampleFactor) + margin;

    vec4  cloudColor = texture(uCloudTex,      cloudUV);
    float cloudDepth = texture(uCloudDepthTex, cloudUV).r;
    float sceneDepth = texture(uSceneDepth,    vTexCoord).r;

    // ✅ 지구 중심 기준 카메라 고도
    float camHeight  = length(camera.cameraPos.xyz - cloud.earthCenter.xyz);
    bool  aboveAtmos = camHeight > cloud.atmosphereOuterRadius;  // 우주
    bool  aboveCloud = camHeight > cloud.atmosphereInnerRadius;  // 구름 쉘 위 (우주 포함)
    // aboveCloud=true + aboveAtmos=false  →  구름 쉘 안 (구름속 비행)
    // aboveCloud=false                   →  지표 위 (지상 시점)

    // ── 1. 우주 (대기 상단 밖) ────────────────────────────────────────
    if (aboveAtmos)
    {
        if (cloudColor.a < 0.001) discard;
        if (sceneDepth < cloudDepth) discard;  // 지형이 구름보다 앞
        fragColor = cloudColor;
        return;
    }

    // ── 2. 구름 쉘 내부 (구름 속 비행) ──────────────────────────────
    if (aboveCloud)
    {
        if (cloudColor.a < 0.001) discard;
        //if (sceneDepth < cloudDepth) discard;  // 지형이 구름보다 앞
        fragColor = cloudColor;
        return;
    }

    // ── 3. 지표 위 (구름 하단 아래) ──────────────────────────────────
    {
        if (sceneDepth < 0.999) discard;       // 유효 지형 픽셀이면 구름 안 그림
        if (cloudColor.a < 0.001) discard;
        fragColor = cloudColor;
        return;
    }
}