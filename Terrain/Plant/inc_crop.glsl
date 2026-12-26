//? #version 450 core
// ══════════════════════════════════════════════════════════════
//  inc_crop.glsl — 작물의 때. 절기에서 벼와 밭작물의 키, 색, 거둔 자리를 정한다
//
//  심기(crop_place.comp)는 때를 모른다. 고르기, 그리기, 땅색이 이 식을 함께 읽어, 절기가 바뀌면 다시 심지 않고 바로 바뀐다
//  배미마다 땅빛 번호(0 ~ 7)로 때가 조금씩 다르다. 일찍 모를 낸 논을 먼저 벤다
//
//  절기  | 망종 8  | 하지 9 ~ 대서 11 | 처서 13    | 추분 15    | 한로 16       | 상강 17      | 입동 18
//  논    | 모내기  | 푸르게 자란다    | 이삭이 팬다 | 누레진다   | 황금빛. 베기 시작 | 절반을 벴다 | 다 벴다
//  볏단은 벤 뒤 한 절기 남짓 논에 서 있다
//
//  밭은 땅빛 번호가 작물도 정한다
//  번호     | 작물                 | 심기        | 거두기
//  1, 4, 7  | 콩                   | 하지 9      | 상강 17 ~ 입동 18 (추분부터 누레진다)
//  2, 5     | 수수                 | 입하 6      | 상강 17 ~ 입동 18 (입추에 이삭이 팬다)
//  0, 3, 6  | 고추 -> 배추, 무, 배추 | 입하 6, 처서 13 | 처서 13 무렵, 소설 19
//
//  C# : Clock.TermTime (PlantRenderer, NearTerrainRenderer 가 올린다)
// ══════════════════════════════════════════════════════════════
#ifndef INC_CROP_GLSL
#define INC_CROP_GLSL

uniform float uCropTerm = -1.0;             // 지금의 절기 (0 = 입춘 ~ 24). 음수 = 작물이 아닌 층

// 모양 번호. 0, 1 은 벼. C# : PlantMeshBuilder.AddCropLayer 와 같게
const uint  CROP_SHEAF    = 2u;             // 볏단
const uint  CROP_BEAN     = 3u;             // 콩
const uint  CROP_SORGHUM  = 4u;             // 수수
const uint  CROP_PEPPER   = 5u;             // 고추
const uint  CROP_CABBAGE  = 6u;             // 배추
const uint  CROP_RADISH   = 7u;             // 무

const float RICE_HILL     = 0.125;          // 묶음의 가운데에서 한 포기까지 (m). 벼는 네 포기, 수수와 무는 두 포기이다. C# : PlantMeshBuilder.RICE_HILL 과 같게
const float SORGHUM_TOP   = 2.10;           // 수수의 키 (m, 크기 1)

// ── 색 (포기와 먼 땅이 함께 쓴다) ────────────────────────────
const vec3 RICE_YOUNG = vec3(0.330, 0.460, 0.110);      // 갓 낸 모
const vec3 RICE_GREEN = vec3(0.195, 0.345, 0.070);      // 한여름의 잎
const vec3 RICE_GOLD  = vec3(0.565, 0.455, 0.170);      // 익은 잎
const vec3 EAR_GREEN  = vec3(0.300, 0.400, 0.120);      // 갓 팬 이삭
const vec3 EAR_GOLD   = vec3(0.690, 0.535, 0.215);      // 익은 이삭

