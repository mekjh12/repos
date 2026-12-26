//? #version 450 core
// ══════════════════════════════════════════════════════════════
//  inc_crop.glsl — 작물의 때. 절기에서 벼의 키, 색, 벤 자리를 정한다
//
//  심기(crop_place.comp)는 때를 모른다. 고르기, 그리기, 땅색이 이 식을 함께 읽어, 절기가 바뀌면 다시 심지 않고 바로 바뀐다
//  배미마다 땅빛 번호(0 ~ 7)로 때가 조금씩 다르다. 일찍 모를 낸 논을 먼저 벤다
//
//  절기  | 망종 8  | 하지 9 ~ 대서 11 | 처서 13    | 추분 15    | 한로 16       | 상강 17      | 입동 18
//  논    | 모내기  | 푸르게 자란다    | 이삭이 팬다 | 누레진다   | 황금빛. 베기 시작 | 절반을 벴다 | 다 벴다
//  볏단은 벤 뒤 한 절기 남짓 논에 서 있다
//
//  C# : Clock.TermTime (PlantRenderer, NearTerrainRenderer 가 올린다)
// ══════════════════════════════════════════════════════════════
#ifndef INC_CROP_GLSL
#define INC_CROP_GLSL

uniform float uCropTerm = -1.0;             // 지금의 절기 (0 = 입춘 ~ 24). 음수 = 작물이 아닌 층

const uint  CROP_SHEAF   = 2u;              // 모양 번호 : 볏단. 0, 1 은 벼. C# : PlantMeshBuilder.RICE_VARIANTS 와 같게
const float RICE_HILL    = 0.125;           // 포기 묶음의 가운데에서 벼 한 포기까지 (m). C# : PlantMeshBuilder.RICE_HILL 과 같게

// ── 색 (포기와 먼 땅이 함께 쓴다) ────────────────────────────
const vec3 RICE_YOUNG = vec3(0.330, 0.460, 0.110);      // 갓 낸 모
const vec3 RICE_GREEN = vec3(0.195, 0.345, 0.070);      // 한여름의 잎
const vec3 RICE_GOLD  = vec3(0.565, 0.455, 0.170);      // 익은 잎
const vec3 EAR_GREEN  = vec3(0.300, 0.400, 0.120);      // 갓 팬 이삭
const vec3 EAR_GOLD   = vec3(0.690, 0.535, 0.215);      // 익은 이삭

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