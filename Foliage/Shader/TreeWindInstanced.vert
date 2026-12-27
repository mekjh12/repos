#version 430 core

#include "./../../Terrain/GpuShader/inc_wind.glsl"     // uWindFlow, GetGust() — 풀과 함께 읽는 바람

// =====================================================================
//  TreeWindInstanced.vert — GPU-driven 숲용 버텍스 셰이더
//
//  바람 계산은 TreeWind2.vert 와 동일 (계수 포함). 다른 점:
//    - 모델 행렬 대신 인스턴스 SSBO (위치·스케일·Z회전)
//    - 인스턴스마다 바람 시간 위상 / 세기 배수
//    - 월드 바람 방향을 인스턴스 회전만큼 되돌려 로컬에서 계산
//      → 회전된 나무도 모두 같은 월드 방향으로 휜다
//    - 줄기/잎 구분은 버킷(uLeafPass)으로 한다
// =====================================================================

// ── per-vertex (TreeLoader 레이아웃, stride 26 float) ───────────
layout(location = 0) in vec3 aPosition;
layout(location = 1) in vec3 aNormal;
layout(location = 2) in vec4 aPivot;       // xyz = 1차 attach(줄기 위), w = 1차 위상
layout(location = 3) in vec3 aBranchDir;   // 1차 방향
layout(location = 4) in vec3 aWind;        // x = 1차 가중치, y = 잎 가중치, z = 잎 위상
layout(location = 5) in vec4 aPivot2;      // xyz = 2차 attach(1차 가지 위), w = 2차 위상
layout(location = 6) in vec4 aBranchDir2;  // xyz = 2차 방향, w = 2차 가중치
layout(location = 7) in vec2 aTexCoord;    // u = 둘레, v = 높이(줄기) / 0~1(잎)

// ── per-instance ───────────────────────────────────────────────
//  visible 버퍼를 divisor 1 로 읽는다 (VertexAttribIPointer). 명령의 baseInstance 가 그룹 구간 시작점.
//  값 = 인스턴스 번호 (하위 28비트) | LOD 번호 (상위 4비트)  — TreeForestCull.comp 와 같게
layout(location = 8) in uint aInstanceIndex;

const uint INDEX_MASK = 0x0FFFFFFFu;
const uint LOD_SHIFT  = 28u;

// ── SSBO (TreeForestCull.comp 와 같은 구조체) ──────────────────
struct TreeInstance
{
    vec4 posScale;      // xyz = 월드 위치, w = 균일 스케일
    vec4 params;        // x = Z축 회전(rad), y = 바람 시간 위상, z = 바람 세기 배수, w = 수종 번호
};

struct TreeSpecies      // 96 B — TreeForestCull.comp 와 같게 (std430 배열 간격)
{
    vec4  shape;        // x = 나무 높이, y = 껍질 U 반복, z = 껍질 V 반복, w = 알파 컷오프
    ivec4 layers;       // x = 껍질 레이어, y = 잎 레이어, z = 첫 그룹 번호, w = 메시 LOD 개수
    vec4  lodDist;
    vec4  impSphere;    // 임포스터 바운딩 구 (모델 공간)
    ivec4 impInfo;      // x = 임포스터 레이어 (-1 = 없음), y = 명령 번호, z = visible 시작, w = 크기
    vec4  crownSphere;  // 수관 구 (모델 공간, 잎 정점만): xyz = 중심, w = 반지름
};

layout(std430, binding = 0) readonly buffer Instances { TreeInstance instances[]; };
layout(std430, binding = 2) readonly buffer Species   { TreeSpecies  species[];   };

// ── 유니폼 ──────────────────────────────────────────────────────
uniform mat4  uVP;
uniform vec2  uClipDepth = vec2(0.0);      // 깊이를 구하는 두 값: 클립 z = x * w + y (Camera.ClipDepth). 0 이면 행렬의 깊이를 그대로 쓴다 (섀도맵)
uniform float uTime;
uniform float uWindStrength;
uniform int   uLeafPass;        // 0 = 줄기 버킷, 1 = 잎 버킷
uniform int   uDebugLodColor;   // 1 = LOD별 색으로 물들임
uniform int   uWindLodMask = 3; // 비트 n = LOD n 에 바람 적용 (3 = 0b0011 → LOD 0, 1)

// ── 출력 ────────────────────────────────────────────────────────
out vec3  vWorldNormal;
out vec3  vWorldPos;
out vec3  vCrownVec;            // 잎: (월드 위치 − 수관 중심) / 수관 반지름. 면 노말과 섞을 구형 노말 방향
out vec2  vTexCoord;
out float vHeight01;
flat out int   vLayer;          // 텍스처 배열 레이어 (-1 = 텍스처 없음 → 단색)
flat out float vAlphaCutoff;
flat out vec4  vTint;           // rgb = 디버그 색, a = 섞는 양 (0 = 원래 색)

// LOD 디버그 색: 0 초록, 1 노랑, 2 빨강, 3 파랑
const vec3 LOD_COLORS[4] = vec3[4](
    vec3(0.20, 0.90, 0.20),
    vec3(1.00, 0.85, 0.10),
    vec3(1.00, 0.20, 0.15),
    vec3(0.25, 0.45, 1.00));
const float LOD_TINT_AMOUNT = 0.65;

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
vec3 LeafFlutter(vec3 p, float t, float strength)
{
    float w = aWind.y;
    if (w <= 0.0) return p;

    bool  l2    = HasLevel2();
    vec3  pivot = l2 ? aPivot2.xyz     : aPivot.xyz;
    vec3  dir   = l2 ? aBranchDir2.xyz : aBranchDir;

    vec3  axis  = safeNormalize(dir, UP);
    float angle = sin(t * 3.5 + aWind.z) * strength * 0.012 * w;
    return pivot + rotateAxisAngle(p - pivot, axis, angle);
}

