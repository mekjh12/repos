// ══════════════════════════════════════════════════════════════
//  inc_cloud_map.glsl — 구름 지도의 방향 <-> UV 변환
//
//  위쪽 반구를 정사각형 하나에 편다 (반구 팔면체 매핑).
//    가운데 = 머리 위, 네 변 = 지평선. 이음새가 없고 텍셀이 고르게 퍼진다
//
//  굽는 쪽(cloudMap.comp)과 읽는 쪽(deferred_shading.frag)이 함께 쓴다.
//  두 함수는 정확히 역변환이어야 한다.
// ══════════════════════════════════════════════════════════════
#ifndef INC_CLOUD_MAP_GLSL
#define INC_CLOUD_MAP_GLSL

// 방향 -> UV (0 ~ 1). 지평선 아래의 방향은 지평선으로 붙인다. 길이는 1 이 아니어도 된다
vec2 CloudDirToUv(vec3 dir)
{
    dir.z  = max(dir.z, 0.0);
    vec2 p = dir.xy / (abs(dir.x) + abs(dir.y) + dir.z);
    return vec2(p.x + p.y, p.x - p.y) * 0.5 + 0.5;
}

// UV (0 ~ 1) -> 방향 (정규화)
vec3 CloudUvToDir(vec2 uv)
{
    vec2 e = uv * 2.0 - 1.0;
    vec2 p = vec2(e.x + e.y, e.x - e.y) * 0.5;
    return normalize(vec3(p, max(1.0 - abs(p.x) - abs(p.y), 0.0)));
}

#endif