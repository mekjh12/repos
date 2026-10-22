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

#endif