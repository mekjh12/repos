#version 430 core

// =====================================================================
//  TreeImpostor.vert — 숲 LOD3 임포스터 (카메라를 향하는 사각형)
//
//  ① 인스턴스: 위치·스케일·Z회전 → 임포스터 바운딩 구의 월드 중심·반지름
//  ② 사각형: 중심에서 카메라를 향하는 면 (반폭 = 반지름 × 스케일)
//  ③ 칸 선택: 시선을 모델 공간으로 되돌려 (Z회전 역) 주변 4칸 + 이중선형 가중치
//  ④ 칸마다 uv: 사각형 위의 점을 그 칸의 이미지 축에 투영 (굽기가 직교 투영이므로 선형)
//
//  칸 계산 공식은 BillBoard/Shader/ImpostorCommon.glsl (= ImpostorLayout.cs) 과 같다.
// =====================================================================

layout(location = 0) in vec2 aCorner;          // (-1,-1) (1,-1) (1,1) (-1,1)
layout(location = 8) in uint aInstanceIndex;   // visible 버퍼 (divisor 1): 번호 | LOD << 28

const uint INDEX_MASK = 0x0FFFFFFFu;

struct TreeInstance
{
    vec4 posScale;      // xyz = 월드 위치, w = 균일 스케일
    vec4 params;        // x = Z축 회전(rad), y = 바람 위상, z = 바람 배수, w = 수종 번호
};

struct TreeSpecies      // 96 B — TreeForestCull.comp 와 같게
{
    vec4  shape;        // w = 알파 컷오프
    ivec4 layers;
    vec4  lodDist;
    vec4  impSphere;    // 모델 공간 중심 xyz, 반지름 w
    ivec4 impInfo;      // x = 임포스터 레이어
    vec4  crownSphere;  // 수관 구 (모델 공간, 잎 정점만): xyz = 중심, w = 반지름
};

layout(std430, binding = 0) readonly buffer Instances { TreeInstance instances[]; };
layout(std430, binding = 2) readonly buffer Species   { TreeSpecies  species[];   };

uniform mat4  uVP;
uniform vec2  uClipDepth = vec2(0.0);      // 깊이를 구하는 두 값: 클립 z = x * w + y (Camera.ClipDepth). 0 이면 행렬의 깊이를 그대로 쓴다 (섀도맵)
uniform vec3  uCamPos;                     // 판이 바라볼 곳. 섀도맵에서는 해가 있는 쪽의 먼 점
uniform float uShadowPush = 0.0;           // 섀도맵 전용: 판을 빛이 나아가는 쪽으로 미는 거리 (바운딩 구 중심 높이의 배수)
uniform int   uDebugLodColor;

// 아틀라스 배치 (모든 수종 공통)
uniform int   uYawCount;
uniform int   uPitchCount;
uniform float uPitchMinDeg;
uniform float uPitchMaxDeg;

out vec4 vUV01;                 // 칸 0·1 의 칸 안 uv (0~1 이 칸 안)
out vec4 vUV23;                 // 칸 2·3
flat out ivec4 vFrame01;        // 칸 0·1 번호 (h, v, h, v)
flat out ivec4 vFrame23;
flat out vec4  vWeights;        // 4칸 가중치
flat out int   vLayer;
flat out vec2  vRot;            // (cos, sin) — 법선을 월드로
flat out float vAlphaCutoff;
flat out vec4  vTint;
out vec3       vWorldPos;       // 빌보드 평면 위의 월드 위치 (G버퍼 위치·선형 깊이)

// ── 칸 계산 (ImpostorCommon.glsl 과 같음) ─────────────────────
vec2 DirToFrame(vec3 dir)
{
    float yaw = degrees(atan(dir.y, dir.x));
    if (yaw < 0.0) yaw += 360.0;
    float fh = yaw / 360.0 * float(uYawCount);
    if (fh >= float(uYawCount)) fh -= float(uYawCount);

    float pitch = degrees(asin(clamp(dir.z / max(length(dir), 1e-6), -1.0, 1.0)));
    float range = uPitchMaxDeg - uPitchMinDeg;
    float fv = (uPitchCount <= 1 || range <= 0.0)
        ? 0.0
        : clamp((pitch - uPitchMinDeg) / range * float(uPitchCount - 1), 0.0, float(uPitchCount - 1));
    return vec2(fh, fv);
}

vec3 FrameToDir(ivec2 frame)
{
    float yaw = radians(360.0 * float(frame.x) / float(uYawCount));
    float pitch = radians(uPitchCount <= 1
        ? uPitchMinDeg
        : uPitchMinDeg + (uPitchMaxDeg - uPitchMinDeg) * float(frame.y) / float(uPitchCount - 1));
    float cp = cos(pitch);
    return vec3(cp * cos(yaw), cp * sin(yaw), sin(pitch));
}

