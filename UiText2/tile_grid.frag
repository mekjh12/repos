#version 430 core

// ── 격자 영역 내 UV ──────────────────────────────────────────
// (0,0) = 격자 좌하단, (1,1) = 격자 우상단.
// gl_FragCoord 대신 UV 를 쓰므로 뷰포트 픽셀 좌표에 의존하지 않는다.
// → UiText2 의 0~1 정규화 좌표계와 그대로 맞물린다.
in vec2 vTexCoord;

uniform int uGridDivision;  // 분할 수 n (n×n)

// ── 셀별 색상 인덱스 ─────────────────────────────────────────
// 0 = 비활성(투명)
// 1 = 고해상도 타일 (파랑)
// 2~6 = 저해상도 타입 0~4 (주황/초록/보라/노랑/빨강)
//
// ※ MAX_CELLS 는 C# 쪽 TileGridShader.MAX_CELLS 와 반드시 같아야 한다.
//   (기존 코드는 셰이더 256 / C# 1024 로 어긋나 있어 256번 이후 셀이
//    로케이션 -1 을 받아 조용히 사라졌다)
#define MAX_CELLS 256
uniform int uCellColor[MAX_CELLS];

out vec4 fragColor;

// ── 색상 팔레트 ─────────────────────────────────────────────
vec4 indexToColor(int idx)
{
    // ── 컬링 통과 (불투명) ───────────────────────────────────
    if (idx == 1) return vec4(0.31, 0.56, 0.97, 0.85); // 고해상도  (파랑)
    if (idx == 2) return vec4(0.88, 0.48, 0.23, 0.85); // low type0 (주황)
    if (idx == 3) return vec4(0.30, 0.72, 0.48, 0.85); // low type1 (초록)
    if (idx == 4) return vec4(0.78, 0.43, 0.85, 0.85); // low type2 (보라)
    if (idx == 5) return vec4(0.88, 0.78, 0.23, 0.85); // low type3 (노랑)
    if (idx == 6) return vec4(0.88, 0.29, 0.29, 0.85); // low type4 (빨강)

    // ── 컬링 제거 (반투명 + 어둡게) ─────────────────────────
    if (idx == 7)  return vec4(0.15, 0.28, 0.50, 0.15); // 고해상도  컬링 제거
    if (idx == 8)  return vec4(0.45, 0.25, 0.12, 0.15); // low type0 컬링 제거
    if (idx == 9)  return vec4(0.15, 0.38, 0.25, 0.15); // low type1 컬링 제거
    if (idx == 10) return vec4(0.40, 0.22, 0.45, 0.15); // low type2 컬링 제거
    if (idx == 11) return vec4(0.45, 0.40, 0.12, 0.15); // low type3 컬링 제거
    if (idx == 12) return vec4(0.45, 0.15, 0.15, 0.15); // low type4 컬링 제거

    if (idx == 13) return vec4(0.95, 0.95, 0.05, 1.0);  // 노랑 (Retired)
    if (idx == 14) return vec4(0.35, 0.95, 0.35, 1.0);  // 초록 (Cached)
    if (idx == 15) return vec4(0.05, 0.05, 0.05, 1.0);  // 검정

    return vec4(0.0);
}

void main()
{
    int n = uGridDivision;
    if (n <= 0) discard;

    // UV → 셀 좌표. g 의 정수부가 셀 인덱스, 소수부가 셀 내 위치.
    vec2  g    = vTexCoord * float(n);
    ivec2 cell = ivec2(floor(g));

    // 격자 범위 밖이면 버림
    if (cell.x < 0 || cell.x >= n || cell.y < 0 || cell.y >= n)
        discard;

    int flatIdx = cell.y * n + cell.x;   // row 0 = 아래쪽 (원본 동작 유지)

    if (flatIdx < 0 || flatIdx >= MAX_CELLS)
        discard;

    int colorIdx = uCellColor[flatIdx];

    // 비활성 셀은 완전 투명 → discard 로 하부 지형이 보이게
    if (colorIdx == 0)
        discard;

    vec4 baseColor = indexToColor(colorIdx);

    // ── 격자선 오버레이 ──────────────────────────────────────
    // fwidth(g) = 픽셀 하나가 차지하는 셀 단위 크기.
    // 이걸 선 두께로 쓰면 격자 크기·해상도와 무관하게 항상 약 1px 이 된다.
    // (기존의 1.5 / uCellSize 방식은 뷰포트 픽셀 유니폼이 필요했다)
    vec2 lineW  = fwidth(g);
    vec2 cellUV = fract(g);

    bool onLine = cellUV.x < lineW.x || cellUV.x > (1.0 - lineW.x)
               || cellUV.y < lineW.y || cellUV.y > (1.0 - lineW.y);

    if (onLine)
        fragColor = vec4(baseColor.rgb * 0.55, 0.9);   // 색상보다 약간 어둡게
    else
        fragColor = baseColor;
}
