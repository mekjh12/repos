#ifndef INC_HEIGHTMAP_GLSL
#define INC_HEIGHTMAP_GLSL

uniform uvec2 uMidElevHandle;
uniform vec2  uMidWorldOrigin;  // mid 타일 월드 원점 (m)
uniform vec2  uMidWorldSize;    // mid 타일 크기 (보통 1024.0)


// 중거리 높이맵이 정상인가?
bool HasMidElev()
{
    return (uMidElevHandle.x != 0u || uMidElevHandle.y != 0u)
        && uMidWorldSize.x > 0.0;
}

// UV좌표가 0과 1사이인가?
bool InMidRange(vec2 midUV)
{
    return midUV.x >= 0.0 && midUV.x <= 1.0 &&
           midUV.y >= 0.0 && midUV.y <= 1.0;
}

// 높이맵 핸들에 따라 높이를 샘플링한다. 
float SampleElev(sampler2D hm, vec2 uv)
{
    vec2 texSize  = vec2(textureSize(hm, 0));
    vec2 sampleUV = (uv * (texSize - 1.0) + 0.5) / texSize;
    return textureLod(hm, sampleUV, 0.0).r;
}

#endif