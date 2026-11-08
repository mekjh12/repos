#version 330 core

// ── per-vertex (TreeMeshBuilder2 와 동일) ───────────────────
layout(location = 0) in vec3 aPosition;
layout(location = 1) in vec3 aNormal;
layout(location = 2) in vec4 aPivot;       // xyz = 1차 attach, w = 1차 위상
layout(location = 3) in vec3 aBranchDir;
layout(location = 4) in vec3 aWind;        // x=1차가중치, y=잎가중치, z=잎위상
layout(location = 5) in vec4 aPivot2;      // xyz = 2차 attach, w = 2차 위상
layout(location = 6) in vec4 aBranchDir2;  // xyz = 2차 방향, w = 2차 가중치

// ── per-instance ─────────────────────────────────────────────
layout(location = 7)  in vec4 iModelRow0;  // Model matrix 열0~3
layout(location = 8)  in vec4 iModelRow1;
layout(location = 9)  in vec4 iModelRow2;
layout(location = 10) in vec4 iModelRow3;
layout(location = 11) in vec2 iWindOffset; // x=시간위상, y=세기스케일

// ── 유니폼 ──────────────────────────────────────────────────
uniform mat4  uVP;             // View * Projection (uMVP 대신)
uniform float uTime;
uniform vec2  uWindDir;
uniform float uWindStrength;
uniform float uTreeHeight;

// ── 출력 ────────────────────────────────────────────────────
out vec3  vWorldNormal;
out vec3  vWorldPos;
out float vIsLeaf;

// ── 헬퍼 ────────────────────────────────────────────────────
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

vec3 LeafFlutter(vec3 p, float t, float strength)
{
    float w = aWind.y;
    if (w <= 0.0) return p;

    vec3  pivot = HasLevel2() ? aPivot2.xyz     : aPivot.xyz;
    vec3  dir   = HasLevel2() ? aBranchDir2.xyz : aBranchDir;
    vec3  axis  = safeNormalize(dir, UP);
    float angle = sin(t * 3.5 + aWind.z) * strength * 0.12 * w;
    return pivot + rotateAxisAngle(p - pivot, axis, angle);
}

vec3 SubBranchSway(vec3 p, float t, float strength)
{
    float w = aBranchDir2.w;
    if (w <= 0.0 || !HasLevel2()) return p;

    vec3  axis  = safeNormalize(cross(aBranchDir2.xyz, UP), vec3(1.0, 0.0, 0.0));
    float angle = sin(t * 2.3 + aPivot2.w) * strength * 0.22 * pow(w, 1.5);
    return aPivot2.xyz + rotateAxisAngle(p - aPivot2.xyz, axis, angle);
}

vec3 BranchSway(vec3 p, float t, float strength)
{
    float w = aWind.x;
    if (w <= 0.0) return p;

    vec3  axis  = safeNormalize(cross(aBranchDir, UP), vec3(1.0, 0.0, 0.0));
    float angle = sin(t * 1.5 + aPivot.w) * strength * 0.18 * pow(w, 1.5);
    return aPivot.xyz + rotateAxisAngle(p - aPivot.xyz, axis, angle);
}

vec3 MainBend(vec3 p, float zn, float t, float strength)
{
    vec3  axis  = safeNormalize(vec3(-uWindDir.y, uWindDir.x, 0.0), vec3(1.0, 0.0, 0.0));
    float angle = sin(t * 0.8 + 0.3) * strength * 0.08 * zn * zn;
    return rotateAxisAngle(p, axis, angle);
}

void main()
{
    // 인스턴스별 시간·세기
    float t        = uTime + iWindOffset.x;
    float strength = uWindStrength * iWindOffset.y;

    vec3 p  = aPosition;
    float zn = clamp(aPivot.z / uTreeHeight, 0.0, 1.0);

    // 바람 변형 (rest-pose 기준, 안쪽→바깥쪽)
    p = LeafFlutter(p, t, strength);
    p = SubBranchSway(p, t, strength);
    p = BranchSway(p, t, strength);
    p = MainBend(p, zn, t, strength);

    // 인스턴스 모델 행렬 조립 (column-major)
    mat4 model = mat4(iModelRow0, iModelRow1, iModelRow2, iModelRow3);

    vec4 worldPos  = model * vec4(p, 1.0);
    vWorldPos      = worldPos.xyz;
    vWorldNormal   = normalize(mat3(model) * aNormal);
    vIsLeaf        = aWind.z > 0.0 ? 1.0 : 0.0;

    gl_Position = uVP * worldPos;
}
