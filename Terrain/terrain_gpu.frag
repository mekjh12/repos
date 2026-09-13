#version 430 core

in TES_OUT {
    vec2 uv;
    vec4 fragPos;
    float viewDepth;
    vec3 viewPosOut;
    float debugRough;
} frag_in;

out vec4 fragColor;

// 디버그 모드: 0=체커보드, 1=거칠기
const int uDebugMode = 1;

void main()
{
    if (uDebugMode == 1)
    {
        // 거칠기 시각화 — 파랑=평지, 빨강=산지
        float r = frag_in.debugRough;
        fragColor = vec4(0.0, r, 1.0 - r, 1.0);
    }
    else
    {
        // 체커보드 패턴 — 테셀레이션 UV 확인용
        vec2 checker = floor(frag_in.uv * 8.0);
        float c = mod(checker.x + checker.y, 2.0);
        fragColor = vec4(vec3(0.3 + c * 0.3), 1.0);
    }
}