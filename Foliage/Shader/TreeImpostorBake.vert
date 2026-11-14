#version 430 core

// =====================================================================
//  TreeImpostorBake.vert — 나무 임포스터 굽기 (정지 자세, 바람 없음)
//
//  TreeLoader 정점 레이아웃 중 위치·법선·UV 만 쓴다.
//  UV 계산은 TreeWindInstanced.vert 와 같다 (줄기: 높이 정규화 × 타일, 잎: 그대로).
//  출력 규칙은 BillBoard.IImpostorBakeSource 참고.
// =====================================================================

layout(location = 0) in vec3 aPosition;
layout(location = 1) in vec3 aNormal;
layout(location = 7) in vec2 aTexCoord;

uniform mat4  uView;
uniform mat4  uProj;
uniform float uDepthNear;       // 깊이 0 이 되는 시선 거리
uniform float uDepthRange;      // 깊이 0~1 에 해당하는 시선 거리 폭
uniform float uTreeHeight;
uniform vec2  uBarkTile;        // 껍질 U·V 반복
uniform int   uLeafPass;        // 0 = 줄기, 1 = 잎

out vec3  vNormal;              // 모델 공간
out vec2  vTexCoord;
out float vDepth;

void main()
{
    vec4 viewPos = uView * vec4(aPosition, 1.0);
    gl_Position  = uProj * viewPos;

    vDepth  = clamp((-viewPos.z - uDepthNear) / max(uDepthRange, 1e-6), 0.0, 1.0);
    vNormal = aNormal;

    if (uLeafPass == 1)
        vTexCoord = aTexCoord;
    else
        vTexCoord = vec2(aTexCoord.x * uBarkTile.x,
                         aTexCoord.y / max(uTreeHeight, 1e-3) * uBarkTile.y);
}
