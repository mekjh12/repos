#version 450 core

#include "./../GpuShader/inc_camera.glsl"
#include "./../GpuShader/inc_wind.glsl"
#include "./../Plant/inc_plant.glsl"

// ══════════════════════════════════════════════════════════════
//  plant.vert — 고른 포기를 제자리에 놓고, 바람과 캐릭터에 눕힌다. 메시는 PlantMeshBuilder 가 만든다
//
//  눕히는 것은 뿌리를 중심으로 한 회전이다. 위로 갈수록 많이 돌려 휘게 하고, 밟힌 포기는 아래부터 꺾는다
//  바람은 돌풍(inc_wind.glsl)에 포기 전체가 눕고, 가까운 것만 잎끝이 따로 떤다
// ══════════════════════════════════════════════════════════════

layout(location = 0) in vec3 aPosition;     // 메시 좌표 (m). 뿌리가 z = 0
layout(location = 1) in vec3 aNormal;       // 잎의 법선
layout(location = 2) in vec4 aParam;        // x = 뿌리에서 끝까지의 비율, y = 밝기, z = 부분 (0 잎, 1 대, 2 이삭, 3 잡초), w = 잎마다의 난수
layout(location = 3) in uint aVisible;      // 포기 번호 (divisor 1)

layout(std430, binding = 12) readonly buffer Plants { Plant     plants[]; };
layout(std430, binding = 13) readonly buffer Cells  { PlantCell cells[];  };

// 눌린 자리 하나. C# : PlantTrample
struct Press
{
    vec4 place;         // xyz = 발의 자리 (월드), w = 반지름 (m)
    vec4 motion;        // xy = 보던 방향, z = 세기 (1 = 지금 선 자리, 자국은 0 까지 줄어든다)
};
layout(std430, binding = 14) readonly buffer Presses { Press presses[]; };

uniform vec3  uCenter;                      // 캐릭터 (월드)
uniform float uWindStrength = 1.0;          // 바람에 눕는 세기
uniform int   uPressCount   = 0;            // 눌린 자리의 수
uniform float uPlantTop     = 1.9;          // 포기의 높이 (m, 크기 1)

const float FLUTTER_DISTANCE = 30.0;        // 잎끝이 떠는 거리 (m)
const float PRESS_DISTANCE   = 45.0;        // 눌린 자리를 살피는 거리 (m)
const float PRESS_ANGLE      = 1.25;        // 밟힌 포기가 눕는 각도 (라디안)

out vec3 vWorldPos;
out vec3 vNormal;
out vec4 vParam;
out float vDry;
out float vField;
out float vViewDepth;

// 밟힌 만큼 눕는 쪽과 정도 (길이 0 ~ 1). 발에서 멀어지는 쪽으로 눕고, 가던 방향으로 조금 쏠린다
vec2 GetPress(vec3 root, vec2 idle)
{
    vec2  sum  = vec2(0.0);
    float most = 0.0;
    for (int i = 0; i < uPressCount; i++)
    {
        vec4  place  = presses[i].place;
        vec4  motion = presses[i].motion;
        vec2  away   = root.xy - place.xy;
        float reach  = length(away);
        if (reach >= place.w) continue;

        float amount = (1.0 - smoothstep(place.w * 0.30, place.w, reach)) * motion.z
                     * (1.0 - smoothstep(0.5, 1.1, abs(root.z - place.z)));     // 뛰어오르거나 위층에 있으면 누르지 않는다
        sum += (away / place.w + motion.xy * 0.6) * amount;
        most = max(most, amount);
    }
    float size = length(sum);
    return (size > 1.0e-3 ? sum / size : idle) * most;
}

// 뿌리를 중심으로 way 쪽으로 angle 만큼 돌린다
vec3 Lean(vec3 v, vec2 way, float angle)
{
    float s = sin(angle), c = cos(angle);
    float along = dot(v.xy, way);
    return vec3(v.xy + way * (along * (c - 1.0) + v.z * s), v.z * c - along * s);
}

