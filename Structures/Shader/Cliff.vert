#version 430 core

// =====================================================================
//  Cliff.vert — 절벽 메시 (CliffRenderer). G-버퍼와 섀도맵이 함께 쓴다
// =====================================================================

// ── per-vertex (CliffMesher 레이아웃, stride 9 float) ───────────
layout(location = 0) in vec3 aPosition;     // 존 원점 기준 자리 (높이는 월드)
layout(location = 1) in vec3 aNormal;       // 바깥쪽
layout(location = 2) in vec3 aShade;        // x = 트인 정도 (0 = 깊은 틈), y = 땅에서의 높이 (m), z = 기둥의 밝기 (배)

uniform mat4 uViewProj;                     // 투영 x 뷰 x 존 원점 이동

out vec3 vPosition;                         // 존 원점 기준 자리
out vec3 vNormal;
out vec3 vShade;
out float vViewZ;                           // 뷰 공간 깊이

void main()
{
    vPosition = aPosition;
    vNormal = aNormal;
    vShade = aShade;
    gl_Position = uViewProj * vec4(aPosition, 1.0);
    vViewZ = gl_Position.w;
}
