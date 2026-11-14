#version 330 core

// ── 정점 속성 ────────────────────────────────────────────────
layout(location = 0) in vec3 aPosition;
layout(location = 1) in vec3 aNormal;
layout(location = 2) in vec4 aPivot;       // xyz = 1차 attach(줄기 위), w = 1차 위상
layout(location = 3) in vec3 aBranchDir;   // 1차 방향
layout(location = 4) in vec3 aWind;        // x = 1차 가중치, y = 잎 가중치, z = 잎 위상
layout(location = 5) in vec4 aPivot2;      // xyz = 2차 attach(1차 가지 위), w = 2차 위상
layout(location = 6) in vec4 aBranchDir2;  // xyz = 2차 방향, w = 2차 가중치
layout(location = 7) in vec2 aTexCoord;    // u = 둘레, v = 높이(줄기) / 0~1(잎)

// ── 유니폼 ──────────────────────────────────────────────────
uniform mat4  uMVP;
uniform mat4  uModel;
uniform float uTime;
uniform vec2  uWindDir;
uniform float uWindStrength;
uniform float uTreeHeight;
uniform vec2  uBarkTile;   // x=U배수, y=V배수 (잎에는 미적용)

// ── 출력 ─────────────────────────────────────────────────────
out vec3  vWorldNormal;
out vec3  vWorldPos;
out float vIsLeaf;
out vec2  vTexCoord;      // ← 추가

const vec3 UP = vec3(0.0, 0.0, 1.0);

vec3 rotateAxisAngle(vec3 p, vec3 axis, float angle)
{
    float c = cos(angle), s = sin(angle);
    return p * c + cross(axis, p) * s + axis * dot(axis, p) * (1.0 - c);
}

vec3 safeNormalize(vec3 v, vec3 fallback)
{
    float len = length(v);
    return len > 1e-4 ? v / len : fallback;
}

bool HasLevel2() { return dot(aBranchDir2.xyz, aBranchDir2.xyz) > 1e-6; }

// ── ④ 잎 떨림 : 잎이 붙은 가지(가장 안쪽 가지)의 축 기준 ─────
vec3 LeafFlutter(vec3 p)
{
    float w = aWind.y;
    if (w <= 0.0) return p;

    bool  l2    = HasLevel2();
    vec3  pivot = l2 ? aPivot2.xyz      : aPivot.xyz;
    vec3  dir   = l2 ? aBranchDir2.xyz  : aBranchDir;

    vec3  axis  = safeNormalize(dir, UP);
    float angle = sin(uTime * 3.5 + aWind.z) * uWindStrength * 0.012 * w;
    return pivot + rotateAxisAngle(p - pivot, axis, angle);
}

// ── ③ 2차 가지 흔들림 : 2차 attach 중심 ──────────────────────
vec3 SubBranchSway(vec3 p)
{
    float w = aBranchDir2.w;
    if (w <= 0.0 || !HasLevel2()) return p;

    vec3  axis  = safeNormalize(cross(aBranchDir2.xyz, UP), vec3(1.0, 0.0, 0.0));
    float angle = sin(uTime * 2.3 + aPivot2.w) * uWindStrength * 0.22 * pow(w, 1.5);
    return aPivot2.xyz + rotateAxisAngle(p - aPivot2.xyz, axis, angle);
}

// ── ② 1차 가지 흔들림 : 1차 attach 중심 ──────────────────────
vec3 BranchSway(vec3 p)
{
    float w = aWind.x;
    if (w <= 0.0) return p;

    vec3  axis  = safeNormalize(cross(aBranchDir, UP), vec3(1.0, 0.0, 0.0));
    float angle = sin(uTime * 1.5 + aPivot.w) * uWindStrength * 0.18 * pow(w, 1.5);
    return aPivot.xyz + rotateAxisAngle(p - aPivot.xyz, axis, angle);
}

// ── ① 줄기 굽힘 : 뿌리 중심 ──────────────────────────────────
vec3 MainBend(vec3 p, float zn)
{
    vec3  axis  = safeNormalize(vec3(-uWindDir.y, uWindDir.x, 0.0), vec3(1.0, 0.0, 0.0));
    float angle = sin(uTime * 0.8 + 0.3) * uWindStrength * 0.08 * zn * zn;
    return rotateAxisAngle(p, axis, angle);
}

void main()
{
    vec3 p = aPosition;

    float zn = clamp(aPivot.z / uTreeHeight, 0.0, 1.0);

    // 안쪽 → 바깥쪽
    p = LeafFlutter(p);
    p = SubBranchSway(p);
    p = BranchSway(p);
    p = MainBend(p, zn);

    vec4 worldPos = uModel * vec4(p, 1.0);
    vWorldPos     = worldPos.xyz;
    vWorldNormal  = normalize(mat3(uModel) * aNormal);
    vIsLeaf = aWind.z > 0.0 ? 1.0 : 0.0;

    if (vIsLeaf > 0.5) {
        // 잎: 타일 없이 그대로 (0~1)
        vTexCoord = aTexCoord;
    } else {
        // 줄기: 높이 정규화 후 타일 배수
        //   v = 뿌리에서 가지를 따라 잰 길이라 높이를 넘을 수 있음 → clamp 하지 않음 (텍스처 Repeat)
        float vNorm = aTexCoord.y / uTreeHeight;
        vTexCoord = vec2(aTexCoord.x * uBarkTile.x,
                         vNorm        * uBarkTile.y);
    }

    gl_Position = uMVP * vec4(p, 1.0);
}