void main()
{
    Plant plant = plants[aVisible];
    PlantLook look = UnpackPlantLook(plant.look);
    vec3 root = vec3(cells[aVisible / uPlantCapacity].bounds.xy + unpackUnorm2x16(plant.place) * PLANT_CELL_SIZE, plant.height);

    float eyeDistance = distance(root, cameraPos);
    float hash = GetPlantHash(plant.place);
    vec2  size = GetPlantSize(hash, distance(root.xy, uCenter.xy), eyeDistance) * look.scale;
    size.y *= smoothstep(0.5, 1.6, distance(cameraPos, root + vec3(0.0, 0.0, look.scale)));     // 카메라를 덮는 포기는 줄인다

    float c = cos(look.yaw), s = sin(look.yaw);
    vec3 p = aPosition * vec3(size.x, size.x, size.y);
    p.xy = vec2(c * p.x - s * p.y, s * p.x + c * p.y);
    vec3 n = vec3(c * aNormal.x - s * aNormal.y, s * aNormal.x + c * aNormal.y, aNormal.z);

    // ── 바람 ─────────────────────────────────────────────────
    float gust  = GetGust(root.xy);
    float phase = hash * 6.2831853;
    float clock = uWindFlow.w;
    vec2  wind  = uWindFlow.xy;
    vec2  flank = vec2(-wind.y, wind.x);
    vec2  bend  = wind  * (0.05 + 0.45 * gust + sin(clock * (1.7 + 0.8 * hash) + phase) * (0.02 + 0.07 * gust))
                + flank * (sin(clock * (1.3 + 0.6 * hash) + phase * 2.0) * (0.02 + 0.05 * gust));

    float rise = clamp(aPosition.z / uPlantTop, 0.0, 1.0);      // 뿌리에서 끝까지 (0 ~ 1)
    if (eyeDistance < FLUTTER_DISTANCE)
    {
        float flutter = sin(clock * (5.0 + 3.0 * aParam.w) + aParam.w * 40.0 + phase) * (0.015 + 0.07 * gust);
        bend += flank * (flutter * aParam.x * (1.0 - eyeDistance / FLUTTER_DISTANCE));
    }
    bend *= uWindStrength;

    // ── 밟힘 ─────────────────────────────────────────────────
    vec2  press   = eyeDistance < PRESS_DISTANCE ? GetPress(root, vec2(c, s)) : vec2(0.0);
    float pressed = length(press);
    bend = bend * (1.0 - pressed) + press * PRESS_ANGLE;

    float angle = length(bend);
    if (angle > 1.0e-4)
    {
        vec2  way    = bend / angle;
        float turned = angle * pow(rise, mix(0.8, 0.25, pressed));
        float keep   = min(p.z, (0.03 + 0.12 * aParam.w) * size.y);     // 누운 잎이 땅속으로 들어가지 않게 남기는 높이
        p   = Lean(p, way, turned);
        p.z = max(p.z, keep);
        n   = Lean(n, way, turned);
    }

    p.z += dot(unpackSnorm2x16(plant.slope) * 2.0, p.xy) * mix(1.0, 0.4, aParam.x * (1.0 - pressed));   // 뿌리는 땅의 기울기를 따르고 끝은 덜 따른다

    vWorldPos  = root + p;
    vNormal    = n;
    vParam     = aParam;
    vParam.y  *= 1.0 + (gust - 0.35) * 0.25 * rise * min(uWindStrength, 1.0) * (1.0 - pressed);     // 돌풍에 뒤집힌 잎이 밝다. 멀리서도 물결이 보인다
    vDry       = look.dry;
    vField     = look.field;
    vViewDepth = (camera.view * vec4(vWorldPos, 1.0)).z;
    gl_Position = camera.vp * vec4(vWorldPos, 1.0);
}