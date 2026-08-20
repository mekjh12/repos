#version 450 core

uniform sampler2D uCloudTex;    // 1/4 해상도 구름+대기
uniform sampler2D uSceneDepth;  // G-Buffer 깊이

in  vec2 vTexCoord;
out vec4 fragColor;

void main()
{
    // 이제 지형 위 구름도 알파로 합성해야 함
    vec4 cloud = texture(uCloudTex, vTexCoord);

    // 구름 알파가 0이면 출력 없음
    if (cloud.a < 0.001) discard;

    fragColor = cloud;
}