// ── ③ 2차 가지 흔들림 : 2차 attach 중심 ──────────────────────
vec3 SubBranchSway(vec3 p, float t, float strength)
{
    float w = aBranchDir2.w;
    if (w <= 0.0 || !HasLevel2()) return p;

    vec3  axis  = safeNormalize(cross(aBranchDir2.xyz, UP), vec3(1.0, 0.0, 0.0));
    float angle = sin(t * 2.3 + aPivot2.w) * strength * 0.22 * pow(w, 1.5);
    return aPivot2.xyz + rotateAxisAngle(p - aPivot2.xyz, axis, angle);
}

// ── ② 1차 가지 흔들림 : 1차 attach 중심 ──────────────────────
vec3 BranchSway(vec3 p, float t, float strength)
{
    float w = aWind.x;
    if (w <= 0.0) return p;

    vec3  axis  = safeNormalize(cross(aBranchDir, UP), vec3(1.0, 0.0, 0.0));
    float angle = sin(t * 1.5 + aPivot.w) * strength * 0.18 * pow(w, 1.5);
    return aPivot.xyz + rotateAxisAngle(p - aPivot.xyz, axis, angle);
}

// ── ① 줄기 굽힘 : 뿌리 중심 (windDir 은 로컬 공간) ────────────
vec3 MainBend(vec3 p, float zn, float t, float strength, vec2 windDir)
{
    vec3  axis  = safeNormalize(vec3(-windDir.y, windDir.x, 0.0), vec3(1.0, 0.0, 0.0));
    float angle = sin(t * 0.8 + 0.3) * strength * 0.08 * zn * zn;
    return rotateAxisAngle(p, axis, angle);
}

void main()
{
    uint instIndex = aInstanceIndex & INDEX_MASK;
    uint lod       = min(aInstanceIndex >> LOD_SHIFT, 3u);

    TreeInstance inst = instances[instIndex];
    TreeSpecies  spc  = species[int(inst.params.w + 0.5)];

    float treeHeight = max(spc.shape.x, 1e-3);
    float t          = uTime + inst.params.y;

    // Z축 회전 R(θ). 월드 → 로컬 바람은 R(-θ)
    float cr = cos(inst.params.x);
    float sr = sin(inst.params.x);
    vec2  localWind = vec2( cr * uWindFlow.x + sr * uWindFlow.y,
                           -sr * uWindFlow.x + cr * uWindFlow.y);

    // ── 바람 변형 (rest-pose 기준, 안쪽 → 바깥쪽) ────────────
    vec3  p  = aPosition;
    float zn = clamp(aPivot.z / treeHeight, 0.0, 1.0);

    if (((uWindLodMask >> int(lod)) & 1) != 0)
    {
        float strength = uWindStrength * inst.params.z * (0.45 + 1.6 * GetGust(inst.posScale.xy));     // 돌풍이 지나갈 때 크게 흔들린다
        p = LeafFlutter(p, t, strength);
        p = SubBranchSway(p, t, strength);
        p = BranchSway(p, t, strength);
        p = MainBend(p, zn, t, strength, localWind);
    }

    // ── 로컬 → 월드 (스케일 → Z회전 → 이동) ──────────────────
    vec3 ps    = p * inst.posScale.w;
    vec3 world = inst.posScale.xyz + vec3(cr * ps.x - sr * ps.y,
                                          sr * ps.x + cr * ps.y,
                                          ps.z);
    vec3 n     = vec3(cr * aNormal.x - sr * aNormal.y,
                      sr * aNormal.x + cr * aNormal.y,
                      aNormal.z);

    vWorldPos    = world;
    vWorldNormal = safeNormalize(n, UP);
    vHeight01 = clamp(aPosition.z / treeHeight, 0.0, 1.0);

    // 수관 중심 (모델 → 월드, 바람 변형 없음 — 중심은 고정)
    vec3 cs = spc.crownSphere.xyz * inst.posScale.w;
    vec3 crownCenter = inst.posScale.xyz + vec3(cr * cs.x - sr * cs.y,
                                                sr * cs.x + cr * cs.y,
                                                cs.z);
    vCrownVec = (world - crownCenter) / max(spc.crownSphere.w * inst.posScale.w, 1e-3);
    vAlphaCutoff = spc.shape.w;
    vTint        = uDebugLodColor == 1 ? vec4(LOD_COLORS[lod], LOD_TINT_AMOUNT) : vec4(1.0, 1.0, 1.0, 0.0);

    if (uLeafPass == 1)
    {
        // 텍스처 배열의 행 순서가 반대일 때만. 잎 전체가 뒤집힌다
        vTexCoord = vec2(aTexCoord.x, 1.0 - aTexCoord.y);
        vLayer    = spc.layers.y;
    }
    else
    {
        // 줄기: 높이 정규화 후 타일 배수 (clamp 하지 않음 → Repeat)
        vTexCoord = vec2(aTexCoord.x * spc.shape.y,
                         aTexCoord.y / treeHeight * spc.shape.z);
        vLayer    = spc.layers.x;
    }

    gl_Position = uVP * vec4(world, 1.0);
    if (uClipDepth.y != 0.0) gl_Position.z = uClipDepth.x * gl_Position.w + uClipDepth.y;      // 땅과 같은 식 (inc_camera.glsl)
}