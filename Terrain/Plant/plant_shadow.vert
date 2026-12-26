#version 450 core

#include "./../Plant/inc_plant_pose.glsl"

// ══════════════════════════════════════════════════════════════
//  plant_shadow.vert — 고른 포기를 섀도맵에 놓는다. 화면과 같은 식으로 눕힌다
//
//  지난 프레임에 화면에 그린 포기를 그대로 쓴다. 메시는 화면보다 한 단계 낮은 LOD 이다 (PlantBatch.DrawShadow)
//  멀어지면 포기를 가늘게 해 그림자를 서서히 없앤다. 섀도맵이 끝나는 곳에서 풀밭의 밝기가 갑자기 바뀌지 않는다
// ══════════════════════════════════════════════════════════════

uniform mat4 uLightViewProj;                        // 광원의 투영 × 뷰
uniform vec2 uShadowFade = vec2(16.0, 35.0);        // 그림자가 옅어지기 시작하는 거리와 없어지는 거리 (카메라에서, m)

void main()
{
    gl_Position = uLightViewProj * vec4(GetPlantPose(uShadowFade).world, 1.0);
}