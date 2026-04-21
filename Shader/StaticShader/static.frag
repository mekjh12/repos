#version 450 core

in vec2 vTexCoord;
in float vMaterialID;

layout(location = 0) out vec4 out_Color;

uniform sampler2D textures[32];
uniform int textureCount;

void main()
{
    int texIndex = int(vMaterialID);

    if (texIndex < 0 || texIndex >= textureCount)
    {
        out_Color = vec4(1.0, 0.0, 1.0, 1.0); // 마젠타 (에러 표시)
        return;
    }

    vec4 texColor = texture(textures[texIndex], vTexCoord);
    if (texColor.a < 0.05) discard;

    out_Color = texColor;
}