// 이미지 축 (gluLookAt, 위쪽 +Z). 바로 위에서 볼 때는 X 축으로 대신.
void FrameBasis(vec3 dir, out vec3 right, out vec3 up)
{
    vec3 f = -dir;
    vec3 r = cross(f, vec3(0.0, 0.0, 1.0));
    right = dot(r, r) > 1e-8 ? normalize(r) : vec3(1.0, 0.0, 0.0);
    up    = cross(right, f);
}

ivec2 WrapFrame(ivec2 frame)
{
    frame.x = ((frame.x % uYawCount) + uYawCount) % uYawCount;
    frame.y = clamp(frame.y, 0, uPitchCount - 1);
    return frame;
}

// 모델 공간 점 p (중심 기준) → 칸 안 uv (반지름 R 이 0~1 범위)
vec2 FrameUV(ivec2 frame, vec3 p, float R)
{
    vec3 right, up;
    FrameBasis(FrameToDir(frame), right, up);
    return vec2(dot(p, right), dot(p, up)) / (2.0 * R) + 0.5;
}

void main()
{
    TreeInstance inst = instances[aInstanceIndex & INDEX_MASK];
    TreeSpecies  sp   = species[int(inst.params.w + 0.5)];

    float s  = inst.posScale.w;
    float cr = cos(inst.params.x);
    float sr = sin(inst.params.x);

    // ── ① 월드 중심·반지름 ──────────────────────────────────
    vec3  lc      = sp.impSphere.xyz * s;
    vec3  centerW = inst.posScale.xyz + vec3(cr * lc.x - sr * lc.y, sr * lc.x + cr * lc.y, lc.z);
    float R       = max(sp.impSphere.w, 1e-4);          // 모델 공간 반지름
    float Rw      = R * s;                              // 월드 반지름

    // ── ② 카메라를 향하는 사각형 ────────────────────────────
    vec3 toCam = uCamPos - centerW;
    vec3 dirW  = dot(toCam, toCam) > 1e-8 ? normalize(toCam) : vec3(1.0, 0.0, 0.0);
    vec3 rightW, upW;
    FrameBasis(dirW, rightW, upW);
    vec3 offsetW = (aCorner.x * rightW + aCorner.y * upW) * Rw;
    vWorldPos    = centerW + offsetW;
    gl_Position  = uVP * vec4(vWorldPos - dirW * (uShadowPush * lc.z), 1.0);
    if (uClipDepth.y != 0.0) gl_Position.z = uClipDepth.x * gl_Position.w + uClipDepth.y;      // 땅과 같은 식 (inc_camera.glsl)

    // ── ③ 모델 공간 시선 → 4칸 + 가중치 ─────────────────────
    vec3 dirM = vec3( cr * dirW.x + sr * dirW.y,
                     -sr * dirW.x + cr * dirW.y,
                      dirW.z);
    vec2  f    = DirToFrame(dirM);
    ivec2 base = ivec2(floor(f));
    vec2  t    = f - vec2(base);
    ivec2 f0 = WrapFrame(base);
    ivec2 f1 = WrapFrame(base + ivec2(1, 0));
    ivec2 f2 = WrapFrame(base + ivec2(0, 1));
    ivec2 f3 = WrapFrame(base + ivec2(1, 1));
    vWeights = vec4((1.0 - t.x) * (1.0 - t.y), t.x * (1.0 - t.y), (1.0 - t.x) * t.y, t.x * t.y);
    vFrame01 = ivec4(f0, f1);
    vFrame23 = ivec4(f2, f3);

    // ── ④ 칸마다 uv: 사각형 점을 모델 공간으로 (Z회전 역, 스케일 역) ──
    vec3 offsetM = vec3( cr * offsetW.x + sr * offsetW.y,
                        -sr * offsetW.x + cr * offsetW.y,
                         offsetW.z) / s;
    vUV01 = vec4(FrameUV(f0, offsetM, R), FrameUV(f1, offsetM, R));
    vUV23 = vec4(FrameUV(f2, offsetM, R), FrameUV(f3, offsetM, R));

    vLayer       = sp.impInfo.x;
    vRot         = vec2(cr, sr);
    vAlphaCutoff = sp.shape.w;
    vTint        = uDebugLodColor == 1 ? vec4(0.25, 0.45, 1.00, 0.65) : vec4(1.0, 1.0, 1.0, 0.0);   // LOD3 = 파랑
}
