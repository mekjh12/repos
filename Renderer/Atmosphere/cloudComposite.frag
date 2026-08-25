#version 450 core

uniform sampler2D uCloudTex;    // 1/4 해상도 구름+대기
uniform sampler2D uSceneDepth;  // G-Buffer 깊이
uniform sampler2D uCloudDepthTex;  // ★ 구름 시작 깊이 [0,1]

in  vec2 vTexCoord;
out vec4 fragColor;

void main()
{
    vec4  cloud      = texture(uCloudTex,      vTexCoord);
    float cloudDepth = texture(uCloudDepthTex, vTexCoord).r;
    float sceneDepth = texture(uSceneDepth,    vTexCoord).r;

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
