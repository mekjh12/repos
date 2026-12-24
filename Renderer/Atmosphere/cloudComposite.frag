#version 450 core

uniform sampler2D uCloudTex;                // 저해상도 구름 (알파가 이미 곱해진 색)
uniform sampler2D uSceneDepth;              // G-버퍼 선형 깊이 (1.0 = 아무것도 안 그려진 하늘)
uniform float     uOversampleFactor = 1.3;  // 구름 버퍼가 화면보다 넓은 배율

in  vec2 vTexCoord;
out vec4 fragColor;

// 블렌딩: glBlendFunc(ONE, ONE_MINUS_SRC_ALPHA)
// 카메라가 언제나 구름층 아래에 있으므로 하늘 픽셀에만 그린다
void main()
{
    if (texture(uSceneDepth, vTexCoord).r <= 0.9999) discard;   // deferred_shading.frag 의 하늘 판정과 같은 값

    vec4 cloudColor = texture(uCloudTex, (vTexCoord - 0.5) / uOversampleFactor + 0.5);
    if (cloudColor.a < 0.001) discard;

    fragColor = cloudColor;
}