#version 430 core

// =====================================================================
//  Cliff.vert — 절벽 메시 (CliffRenderer). G-버퍼와 섀도맵이 함께 쓴다
// =====================================================================

// ── per-vertex (CliffMesher.Vertex, 20 바이트) ──────────────────
layout(location = 0) in vec3 aPosition;     // 존 원점 기준 자리 (높이는 월드)
layout(location = 1) in vec3 aNormal;       // 바깥쪽 (-1 ~ 1)
layout(location = 2) in vec3 aShade;        // 0 ~ 1 로 줄여 담은 것: 트인 정도, 땅에서의 높이, 기둥의 밝기

uniform mat4 uViewProj;                     // 투영 x 뷰 x 존 원점 이동
uniform vec3 uEye = vec3(0.0);              // 존 원점 기준 카메라 자리
uniform vec2 uClipDepth = vec2(0.0);        // 깊이를 구하는 두 값: 클립 z = x * w + y (Camera.ClipDepth). 섀도맵에서는 0
uniform float uPullRate = 0.0;              // 깊이를 당기는 정도 (카메라까지의 거리 대비)

const float PULL_MAX = 2.0;                 // 깊이를 당기는 가장 큰 거리 (m)

out vec3 vPosition;                         // 존 원점 기준 자리
out vec3 vNormal;
out vec3 vShade;                            // x = 트인 정도 (0 = 깊은 틈), y = 땅에서의 높이 (-0.5 ~ 2.05 m), z = 기둥의 밝기 (배)
out float vViewZ;                           // 뷰 공간 깊이

void main()
{
    vPosition = aPosition;
    vNormal = aNormal;
    vShade = vec3(aShade.x, aShade.y * 2.55 - 0.5, aShade.z * 2.0);     // CliffMesher.AddTile 과 같게
    gl_Position = uViewProj * vec4(aPosition, 1.0);
    vViewZ = gl_Position.w;

    if (uClipDepth.y == 0.0) return;

    // 행렬로 구한 z 는 끝자리가 틀려 카메라를 돌릴 때마다 몇 m 씩 흔들린다. 땅과 같은 식으로 w 에서 다시 구한다 (inc_camera.glsl)
    //
    // 받치는 벽은 땅에 바짝 붙어 있고, 땅은 멀수록 성긴 삼각형으로 그려져 조금씩 튀어나온다.
    // 자리와 모양은 그대로 두고 깊이만 카메라 쪽으로 당겨, 붙어 있는 곳에서 언제나 절벽이 이기게 한다
    float away = max(length(uEye - aPosition), 0.01);
    float pull = min(away * uPullRate, PULL_MAX) / away;
    gl_Position.z = uClipDepth.x * gl_Position.w + uClipDepth.y / (1.0 - pull);
}
