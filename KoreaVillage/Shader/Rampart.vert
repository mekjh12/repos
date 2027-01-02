#version 430 core

// =====================================================================
//  Rampart.vert — 성벽 (RampartRenderer). G-버퍼, HiZ, 섀도맵이 함께 쓴다
//
//  G-버퍼의 프래그먼트 셰이더는 구조물과 같다 (Structure.frag). 그래서 그것이 읽는 값을 모두 내보낸다
// =====================================================================

#include "./../../Structures/Shader/inc_structure_ground.glsl"

// ── per-vertex (RampartMesher.Vertex, 36 바이트) ────────────────
layout(location = 0) in vec3 aPosition;     // 토막의 원점 기준 자리 (높이는 월드)
layout(location = 1) in vec3 aLiftCoord;    // x = 거친 땅까지 옮기는 거리 (m), yz = 텍스처 좌표
layout(location = 2) in vec4 aColor;        // rgb = 텍스처에 곱하는 색의 절반, a = 재질 번호 / 255
layout(location = 3) in vec3 aNormal;       // 바깥쪽 (-1 ~ 1)
layout(location = 4) in vec3 aTangent;      // 텍스처의 가로 방향 (-1 ~ 1)

uniform mat4  uViewProj;                    // 투영 x 뷰 x 토막의 원점 이동
uniform vec3  uEye = vec3(0.0);             // 토막의 원점 기준 카메라 자리
uniform float uZoneBlend = 1.0;             // 토막이 있는 존의 로딩 페이드

out vec3 vWorldPos;                         // 토막의 원점 기준 자리 (화면 미분용)
out vec3 vColor;
out vec3 vNormal;
out vec3 vTangent;
out vec2 vTexCoord;
out vec3 vToEye;                            // 표면에서 눈까지 (m)
out float vViewZ;                           // 뷰 공간 깊이
flat out float vLayer;                      // 재질 번호
flat out vec4 vTint;                        // 쓰지 않는다

void main()
{
    // 지형이 거친 높이로 그려지는 만큼 옮긴다 (StructureInstanced.vert 와 같게)
    vWorldPos = aPosition;
    vWorldPos.z += aLiftCoord.x * (1.0 - GetHighWeight(aPosition.xy, uEye.xy, uZoneBlend));

    vColor = aColor.rgb * 2.0;
    vLayer = round(aColor.a * 255.0);
    vNormal = aNormal;
    vTangent = aTangent;
    vTexCoord = aLiftCoord.yz;
    vTint = vec4(0.0);
    vToEye = uEye - vWorldPos;
    gl_Position = uViewProj * vec4(vWorldPos, 1.0);
    vViewZ = gl_Position.w;
}