const vec3 BEAN_GREEN     = vec3(0.190, 0.310, 0.075);  // 콩잎
const vec3 BEAN_GOLD      = vec3(0.610, 0.480, 0.130);  // 누레진 콩잎
const vec3 BEAN_BROWN     = vec3(0.400, 0.300, 0.150);  // 거두기 전의 마른 콩
const vec3 SORGHUM_GREEN  = vec3(0.220, 0.345, 0.095);  // 수수의 잎과 대
const vec3 SORGHUM_DRY    = vec3(0.545, 0.445, 0.220);  // 마른 수수의 잎
const vec3 GRAIN_GREEN    = vec3(0.370, 0.400, 0.150);  // 갓 팬 수수 이삭
const vec3 GRAIN_RED      = vec3(0.330, 0.150, 0.085);  // 익은 수수 이삭
const vec3 PEPPER_GREEN   = vec3(0.140, 0.265, 0.075);  // 고춧잎
const vec3 FRUIT_GREEN    = vec3(0.160, 0.330, 0.060);  // 풋고추
const vec3 FRUIT_RED      = vec3(0.640, 0.060, 0.030);  // 붉은 고추
const vec3 CABBAGE_GREEN  = vec3(0.215, 0.365, 0.115);  // 배추의 겉잎
const vec3 CABBAGE_PALE   = vec3(0.610, 0.655, 0.340);  // 배추의 속잎과 잎줄기
const vec3 RADISH_GREEN   = vec3(0.180, 0.340, 0.085);  // 무청
const vec3 ROOT_WHITE     = vec3(0.740, 0.760, 0.600);  // 무의 뿌리
const vec3 ROOT_GREEN     = vec3(0.420, 0.560, 0.230);  // 흙 위로 나온 무의 윗부분

// 논 한 배미의 벼
struct RiceStage
{
    float cut;          // 벼가 서 있지 않은가 (1 = 벤 논이나 모내기 전)
    float stubble;      // 그루터기가 남은 정도 (0 ~ 1). 봄에 논을 갈면 없어진다
    float sheaf;        // 볏단이 서 있는가 (0, 1)
    float height;       // 키 (다 자란 것 = 1)
    float spread;       // 포기가 벌어진 정도 (다 자란 것 = 1)
    float eared;        // 이삭이 팼는가 (0, 1)
    float dry;          // 색 : -1 = 어린 모, 0 = 푸름, 1 = 다 익음
};

// tone = 배미의 땅빛 번호 (0 ~ 7), term = 절기 (0 ~ 24)
RiceStage GetRiceStage(float tone, float term)
{
    float luck    = mod(floor(tone + 0.5) * 5.0 + 3.0, 8.0);        // 이른 논(0) ~ 늦은 논(7)
    float plantAt = 7.55 + luck * 0.11;
    float cutAt   = 15.70 + luck * 0.328;
    float age     = term - plantAt;

    RiceStage s;
    s.cut     = age < 0.0 || term >= cutAt ? 1.0 : 0.0;
    s.stubble = term >= cutAt ? 1.0 : s.cut * (1.0 - smoothstep(4.0, 6.0, term));
    s.sheaf   = term >= cutAt && term < cutAt + 1.4 ? 1.0 : 0.0;
    s.height  = mix(0.24, 1.0, smoothstep(0.0, 5.0, age));
    s.spread  = mix(0.35, 1.0, smoothstep(0.0, 2.8, age));
    s.eared   = term >= 12.4 + luck * 0.08 ? 1.0 : 0.0;
    s.dry     = smoothstep(13.0, 16.3, term + 0.3 - luck * 0.10) - (1.0 - smoothstep(0.0, 2.4, age));
    return s;
}

// 밭 한 배미의 작물
struct FieldStage
{
    uint  crop;         // 지금 서 있는 작물의 모양 번호 (0 = 빈 밭)
    float height;       // 키 (다 자란 것 = 1)
    float spread;       // 포기가 벌어진 정도 (다 자란 것 = 1)
    float fruit;        // 이삭이나 열매가 달렸는가 (0, 1)
    float dry;          // 색 : -1 = 갓 난 싹, 0 = 푸름, 1 = 다 익음 (고추는 열매만, 배추와 무는 익지 않는다)
};

FieldStage GrowCrop(uint crop, float age, float grown, float fruit, float ripe)
{
    float young = 1.0 - smoothstep(0.0, 2.0, age);
    return FieldStage(crop, mix(0.14, 1.0, smoothstep(0.0, grown, age)), mix(0.25, 1.0, smoothstep(0.0, grown * 0.85, age)), fruit, ripe - young);
}

