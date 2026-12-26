//? #version 450 core
// ══════════════════════════════════════════════════════════════
//  inc_plant.glsl — 포기로 심는 풀의 자료와, 심기 / 고르기 / 그리기가 함께 쓰는 식
//
//  풀은 세 층(큰 풀, 들꽃, 낮은 잡초)이고 층마다 버퍼가 따로 있다. C# : PlantLayer, PlantField
//  셀(16 m)마다 자리(slot)가 있고, 자리마다 포기 uPlantCapacity 개의 칸이 있다. 심은 포기는 앞에서부터 채운다
// ══════════════════════════════════════════════════════════════
#ifndef INC_PLANT_GLSL
#define INC_PLANT_GLSL

const float PLANT_CELL_SIZE = 16.0;         // 셀 한 변 (m)

uniform uint uPlantCapacity = 256u;         // 셀 하나에 심을 수 있는 포기 수 (층마다 다르다)

// 포기 하나 (16 B)
struct Plant
{
    uint  place;        // 셀 안의 자리 (unorm16 × 2, 셀 한 변에 대한 비율)
    float height;       // 뿌리의 높이 (월드, m)
    uint  look;         // 방향 8비트, 크기 8비트, 마른 정도 8비트, 모양 4비트, 억새밭인 정도 4비트
    uint  slope;        // 땅의 기울기 dz/dx, dz/dy (snorm16 × 2, 2 로 나눈 값)
};

// 셀 하나 (32 B)
struct PlantCell
{
    vec4  bounds;       // xy = 셀의 원점 (월드), z = 가장 낮은 땅, w = 가장 높은 땅
    uint  count;        // 심은 포기 수
    uint  pad0, pad1, pad2;     // 32 B 로 맞춘다
};

// 포기의 모습을 푼 것
struct PlantLook
{
    float yaw;          // 방향 (라디안)
    float scale;        // 크기 (배)
    float dry;          // 마른 정도 (0 ~ 1)
    uint  variant;      // 모양 번호
    float field;        // 억새밭인 정도 (0 ~ 1). 뿌리가 땅의 색을 따라가게 한다
};

uint PackPlantLook(float yaw01, float scale, float dry, uint variant, float field)
{
    return uint(clamp(yaw01, 0.0, 1.0) * 255.0 + 0.5) | (uint(clamp(scale * 0.5, 0.0, 1.0) * 255.0 + 0.5) << 8)
         | (uint(clamp(dry, 0.0, 1.0) * 255.0 + 0.5) << 16) | (variant << 24) | (uint(clamp(field, 0.0, 1.0) * 15.0 + 0.5) << 28);
}

PlantLook UnpackPlantLook(uint bits)
{
    PlantLook look;
    look.yaw     = float(bits & 255u) * (6.2831853 / 256.0);
    look.scale   = float((bits >> 8) & 255u) * (2.0 / 255.0);
    look.dry     = float((bits >> 16) & 255u) / 255.0;
    look.variant = (bits >> 24) & 15u;
    look.field   = float(bits >> 28) / 15.0;
    return look;
}

// 포기마다 정해진 난수 (0 ~ 1). 심은 순서가 아니라 자리로 정하므로 다시 심어도 같다
float GetPlantHash(uint place)
{
    place = (place ^ 61u) ^ (place >> 16);
    place *= 9u;
    place ^= place >> 4;
    place *= 0x27d4eb2du;
    place ^= place >> 15;
    return float(place >> 8) / 16777216.0;
}

// ── 거리에 따른 크기 ─────────────────────────────────────────
uniform vec4 uPlantFade = vec4(80.0, 100.0, 45.0, 90.0);    // 가라앉기 시작과 끝 (캐릭터에서, m), 솎기 시작과 끝 (카메라에서, m)
uniform float uPlantThin = 0.5;                             // 솎기가 끝난 곳에 남는 비율 (1 = 솎지 않는다)

uniform float uPlantDensity = 1.0;                          // 심은 포기 가운데 그리는 비율 (메뉴의 풀 밀도)

// 포기의 크기 배율. x = 가로, y = 세로. y 가 0 이면 그리지 않는다
//   centerDistance = 캐릭터까지, eyeDistance = 카메라까지 (m)
//   솎아 낼 포기는 갑자기 없어지지 않고 줄어들며, 남은 포기는 빈자리만큼 넓어진다
vec2 GetPlantSize(float hash, float centerDistance, float eyeDistance)
{
    hash /= max(uPlantDensity, 0.001);
    if (hash > 1.0) return vec2(0.0);

    float keep   = mix(1.0, uPlantThin, smoothstep(uPlantFade.z, uPlantFade.w, eyeDistance));
    float remain = keep >= 1.0 ? 1.0 : clamp((keep - hash) * 12.0 + 1.0, 0.0, 1.0);
    float sink   = 1.0 - smoothstep(uPlantFade.x, uPlantFade.y, centerDistance);
    return vec2(remain * inversesqrt(keep), remain * sink);
}

#endif