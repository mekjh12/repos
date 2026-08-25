#version 450 core

uniform sampler2D uCloudTex;
uniform vec2      uTexelSize;
uniform bool      uHorizontal;

in  vec2 vTexCoord;
out vec4 fragColor;

const float weights[5] = float[](0.2270, 0.1945, 0.1216, 0.0540, 0.0162);

void main()
{
    // alpha 0인 픽셀(지형)은 스킵
    float centerAlpha = texture(uCloudTex, vTexCoord).a;
    if (centerAlpha < 0.001)
    {
        fragColor = vec4(0.0);
        return;
    }

    vec4 result = texture(uCloudTex, vTexCoord) * weights[0];

    vec2 dir = uHorizontal ? vec2(uTexelSize.x, 0.0)
                           : vec2(0.0, uTexelSize.y);

    for (int i = 1; i < 5; i++)
    {
        vec2 offset = dir * float(i);
        result += texture(uCloudTex, vTexCoord + offset) * weights[i];
        result += texture(uCloudTex, vTexCoord - offset) * weights[i];
    }

    fragColor = result;
}