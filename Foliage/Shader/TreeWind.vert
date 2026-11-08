#version 330 core

// ── 정점 속성 ────────────────────────────────────────────────
layout(location = 0) in vec3 aPosition;
layout(location = 1) in vec3 aNormal;
layout(location = 2) in vec4 aPivot;      // xyz=가지 attach점, w=가지위상
layout(location = 3) in vec3 aBranchDir;
layout(location = 4) in vec3 aWind;       // x=가지가중치, y=잎가중치, z=잎위상

// ── 유니폼 ──────────────────────────────────────────────────
uniform mat4  uMVP;
uniform mat4  uModel;
uniform float uTime;
uniform vec2  uWindDir;        // 바람 방향 (xy 평면, 단위벡터)
uniform float uWindStrength;   // 바람 세기 (0~1)
uniform float uTreeHeight;     // 나무 전체 높이

// ── 출력 ────────────────────────────────────────────────────
out vec3  vWorldNormal;
out vec3  vWorldPos;
out float vIsLeaf;

// ── 헬퍼 ────────────────────────────────────────────────────
vec3 rotateAxisAngle(vec3 p, vec3 axis, float angle)
{
    float c = cos(angle), s = sin(angle);
    return p * c + cross(axis, p) * s + axis * dot(axis, p) * (1.0 - c);
}

// normalize(0)은 NaN/정의되지 않음 → 길이 검사를 먼저 한다
vec3 safeNormalize(vec3 v, vec3 fallback)
{
    float len = length(v);
    return len > 1e-4 ? v / len : fallback;
}

// ── ③ 잎 떨림 : 가지 축을 중심으로 카드 바깥쪽만 떨림 ────────
vec3 LeafFlutter(vec3 p)
{
    float w = aWind.y;
    if (w <= 0.0) return p;

    vec3  axis  = safeNormalize(aBranchDir, vec3(0.0, 0.0, 1.0));
    float angle = sin(uTime * 3.5 + aWind.z) * uWindStrength * 0.12 * w;
    return aPivot.xyz + rotateAxisAngle(p - aPivot.xyz, axis, angle);
}

// ── ② 가지 흔들림 : 피벗 중심 회전 ──────────────────────────
vec3 BranchSway(vec3 p)
{
    float w = aWind.x;
    if (w <= 0.0) return p;

    vec3  axis  = safeNormalize(cross(aBranchDir, vec3(0.0, 0.0, 1.0)), vec3(1.0, 0.0, 0.0));
    float angle = sin(uTime * 1.5 + aPivot.w) * uWindStrength * 0.18 * pow(w, 1.5);
    return aPivot.xyz + rotateAxisAngle(p - aPivot.xyz, axis, angle);
}

// ── ① 줄기 굽힘 : 뿌리 중심 회전, 높이² 가중치 ──────────────
//    zn은 반드시 '원래 높이'로 계산 → 같은 높이의 줄기/가지 뿌리가 같은 각도로 돈다
vec3 MainBend(vec3 p, float zn)
{
    vec3  axis  = safeNormalize(vec3(-uWindDir.y, uWindDir.x, 0.0), vec3(1.0, 0.0, 0.0));
    float angle = sin(uTime * 0.8 + 0.3) * uWindStrength * 0.08 * zn * zn;
    return rotateAxisAngle(p, axis, angle);
}

void main()
{
    vec3  p  = aPosition;
    float zn = clamp(aPosition.z / uTreeHeight, 0.0, 1.0);

    // 합성 순서 : 안쪽(잎) → 가지 → 줄기(바깥)
    // 각 층은 '휴지 상태'의 피벗을 기준으로 돌기 때문에,
    // 바깥 층이 나중에 적용되어야 안쪽 층 결과를 통째로 실어 나른다.
    p = LeafFlutter(p);
    p = BranchSway(p);
    p = MainBend(p, zn);

    vec4 worldPos = uModel * vec4(p, 1.0);
    vWorldPos     = worldPos.xyz;
    vWorldNormal  = normalize(mat3(uModel) * aNormal);
    vIsLeaf       = aWind.z > 0.0 ? 1.0 : 0.0;   // 잎만 leafPhase > 0

    gl_Position = uMVP * vec4(p, 1.0);
}
