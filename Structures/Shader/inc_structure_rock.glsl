//? #version 430 core
// ══════════════════════════════════════════════════════════════
//  inc_structure_rock.glsl — 바위와 절벽의 겉면. Structure.frag 와 Cliff.frag 가 쓴다
//
//  둥근 덩이라 텍스처 좌표를 펴 둘 수 없다. X, Y, Z 세 방향에서 그림을 비추어 면이 향한 쪽의 것을 많이 섞는다
//    - 옆면은 그림의 위쪽을 하늘 쪽에 맞춘다. 물때가 아래로 흐른다
//    - 위치는 존 원점 기준이다. 되풀이하는 거리가 존 한 변(256 m)을 나누어떨어지므로 존 경계에서도 이어진다
//    - 같은 그림을 여덟 배 크게 한 번 더 비추어 넓은 얼룩과 큰 금을 더한다. 되풀이가 눈에 띄지 않고 멀리서도 밋밋하지 않다
//    - 하늘을 보는 면에는 이끼와 지의류가 얼룩져 낀다
// ══════════════════════════════════════════════════════════════
#ifndef INC_STRUCTURE_ROCK_GLSL
#define INC_STRUCTURE_ROCK_GLSL

const float LAYER_ROCK       = 16.0;    // PieceMeshBuilder.LAYER_ROCK 과 같게
const float ROCK_TILE        = 4.0;     // 그림 한 장의 길이 (m)
const float ROCK_WIDE_TILE   = 32.0;    // 크게 한 번 더 비추는 그림의 길이 (m)
const float ROCK_WIDE_TONE   = 0.85;    // 크게 비춘 그림이 밝기를 바꾸는 정도
const float ROCK_SHARPNESS   = 5.0;     // 세 방향이 섞이는 자리의 좁기
const float ROCK_SKIP        = 0.04;    // 섞이는 비율이 이보다 작은 방향은 읽지 않는다
const float ROCK_BUMP        = 1.0;     // 법선 그림의 세기
const float ROCK_WIDE_BUMP   = 0.55;    // 크게 비춘 법선의 세기
const float ROCK_MOSS        = 0.60;    // 이끼가 가장 짙은 곳에서 덮는 비율
const vec3  ROCK_MOSS_COLOR  = vec3(0.150, 0.165, 0.070);   // 이끼의 색

// 한 방향에서 비춘 것을 더한다. 넓은 그림은 텍셀이 커서 밉을 직접 정해도 충분하다
void AddRockSide(sampler2DArray colorMaps, sampler2DArray normalMaps, vec2 uv, vec2 dx, vec2 dy, vec2 wideUv, float wideLod, float weight,
                 inout vec3 stone, inout vec3 broad, out vec2 bump)
{
    vec3 nearCoord = vec3(uv, LAYER_ROCK), wideCoord = vec3(wideUv, LAYER_ROCK);
    stone += textureGrad(colorMaps, nearCoord, dx, dy).rgb * weight;
    broad += textureLod(colorMaps, wideCoord, wideLod).rgb * weight;
    bump = ((textureGrad(normalMaps, nearCoord, dx, dy).xy * 2.0 - 1.0) * ROCK_BUMP
         +  (textureLod(normalMaps, wideCoord, wideLod).xy * 2.0 - 1.0) * ROCK_WIDE_BUMP) * weight;
}

// position = 존 원점 기준 위치 (m), normal = 면의 법선, color = 꼭짓점 색 (들어올 때) -> 바위의 색 (나갈 때)
// 돌려주는 값 = 굴곡을 더한 법선
vec3 GetRockSurface(sampler2DArray colorMaps, sampler2DArray normalMaps, vec3 position, vec3 normal, inout vec3 color)
{
    // 거의 섞이지 않는 방향은 비율을 0 으로 만들어 읽지 않는다. 한 방향마다 네 번 읽으므로 대부분의 픽셀이 열두 번에서 네 번으로 준다
    vec3 weight = pow(abs(normal), vec3(ROCK_SHARPNESS));
    weight = max(weight / (weight.x + weight.y + weight.z) - ROCK_SKIP, 0.0);
    weight /= weight.x + weight.y + weight.z;

    // 분기 안에서는 밉을 고를 수 없으므로 미분을 먼저 구한다
    vec3 near = position / ROCK_TILE, wide = position / ROCK_WIDE_TILE;
    vec3 dx = dFdx(near), dy = dFdy(near);
    float texels = float(textureSize(colorMaps, 0).x) * ROCK_TILE / ROCK_WIDE_TILE;
    float wideLod = 0.5 * log2(max(max(dot(dx, dx), dot(dy, dy)) * texels * texels, 1.0e-8)) - 0.5;

    vec3 stone = vec3(0.0), broad = vec3(0.0), result = normal;
    vec2 bump;
    if (weight.x > 0.0)
    {
        AddRockSide(colorMaps, normalMaps, vec2(near.y, -near.z), vec2(dx.y, -dx.z), vec2(dy.y, -dy.z), vec2(wide.y, -wide.z), wideLod, weight.x, stone, broad, bump);
        result.yz += bump;
    }
    if (weight.y > 0.0)
    {
        AddRockSide(colorMaps, normalMaps, vec2(near.x + 0.37, -near.z + 0.21), vec2(dx.x, -dx.z), vec2(dy.x, -dy.z), vec2(wide.x + 0.37, -wide.z + 0.21), wideLod, weight.y, stone, broad, bump);
        result.xz += bump;
    }
    if (weight.z > 0.0)
    {
        AddRockSide(colorMaps, normalMaps, vec2(near.x, -near.y), vec2(dx.x, -dx.y), vec2(dy.x, -dy.y), vec2(wide.x, -wide.y), wideLod, weight.z, stone, broad, bump);
        result.xy += bump;
    }
    result = normalize(result);

    vec3 mean = max(textureLod(colorMaps, vec3(0.5, 0.5, LAYER_ROCK), 12.0).rgb, vec3(0.01));
    stone *= mix(vec3(1.0), clamp(broad / mean, 0.35, 1.7), ROCK_WIDE_TONE);

    // 이끼: 하늘을 보는 면에, 어두운 얼룩부터 낀다
    float tone = dot(broad, vec3(0.333)) / dot(mean, vec3(0.333));
    float moss = smoothstep(0.45, 0.95, normal.z) * smoothstep(1.25, 0.75, tone) * smoothstep(0.1, 0.7, result.z);
    color *= mix(stone, ROCK_MOSS_COLOR * (0.6 + 0.4 * tone + stone), moss * ROCK_MOSS);
    return result;
}

#endif
