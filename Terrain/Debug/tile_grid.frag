#version 430 core

// ── 격자 파라미터 ────────────────────────────────────────────
uniform vec2  uOrigin;        // 격자 좌하단 월드 좌표 (x, y)
uniform vec2  uCellSize;      // 셀 하나의 크기 (w/n, h/n)
uniform int   uGridDivision;  // 분할 수 n

// ── 셀별 색상 인덱스 ─────────────────────────────────────────
// 0 = 비활성(투명)
// 1 = 고해상도 타일 (파랑)
// 2~6 = 저해상도 타입 0~4 (주황/초록/보라/노랑/빨강)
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

    if (idx == 13) return vec4(0.95, 0.95, 0.05, 1);
    if (idx == 14) return vec4(0.35, 0.95, 0.35, 1);
    if (idx == 15) return vec4(0.05, 0.05, 0.05, 1);

    return vec4(0.0);
}

void main()
{
    // 프래그먼트의 월드 좌표 → 셀 (col, row) 계산
    // uOrigin 기준으로 상대 좌표 구하기
    vec2 rel  = gl_FragCoord.xy - uOrigin;
    ivec2 cell = ivec2(floor(rel / uCellSize));

    int n = uGridDivision;

    // 격자 범위 밖이면 버림
    if (cell.x < 0 || cell.x >= n || cell.y < 0 || cell.y >= n)
    {
        discard;
    }

    int flatIdx = cell.y * n + cell.x;

    // 배열 범위 안전 검사
    if (flatIdx < 0 || flatIdx >= MAX_CELLS)
    {
        discard;
    }

    int colorIdx = uCellColor[flatIdx];

    // 비활성 셀은 완전 투명 → discard로 하부 지형이 보이게
    if (colorIdx == 0)
    {
        discard;
    }

    vec4 baseColor = indexToColor(colorIdx);

    // ── 격자선 오버레이 ──────────────────────────────────────
    // 셀 내 정규화 UV (0~1)
    vec2 cellUV = fract(rel / uCellSize);
    float lineW = 1.5 / min(uCellSize.x, uCellSize.y); // 픽셀 1.5 너비

    bool onLine = cellUV.x < lineW || cellUV.x > (1.0 - lineW)
               || cellUV.y < lineW || cellUV.y > (1.0 - lineW);

    if (onLine)
    {
        // 격자선: 색상보다 약간 어둡게
        fragColor = vec4(baseColor.rgb * 0.55, 0.9);
    }
    else
    {
        fragColor = baseColor;
    }
}