// ══════════════════════════════════════════════════════════════
//  inc_structure_look.glsl — 건물마다 다른 색과 낡은 정도
//
//  겉모습 번호(Building.Look, 12비트)를 4비트씩 셋으로 나누어 쓴다
//    - 나이 : 나무가 바래고 벽에 때가 탄다
//    - 흙빛 : 황토와 돌의 빛깔 (붉은 흙 ~ 잿빛 흙)
//    - 지붕 : 새로 이은 정도. 초가는 해마다 새로 덮으므로 집의 나이와 따로 간다
//  재질의 색에 곱하는 값만 바꾸므로 가까운 집과 이어 붙인 먼 집의 색이 같다
// ══════════════════════════════════════════════════════════════
#ifndef INC_STRUCTURE_LOOK_GLSL
#define INC_STRUCTURE_LOOK_GLSL

// layer = 재질 번호 (KoreaPieceBuilder.MATERIALS 의 순서), look = 겉모습 번호. 0 이면 바꾸지 않는다
// > switch 와 비트 연산(&, >>)을 쓰지 않는다. 편집기는 #version 이 없는 include 파일을 옛 GLSL 로 검사하므로 오류로 보인다
vec3 GetLookTint(float layer, int look)
{
    if (look == 0) return vec3(1.0);

    float code = float(look);
    float age  = mod(code, 16.0) / 15.0;                    // 0 = 새것, 1 = 오래된 것
    float soil = mod(floor(code / 16.0), 16.0) / 15.0;      // 0 = 붉은 흙, 1 = 잿빛 흙
    float roof = mod(floor(code / 256.0), 16.0) / 15.0;     // 0 = 새로 이은 것, 1 = 오래된 것
    int id = int(layer + 0.5);

    if (id == 0)  return mix(vec3(1.10, 1.00, 0.88), vec3(0.92, 0.96, 1.00), soil);     // 토석담, 토방의 돌
    if (id <= 2)  return vec3(mix(1.08, 0.88, age));                                    // 박석, 장대석
    if (id == 3)  return mix(vec3(1.05, 1.04, 1.02), vec3(0.88, 0.83, 0.74), age);      // 회벽
    if (id <= 6)  return mix(vec3(1.16, 1.03, 0.92), vec3(0.82, 0.88, 0.95), age);      // 나무, 마루, 널
    if (id == 7)  return mix(vec3(1.05, 1.04, 1.02), vec3(0.88, 0.82, 0.70), age);      // 한지
    if (id <= 9)  return mix(vec3(0.88, 0.90, 0.96), vec3(1.32, 1.30, 1.20), roof);     // 기와, 적새
    if (id == 10) return mix(vec3(1.22, 1.14, 0.94), vec3(0.62, 0.64, 0.70), roof);     // 볏짚
    if (id == 11) return mix(vec3(1.08, 0.98, 0.87), vec3(0.94, 1.00, 1.11), soil) * mix(1.04, 0.90, age);    // 황토
    if (id == 12) return mix(vec3(1.12, 1.04, 0.95), vec3(0.88, 0.93, 1.00), age);      // 싸리
    if (id == 13) return mix(vec3(1.06, 1.02, 0.96), vec3(0.92, 0.95, 0.98), soil);     // 막돌
    if (id == 14) return mix(vec3(1.12, 1.03, 0.94), vec3(0.82, 0.86, 0.92), age);      // 장작
    return vec3(1.0);
}

#endif