#version 450 core

uniform sampler2D uCloudTex;    // 1/4 해상도 구름+대기
uniform sampler2D uSceneDepth;  // G-Buffer 깊이
uniform sampler2D uCloudDepthTex;  // ★ 구름 시작 깊이 [0,1]
uniform float uOversampleFactor = 1.3;

in  vec2 vTexCoord;
out vec4 fragColor;

void main()
{
    // 화면 UV [0,1] → 오버샘플 텍스처 UV [-margin, 1+margin] 로 역변환

    // ✅ 변경: FBO 중앙 영역만 잘라서 샘플링
    // vTexCoord [0,1] → FBO 내부 영역 [margin, 1-margin] 으로 매핑
    float margin = (1.0 - 1.0 / uOversampleFactor) * 0.5;
    vec2  cloudUV    = vTexCoord * (1.0 / uOversampleFactor) + margin;
    vec4  cloud      = texture(uCloudTex,      cloudUV);
    float cloudDepth = texture(uCloudDepthTex, cloudUV).r;

    float sceneDepth = texture(uSceneDepth,    vTexCoord).r;  // 씬 깊이는 화면 해상도 그대로

    // 구름 알파 없으면 스킵
    if (cloud.a < 0.001) discard;

    // ★ 지형이 구름보다 앞에 있으면 구름 알파를 줄임
    // sceneDepth가 작을수록 지형이 가깝다는 의미
    float depthDiff = cloudDepth - sceneDepth;  // 양수 = 구름이 지형 뒤
    float occlude   = clamp(depthDiff * 200.0, 0.0, 1.0);  // 급격한 전환
    cloud.a        *= (1.0 - occlude);

    if (cloud.a < 0.001) discard;

    fragColor = cloud;
}
