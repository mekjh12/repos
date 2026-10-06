#version 430 core

uniform vec2  uOrigin;
uniform vec2  uBarSize;
uniform float uBarGap;
uniform int   uMaxValue;

#define MAX_BARS 3
uniform int uValues[MAX_BARS]; // 0=ReqHigh 1=UpHigh 2=Retiring
uniform int uColors[MAX_BARS];

out vec4 fragColor;

vec4 indexToColor(int idx)
{
    if (idx == 1) return vec4(0.95, 0.55, 0.15, 1.0); // 주황 ReqHigh
    if (idx == 2) return vec4(0.25, 0.85, 0.45, 1.0); // 초록 UpHigh
    if (idx == 3) return vec4(0.90, 0.25, 0.25, 1.0); // 빨강 Retiring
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