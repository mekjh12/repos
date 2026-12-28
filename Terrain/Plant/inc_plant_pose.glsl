//? #version 450 core
// ══════════════════════════════════════════════════════════════
//  inc_plant_pose.glsl — 고른 포기를 제자리에 놓고, 바람과 캐릭터에 눕힌다. 화면(plant.vert)과 섀도맵(plant_shadow.vert)이 함께 쓴다
//
//  눕히는 것은 뿌리를 중심으로 한 회전이다. 위로 갈수록 많이 돌려 휘게 하고, 밟힌 포기는 아래부터 꺾는다
//  바람은 돌풍(inc_wind.glsl)에 포기 전체가 눕고, 가까운 것만 잎끝이 따로 떤다
//  ! 카메라 UBO 의 카메라 자리로 거리를 잰다. 섀도맵에 그릴 때도 화면의 카메라여야 한다
//  C# : PlantPoseShader
// ══════════════════════════════════════════════════════════════
#ifndef INC_PLANT_POSE_GLSL
#define INC_PLANT_POSE_GLSL

#include "./../GpuShader/inc_camera.glsl"
#include "./../GpuShader/inc_wind.glsl"
#include "./../Plant/inc_plant.glsl"
#include "./../Plant/inc_crop.glsl"      // GetRiceStage(), GetFieldStage() — 작물의 때

layout(location = 0) in vec3 aPosition;     // 메시 좌표 (m). 뿌리가 z = 0
layout(location = 1) in vec3 aNormal;       // 잎의 법선
layout(location = 2) in vec4 aParam;        // x = 뿌리에서 끝까지의 비율, y = 밝기, z = 부분 (plant.frag 의 PART_*), w = 잎마다의 난수 (벼, 수수, 무는 (포기 번호 + 난수) / 4)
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

// 정점 하나를 놓은 결과
struct PlantPose
{
    vec3  world;        // 자리 (월드)
    vec3  normal;       // 법선
    float gust;         // 돌풍의 세기 (0 ~ 1)
    float rise;         // 뿌리에서 끝까지 (0 ~ 1)
    float pressed;      // 밟힌 정도 (0 ~ 1)
    float dry;          // 마른 정도 (0 ~ 1). 작물은 익은 정도 (-1 = 어린 모, 1 = 다 익음)
    float field;        // 억새밭인 정도 (0 ~ 1). 작물은 배미의 땅빛 번호 / 15
};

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

// 정점 하나를 놓는다. shrink = 포기가 가늘어지기 시작하는 거리와 없어지는 거리 (카메라에서, m)
PlantPose GetPlantPose(vec2 shrink)
{
    Plant plant = plants[aVisible];
    PlantLook look = UnpackPlantLook(plant.look);
    vec3 root = vec3(cells[aVisible / uPlantCapacity].bounds.xy + unpackUnorm2x16(plant.place) * PLANT_CELL_SIZE, plant.height);

    float eyeDistance = distance(root, cameraPos);
    float hash = GetPlantHash(plant.place);
    vec2  size = GetPlantSize(hash, distance(root.xy, uCenter.xy), eyeDistance) * look.scale;
    size.x *= 1.0 - smoothstep(shrink.x, shrink.y, eyeDistance);
    size.y *= smoothstep(0.5, 1.6, distance(cameraPos, root + vec3(0.0, 0.0, look.scale)));     // 카메라를 덮는 포기는 줄인다

    float c = cos(look.yaw), s = sin(look.yaw);
    vec3 p = aPosition;
    bool isCrop = uCropTerm >= 0.0, isSheaf = isCrop && look.variant == CROP_SHEAF;
    if (isCrop && look.variant > CROP_SHEAF)
    {
        // 밭작물 : 수수와 무는 두 포기가 줄을 따라 선다
        FieldStage stage = GetFieldStage(look.field * 15.0, uCropTerm);
        bool isPair = look.variant == CROP_SORGHUM || look.variant == CROP_RADISH;
        vec2 center = vec2(!isPair ? 0.0 : aParam.w < 0.25 ? -RICE_HILL : RICE_HILL, 0.0);
        int  part   = int(aParam.z + 0.5);
        p.xy  = center + (p.xy - center) * stage.spread;
        p.z  *= stage.height;
        if (stage.fruit < 0.5 && (part == 14 || part == 16)) p = vec3(center, 0.0);     // 아직 나지 않은 이삭과 열매 (PART_GRAIN, PART_FRUIT)
        look.dry = clamp(stage.dry + (look.dry - 0.5) * 0.16, -1.0, 1.0);
    }
    else if (isCrop && !isSheaf)
    {
        // 벼 : 절기에 맞는 키와 폭. 폭은 네 포기가 저마다의 뿌리에서 벌어진다
        RiceStage stage = GetRiceStage(look.field * 15.0, uCropTerm);
        int  hill   = int(aParam.w * 4.0);
        vec2 center = vec2((hill & 1) != 0 ? RICE_HILL : -RICE_HILL, (hill & 2) != 0 ? RICE_HILL : -RICE_HILL);
        p.xy  = center + (p.xy - center) * stage.spread;
        p.z  *= stage.height;
        if (stage.eared < 0.5 && aParam.z > 9.5) p = vec3(center, 0.0);         // 아직 패지 않은 이삭
        look.dry = clamp(stage.dry + (look.dry - 0.5) * 0.12, -1.0, 1.0);       // 포기마다 조금 이르고 늦다
    }
    if (isSheaf) look.dry = 1.0;
    p *= vec3(size.x, size.x, size.y);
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
    bool isStone = aParam.z > 19.5;             // 강돌 (PART_STONE). 바람과 발길에 움직이지 않는다
    bend *= isSheaf || isStone ? 0.0 : uWindStrength;

    // ── 밟힘 ─────────────────────────────────────────────────
    vec2  press   = eyeDistance < PRESS_DISTANCE && !isSheaf && !isStone ? GetPress(root, vec2(c, s)) : vec2(0.0);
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

    PlantPose pose;
    pose.world   = root + p;
    pose.normal  = n;
    pose.gust    = gust;
    pose.rise    = rise;
    pose.pressed = pressed;
    pose.dry     = look.dry;
    pose.field   = look.field;
    return pose;
}

#endif