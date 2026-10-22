#ifndef INC_HEIGHTMAP_GLSL
#define INC_HEIGHTMAP_GLSL

uniform uvec2 uMidElevHandle;
uniform vec2  uMidWorldOrigin;  // mid 타일 월드 원점 (m)
uniform vec2  uMidWorldSize;    // mid 타일 크기 (보통 1024.0)

bool HasMidElev()
{
    return (uMidElevHandle.x != 0u || uMidElevHandle.y != 0u)
        && uMidWorldSize.x > 0.0;
}

bool InMidRange(vec2 midUV)
{
    return midUV.x >= 0.0 && midUV.x <= 1.0 &&
           midUV.y >= 0.0 && midUV.y <= 1.0;
}

float SampleElev(sampler2D hm, vec2 uv)
{
    vec2 texSize  = vec2(textureSize(hm, 0));
    vec2 sampleUV = (uv * (texSize - 1.0) + 0.5) / texSize;
    return textureLod(hm, sampleUV, 0.0).r;
}

#endif