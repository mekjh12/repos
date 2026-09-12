#version 430 core

in TES_OUT {
    vec2 uv;
    vec4 fragPos;
    float viewDepth;
    vec3 viewPosOut;
} frag_in;

out vec4 fragColor;

void main()
{
    // 체커보드 패턴 — 테셀레이션 UV 확인용
    // uv가 타일 내 1픽셀=1m 기준이므로 checker 크기 = 64m 간격
    vec2 checker = floor(frag_in.uv * 8.0);
    float c = mod(checker.x + checker.y, 2.0);
    fragColor = vec4(vec3(0.3 + c * 0.3), 1.0);
    fragColor = vec4(0, 1, 1, 1);
}