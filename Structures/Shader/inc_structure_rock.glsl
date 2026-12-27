//? #version 430 core
// ══════════════════════════════════════════════════════════════
//  inc_structure_rock.glsl — 바위의 겉면
//
//  둥근 덩이라 텍스처 좌표를 펴 둘 수 없다. X, Y, Z 세 방향에서 그림을 비추어 면이 향한 쪽의 것을 많이 섞는다
//    - 옆면은 그림의 위쪽을 하늘 쪽에 맞춘다. 물때가 아래로 흐른다
//    - 위치는 존 원점 기준이다. 되풀이하는 거리가 존 한 변(256 m)을 나누어떨어지므로 존 경계에서도 이어진다
//    - 하늘을 보는 면에는 이끼와 지의류가 얼룩져 낀다
// ══════════════════════════════════════════════════════════════
#ifndef INC_STRUCTURE_ROCK_GLSL
#define INC_STRUCTURE_ROCK_GLSL

const float LAYER_ROCK     = 16.0;      // PieceMeshBuilder.LAYER_ROCK 과 같게
const float ROCK_TILE      = 4.0;       // 그림 한 장의 길이 (m)
const float ROCK_SHARPNESS = 5.0;       // 세 방향이 섞이는 자리의 좁기
const float ROCK_BUMP      = 0.85;      // 법선 그림의 세기
const float ROCK_MOSS      = 0.42;      // 이끼가 가장 짙은 곳에서 덮는 비율
const vec3  ROCK_MOSS_TINT = vec3(0.62, 0.68, 0.42);   // 이끼 낀 곳에 곱하는 색

// position = 존 원점 기준 위치 (m), normal = 면의 법선, color = 꼭짓점 색 (들어올 때) -> 바위의 색 (나갈 때)
// 돌려주는 값 = 굴곡을 더한 법선
vec3 GetRockSurface(sampler2DArray colorMaps, sampler2DArray normalMaps, vec3 position, vec3 normal, inout vec3 color)
{
    vec3 weight = pow(abs(normal), vec3(ROCK_SHARPNESS));
    weight /= weight.x + weight.y + weight.z;

    // 그림의 첫 줄이 위이므로 높이는 뒤집는다
    vec3 p = position / ROCK_TILE;
    vec3 onX = vec3(p.y, -p.z, LAYER_ROCK);
    vec3 onY = vec3(p.x + 0.37, -p.z + 0.21, LAYER_ROCK);
    vec3 onZ = vec3(p.x, -p.y, LAYER_ROCK);
    vec3 stone = texture(colorMaps, onX).rgb * weight.x + texture(colorMaps, onY).rgb * weight.y + texture(colorMaps, onZ).rgb * weight.z;

    // 법선 그림: R = 가로, G = 그림의 위쪽. 비춘 방향의 두 축으로 바꾸어 더한다
    vec2 bumpX = texture(normalMaps, onX).xy * 2.0 - 1.0;
    vec2 bumpY = texture(normalMaps, onY).xy * 2.0 - 1.0;
    vec2 bumpZ = texture(normalMaps, onZ).xy * 2.0 - 1.0;
    vec3 bump = vec3(0.0, bumpX) * weight.x + vec3(bumpY.x, 0.0, bumpY.y) * weight.y + vec3(bumpZ, 0.0) * weight.z;
    vec3 result = normalize(normal + bump * ROCK_BUMP);

    // 이끼: 넓은 얼룩을 그림의 아주 흐린 밉에서 얻는다
    float patchTone = textureLod(colorMaps, vec3(p.xy * 0.23, LAYER_ROCK), 5.0).g - textureLod(colorMaps, vec3(0.5, 0.5, LAYER_ROCK), 12.0).g;
    float moss = smoothstep(0.35, 0.9, result.z) * smoothstep(-0.03, 0.05, patchTone);
    color *= stone * mix(vec3(1.0), ROCK_MOSS_TINT, moss * ROCK_MOSS);
    return result;
}

#endif
