#version 430 core

uniform vec2  uOrigin;        // 위젯 좌하단 픽셀 좌표
uniform vec2  uBarSize;       // 막대 하나 크기 (width, height)
uniform float uBarGap;        // 막대 간 간격
uniform int   uMaxValue;      // 최대 기준값

#define MAX_BARS 4
uniform int uValues[MAX_BARS]; // 0=ReqHigh 1=ReqNormal 2=UpHigh 3=UpNormal
uniform int uColors[MAX_BARS]; // 막대별 색상 인덱스

out vec4 fragColor;

vec4 indexToColor(int idx)
{
    if (idx == 1) return vec4(0.95, 0.55, 0.15, 1.0); // 주황 ReqHigh
    if (idx == 2) return vec4(0.95, 0.88, 0.20, 1.0); // 노랑 ReqNormal
    if (idx == 3) return vec4(0.25, 0.85, 0.45, 1.0); // 초록 UpHigh
    if (idx == 4) return vec4(0.45, 0.90, 0.55, 1.0); // 연두 UpNormal
    return vec4(0.20, 0.20, 0.20, 1.0);
}

void main()
{
    vec2 rel = gl_FragCoord.xy - uOrigin;

    float barStep = uBarSize.y + uBarGap;
    float totalH  = float(MAX_BARS) * barStep - uBarGap;

    if (rel.x < 0.0 || rel.x > uBarSize.x ||
        rel.y < 0.0 || rel.y > totalH)
        discard;

    int   barIdx = int(floor(rel.y / barStep));
    float localY = rel.y - float(barIdx) * barStep;

    if (barIdx < 0 || barIdx >= MAX_BARS || localY > uBarSize.y)
        discard;

    // 테두리
    bool onBorder = rel.x < 1.0 || rel.x > uBarSize.x - 1.0
                 || localY < 1.0 || localY > uBarSize.y - 1.0;
    if (onBorder)
    {
        fragColor = vec4(0.0, 0.0, 0.0, 0.9);
        return;
    }

    float ratio = clamp(float(uValues[barIdx]) / float(uMaxValue), 0.0, 1.0);
    float fillX = ratio * uBarSize.x;

    fragColor = rel.x <= fillX
        ? indexToColor(uColors[barIdx])
        : vec4(0.20, 0.20, 0.20, 0.85);
}