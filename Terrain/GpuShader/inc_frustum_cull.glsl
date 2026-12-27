//? #version 450 core

#ifndef INC_FRUSTUM_GLSL
#define INC_FRUSTUM_GLSL



// AABB 8꼭짓점을 클립 공간으로 변환해 뷰프러스텀 컬링
// ndcPadding: 실루엣 경계의 테셀레이션 오차 흡수용 NDC 여유
// 월드 공간 AABB 패딩 (단위: 미터)
const float AABB_PAD_WORLD = 1.0;   // 전 축 고정 여유 (TES 변위량 + 높이맵 오차)
const float AABB_MIN_HALF  = 3.0;   // 각 축 최소 반두께 — 얇은 박스 오판 방지
const float AABB_PAD_RATIO = 0.1;   // 거리 비례 추가 여유 (필요시 0.01~0.03)

bool IsAABBVisible(mat4 view, mat4 vp, vec3 boxMin, vec3 boxMax)
{
    const float ndcPadding = 0.30;

    // ── 월드 공간에서 박스 확장 ──
    // 투영 전에 부풀려야 근거리/원거리 모두 일정한 월드 여유가 보장됨
    vec3 c = (boxMin + boxMax) * 0.5;
    vec3 e = (boxMax - boxMin) * 0.5;

    float pad = AABB_PAD_WORLD;
    if (AABB_PAD_RATIO > 0.0)
        pad += AABB_PAD_RATIO * max(-(view * vec4(c, 1.0)).z, 0.0);

    // 각 축을 독립적으로: 패딩 적용 후 최소 반두께 보장
    e = max(e + pad, vec3(AABB_MIN_HALF));

    boxMin = c - e;
    boxMax = c + e;

    // ── 꼭짓점 여덟이 모두 한 면의 밖이면 보이지 않는다 ──
    // 면의 식은 카메라 뒤(w <= 0)에서도 그대로 맞으므로 뒤에 있는 꼭짓점도 센다.
    // 전에는 건너뛰어서, 카메라 옆이나 뒤에 걸친 상자는 하나도 걸러지지 않았다 (하늘만 볼 때 땅 전체를 쪼갰다)
    int outCode[6];
    outCode[0]=0; outCode[1]=0; outCode[2]=0;
    outCode[3]=0; outCode[4]=0; outCode[5]=0;
    int behind = 0;

    for (int i = 0; i < 8; i++)
    {
        vec4 p = vp * vec4(
            (i & 1) != 0 ? boxMax.x : boxMin.x,
            (i & 2) != 0 ? boxMax.y : boxMin.y,
            (i & 4) != 0 ? boxMax.z : boxMin.z,
            1.0);

        if (p.w <= 0.0) behind++;

        float npad = ndcPadding * p.w;
        if (p.x < -p.w - npad) outCode[0]++;
        if (p.x >  p.w + npad) outCode[1]++;
        if (p.y < -p.w - npad) outCode[2]++;
        if (p.y >  p.w + npad) outCode[3]++;
        if (p.z < -p.w - npad) outCode[4]++;
        if (p.z >  p.w + npad) outCode[5]++;
    }

    if (behind == 8) return false;

    for (int i = 0; i < 6; i++)
        if (outCode[i] == 8) return false;
    return true;
}


/*
// AABB vs 뷰프러스텀 교차 판정 (보수적 기법)
// bMin/bMax : AABB 최소·최대 꼭짓점
// 8개 꼭짓점을 클립 공간으로 변환 후, 한 평면 바깥에 전부 있으면 컬링
bool IsAABBVisible(mat4 viewProj, vec3 bMin, vec3 bMax)
{
    // 각 평면(-X, +X, -Y, +Y, -Z, +Z) 바깥에 위치한 꼭짓점 수
    int outCode[6];
    outCode[0]=0; outCode[1]=0; outCode[2]=0;
    outCode[3]=0; outCode[4]=0; outCode[5]=0;

    for (int i = 0; i < 8; i++)
    {
        // i의 비트(0~2)로 bMin/bMax 조합 → AABB 8개 꼭짓점 열거
        vec4 p = viewProj * vec4(
            (i & 1) != 0 ? bMax.x : bMin.x,
            (i & 2) != 0 ? bMax.y : bMin.y,
            (i & 4) != 0 ? bMax.z : bMin.z, 1.0);

        // 클립 공간 평면 바깥 여부 : |x|,|y|,|z| > w 이면 해당 평면 밖
        if (p.x < -p.w) outCode[0]++;  // -X 평면 밖
        if (p.x >  p.w) outCode[1]++;  // +X 평면 밖
        if (p.y < -p.w) outCode[2]++;  // -Y 평면 밖
        if (p.y >  p.w) outCode[3]++;  // +Y 평면 밖
        if (p.z < -p.w) outCode[4]++;  // -Z 평면 밖
        if (p.z >  p.w) outCode[5]++;  // +Z 평면 밖
    }

    // 한 평면에 8개 전부 밖 → AABB가 프러스텀과 완전히 분리 → 컬링
    for (int i = 0; i < 6; i++)
        if (outCode[i] == 8) return false;

    return true;  // 가시 판정 (거짓 양성 가능 — 보수적 판단)
}
*/

#endif // INC_FRUSTUM_GLSL