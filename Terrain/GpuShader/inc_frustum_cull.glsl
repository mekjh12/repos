#ifndef INC_FRUSTUM_GLSL
#define INC_FRUSTUM_GLSL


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

#endif // INC_FRUSTUM_GLSL