#version 430 core
//-----------------------------------------------------------------------------
// fxaa.frag - 계단 줄이기 (FXAA)
//-----------------------------------------------------------------------------
// 다 그린 화면을 읽어 밝기가 갑자기 바뀌는 곳만 부드럽게 한다.
//   1. 둘레 3x3 의 밝기 차이가 작으면 그대로 둔다. 대부분의 픽셀은 여기서 끝난다
//   2. 경계가 가로인지 세로인지 보고, 경계를 따라 양쪽 끝을 찾는다
//   3. 끝에 가까울수록 이웃 픽셀 쪽으로 조금 옮겨 읽는다
// 톤맵이 끝난 색(화면에 나가는 값)을 읽어야 한다. 글자와 메뉴는 이 뒤에 그린다.
// 밝기는 초록 값으로 어림한다. 한 번에 네 픽셀을 읽을 수 있고(textureGather), 눈이 느끼는 밝기의 7할이 초록이다.
//-----------------------------------------------------------------------------

in vec2 TexCoord;
out vec4 fragColor;

uniform sampler2D uScene;               // 다 그린 화면 (선형 필터, 가장자리 고정)
uniform float uEdgeThreshold = 0.125;   // 가장 밝은 이웃에 견준 밝기 차이가 이보다 작으면 그대로 둔다. 크면 빠르고 덜 부드럽다
uniform float uEdgeMinimum = 0.04;      // 어두운 곳에서 무시하는 밝기 차이
uniform float uSubpixel = 0.5;          // 한 픽셀짜리 점과 가는 선을 흐리는 정도 (0 ~ 1). 크면 덜 자글거리고 풀과 땅의 무늬가 뭉개진다

const int   SEARCH_STEPS = 8;           // 경계의 끝을 찾는 걸음 수
const float SEARCH_STEP[SEARCH_STEPS] = float[](1.0, 1.5, 2.0, 2.0, 2.0, 2.0, 4.0, 8.0);   // 걸음마다 나아가는 픽셀 수

float Luma(vec2 uv) { return textureLod(uScene, uv, 0.0).g; }

void main()
{
    vec2 texel = 1.0 / vec2(textureSize(uScene, 0));
    vec2 uv = TexCoord;

    // 둘레의 밝기. 왼쪽 아래 모서리와 오른쪽 위 모서리에서 네 픽셀씩 읽는다
    vec4 lowLeft = textureGather(uScene, uv - 0.5 * texel, 1);     // x 왼쪽, y 가운데, z 아래, w 왼쪽 아래
    vec4 upRight = textureGather(uScene, uv + 0.5 * texel, 1);     // x 위, y 오른쪽 위, z 오른쪽, w 가운데
    float center = lowLeft.y;
    float left = lowLeft.x, down = lowLeft.z, up = upRight.x, right = upRight.z;

    float brightest = max(center, max(max(left, right), max(down, up)));
    float darkest = min(center, min(min(left, right), min(down, up)));
    float range = brightest - darkest;
    if (range < max(uEdgeMinimum, brightest * uEdgeThreshold))
    {
        fragColor = vec4(textureLod(uScene, uv, 0.0).rgb, 1.0);
        return;
    }

    float downLeft = lowLeft.w, upRightCorner = upRight.y;
    float downRight = Luma(uv + vec2(texel.x, -texel.y));
    float upLeft = Luma(uv + vec2(-texel.x, texel.y));

    // 경계의 방향: 위아래로 더 많이 바뀌면 가로로 놓인 경계이다
    float changeVertical = abs(upLeft + downLeft - 2.0 * left) + 2.0 * abs(up + down - 2.0 * center) + abs(upRightCorner + downRight - 2.0 * right);
    float changeHorizontal = abs(upLeft + upRightCorner - 2.0 * up) + 2.0 * abs(left + right - 2.0 * center) + abs(downLeft + downRight - 2.0 * down);
    bool isHorizontal = changeVertical >= changeHorizontal;

    // 경계의 건너편: 차이가 큰 쪽의 이웃
    float before = isHorizontal ? down : left;
    float after = isHorizontal ? up : right;
    float gradientBefore = abs(before - center);
    float gradientAfter = abs(after - center);
    bool isBefore = gradientBefore >= gradientAfter;
    float across = isHorizontal ? texel.y : texel.x;
    if (isBefore) across = -across;
    float edgeLuma = 0.5 * ((isBefore ? before : after) + center);
    float gradient = 0.25 * max(gradientBefore, gradientAfter);

    // 두 픽셀의 사이를 따라 걸으며 경계가 끝나는 곳을 찾는다
    vec2 along = isHorizontal ? vec2(texel.x, 0.0) : vec2(0.0, texel.y);
    vec2 start = uv + (isHorizontal ? vec2(0.0, 0.5 * across) : vec2(0.5 * across, 0.0));
    float distanceA = 0.0, distanceB = 0.0;
    float endA = 0.0, endB = 0.0;
    bool isDoneA = false, isDoneB = false;
    for (int i = 0; i < SEARCH_STEPS; i++)
    {
        if (!isDoneA)
        {
            distanceA += SEARCH_STEP[i];
            endA = Luma(start - along * distanceA) - edgeLuma;
            isDoneA = abs(endA) >= gradient;
        }
        if (!isDoneB)
        {
            distanceB += SEARCH_STEP[i];
            endB = Luma(start + along * distanceB) - edgeLuma;
            isDoneB = abs(endB) >= gradient;
        }
        if (isDoneA && isDoneB) break;
    }

    // 가까운 끝에서 계단이 이 픽셀 쪽으로 꺾일 때만 옮긴다
    bool isNearA = distanceA < distanceB;
    float endNear = isNearA ? endA : endB;
    bool isStep = (endNear < 0.0) != (center - edgeLuma < 0.0);
    float edgeShift = isStep ? 0.5 - min(distanceA, distanceB) / (distanceA + distanceB) : 0.0;

    // 한 픽셀짜리 점과 가는 선: 둘레의 평균에서 벗어난 만큼 옮긴다
    float average = (2.0 * (left + right + down + up) + downLeft + downRight + upLeft + upRightCorner) / 12.0;
    float contrast = clamp(abs(average - center) / range, 0.0, 1.0);
    contrast = contrast * contrast * (3.0 - 2.0 * contrast);
    float subpixelShift = contrast * contrast * uSubpixel;

    float shift = max(edgeShift, subpixelShift) * across;
    uv += isHorizontal ? vec2(0.0, shift) : vec2(shift, 0.0);
    fragColor = vec4(textureLod(uScene, uv, 0.0).rgb, 1.0);
}