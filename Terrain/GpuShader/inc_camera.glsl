#ifndef INC_CAMERA_GLSL
#define INC_CAMERA_GLSL

layout(std140, binding = 0) uniform CameraBlock {
    mat4  view;
    mat4  proj;
    mat4  vp;
    mat4  invVp;
    vec4  cameraPosTime;  // xyz = position, w = time(seconds)
} camera;

// 편의 매크로 (선택)
#define cameraPos  camera.cameraPosTime.xyz
#define time       camera.cameraPosTime.w

// 월드 자리 → 클립 자리
//   vp 에 월드 좌표를 곱하면 수천 m 짜리 값이 서로 지워지며 끝자리가 틀린다. 오차가 z 와 w 에 따로 실리면
//   350 m 밖에서 깊이가 몇 m 씩 어긋나고, 카메라를 돌릴 때마다 달라져 붙어 있는 메시와 번갈아 보인다.
//   원근 투영에서는 z 를 w 에서 다시 구해 오차를 함께 없앤다 (C# 은 Camera.ClipDepth)
vec4 GetClipPosition(vec3 world)
{
    vec4 clip = camera.vp * vec4(world, 1.0);
    if (camera.proj[2][3] != 0.0) clip.z = camera.proj[2][2] * clip.w / camera.proj[2][3] + camera.proj[3][2];
    return clip;
}

#endif