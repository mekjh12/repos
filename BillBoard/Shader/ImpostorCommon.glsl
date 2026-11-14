// =====================================================================
//  ImpostorCommon.glsl — 임포스터 칸 계산 (ImpostorLayout.cs 와 같은 공식)
//
//  런타임 셰이더에 이 함수들을 그대로 복사해서 쓴다
//  (ShaderProgramBase 가 #include 를 지원하지 않으므로).
//
//  좌표계: Z 가 위쪽.  dir = 바운딩 구 중심 → 카메라 (모델 공간 단위 벡터)
//  칸 (h, v): yaw = 360° · h / yawCount
//             pitch = pitchMin + (pitchMax − pitchMin) · v / (pitchCount − 1)
//  칸 (h, v) 의 텍스처 좌표 = ((h, v) + 칸 안 uv) / (yawCount, pitchCount)
// =====================================================================

const float IMP_PI = 3.14159265358979;

struct ImpostorLayout
{
    int   yawCount;
    int   pitchCount;
    float pitchMinDeg;
    float pitchMaxDeg;
};

// 방향 → 칸 좌표 (실수). x ∈ [0, yawCount) (끝에서 처음으로 이어짐), y ∈ [0, pitchCount − 1]
vec2 ImpostorDirToFrame(ImpostorLayout L, vec3 dir)
{
    float yaw = degrees(atan(dir.y, dir.x));
    if (yaw < 0.0) yaw += 360.0;
    float fh = yaw / 360.0 * float(L.yawCount);
    if (fh >= float(L.yawCount)) fh -= float(L.yawCount);

    float pitch = degrees(asin(clamp(dir.z / max(length(dir), 1e-6), -1.0, 1.0)));
    float range = L.pitchMaxDeg - L.pitchMinDeg;
    float fv = (L.pitchCount <= 1 || range <= 0.0)
        ? 0.0
        : clamp((pitch - L.pitchMinDeg) / range * float(L.pitchCount - 1), 0.0, float(L.pitchCount - 1));
    return vec2(fh, fv);
}

// 칸 번호 → 그 칸을 구울 때의 방향
vec3 ImpostorFrameToDir(ImpostorLayout L, ivec2 frame)
{
    float yaw = radians(360.0 * float(frame.x) / float(L.yawCount));
    float pitch = radians(L.pitchCount <= 1
        ? L.pitchMinDeg
        : L.pitchMinDeg + (L.pitchMaxDeg - L.pitchMinDeg) * float(frame.y) / float(L.pitchCount - 1));
    float cp = cos(pitch);
    return vec3(cp * cos(yaw), cp * sin(yaw), sin(pitch));
}

// 칸 이미지의 오른쪽(+u)·위쪽(+v) 축 (gluLookAt, 위쪽 벡터 +Z)
void ImpostorFrameBasis(vec3 dir, out vec3 right, out vec3 up)
{
    vec3 f = -dir;
    right = normalize(cross(f, vec3(0.0, 0.0, 1.0)));
    up    = cross(right, f);
}

// 칸 번호를 범위 안으로 (가로는 감기, 세로는 고정)
ivec2 ImpostorWrapFrame(ImpostorLayout L, ivec2 frame)
{
    frame.x = ((frame.x % L.yawCount) + L.yawCount) % L.yawCount;
    frame.y = clamp(frame.y, 0, L.pitchCount - 1);
    return frame;
}

// 칸 + 칸 안 uv(0~1) → 아틀라스 텍스처 좌표
vec2 ImpostorAtlasUV(ImpostorLayout L, ivec2 frame, vec2 localUV)
{
    return (vec2(frame) + clamp(localUV, 0.0, 1.0)) / vec2(float(L.yawCount), float(L.pitchCount));
}

// 주변 4칸과 이중선형 가중치 (칸 사이 블렌딩용)
//   frames[0] = (h0, v0), [1] = (h1, v0), [2] = (h0, v1), [3] = (h1, v1)
void ImpostorBlendFrames(ImpostorLayout L, vec2 f, out ivec2 frames[4], out vec4 weights)
{
    ivec2 base = ivec2(floor(f));
    vec2  t    = f - vec2(base);
    frames[0] = ImpostorWrapFrame(L, base);
    frames[1] = ImpostorWrapFrame(L, base + ivec2(1, 0));
    frames[2] = ImpostorWrapFrame(L, base + ivec2(0, 1));
    frames[3] = ImpostorWrapFrame(L, base + ivec2(1, 1));
    weights = vec4((1.0 - t.x) * (1.0 - t.y), t.x * (1.0 - t.y), (1.0 - t.x) * t.y, t.x * t.y);
}