// tone = 배미의 땅빛 번호 (0 ~ 7), term = 절기 (0 ~ 24)
FieldStage GetFieldStage(float tone, float term)
{
    int   number = int(tone + 0.5);
    int   group  = number % 3;
    float luck   = float(number / 3);           // 이른 밭(0) ~ 늦은 밭(2)
    if (group == 1)
    {
        float plantAt = 8.40 + luck * 0.25;
        if (term >= plantAt && term < 16.80 + luck * 0.35) return GrowCrop(CROP_BEAN, term - plantAt, 4.0, 0.0, smoothstep(14.4, 17.4, term - luck * 0.15));
    }
    else if (group == 2)
    {
        float plantAt = 5.60 + luck * 0.30;
        if (term >= plantAt && term < 16.60 + luck * 0.80) return GrowCrop(CROP_SORGHUM, term - plantAt, 5.5, step(11.6, term), smoothstep(11.8, 16.6, term));
    }
    else
    {
        float pullAt = 12.75 + luck * 0.20, plantAt = pullAt + 0.20;       // 고추를 걷고 김장거리를 심는다
        if (term >= 5.80 && term < pullAt) return GrowCrop(CROP_PEPPER, term - 5.80, 4.5, step(9.6, term), smoothstep(10.6, 12.1, term));
        if (term >= plantAt && term < 18.30 + luck * 0.20) return GrowCrop(number == 3 ? CROP_RADISH : CROP_CABBAGE, term - plantAt, 3.4, 1.0, 0.0);
    }
    return FieldStage(0u, 0.0, 0.0, 0.0, 0.0);
}

// 콩잎의 색. 누레졌다가 갈색으로 마른다
vec3 GetBeanColor(float dry)
{
    return mix(mix(BEAN_GREEN, BEAN_GOLD, smoothstep(0.05, 0.65, dry)), BEAN_BROWN, smoothstep(0.70, 1.0, dry));
}

// 갓 난 싹은 연하다
vec3 GetSproutColor(vec3 color, float dry)
{
    return mix(color, color * vec3(1.55, 1.30, 1.35), clamp(-dry, 0.0, 1.0));
}

// 멀리서 본 밭작물의 색 (잎과 열매를 섞은 것). a = 포기가 땅을 덮는 비율
vec4 GetFieldCropColor(FieldStage stage)
{
    float ripe = clamp(stage.dry, 0.0, 1.0);
    vec4  crop = stage.crop == CROP_BEAN    ? vec4(GetBeanColor(ripe), 0.90)
               : stage.crop == CROP_SORGHUM ? vec4(mix(mix(SORGHUM_GREEN, SORGHUM_DRY, smoothstep(0.55, 1.1, ripe)), mix(GRAIN_GREEN, GRAIN_RED, ripe), 0.30 * stage.fruit), 0.85)
               : stage.crop == CROP_PEPPER  ? vec4(mix(PEPPER_GREEN, mix(FRUIT_GREEN, FRUIT_RED, ripe), 0.10 * stage.fruit), 0.75)
               : stage.crop == CROP_CABBAGE ? vec4(mix(CABBAGE_GREEN, CABBAGE_PALE, 0.25), 0.75) : vec4(RADISH_GREEN, 0.70);
    return vec4(GetSproutColor(crop.rgb, stage.dry), crop.a * stage.spread);
}

// 벼 잎의 색
vec3 GetRiceLeafColor(float dry)
{
    return dry < 0.0 ? mix(RICE_GREEN, RICE_YOUNG, min(-dry, 1.0)) : mix(RICE_GREEN, RICE_GOLD, min(dry, 1.0));
}

// 이삭의 색
vec3 GetRiceEarColor(float dry)
{
    return mix(EAR_GREEN, EAR_GOLD, clamp(dry, 0.0, 1.0));
}

// 배미마다 조금 다른 밝기 (땅과 벼가 같이 밝고 어둡다)
float GetCropTone(float tone)
{
    return 0.90 + 0.20 * tone / 7.0;
}

#endif
