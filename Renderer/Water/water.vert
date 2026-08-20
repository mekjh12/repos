#version 450 core

// ── 입력 ────────────────────────────────────────────────────
layout(location = 0) in vec3 position;
layout(location = 1) in vec2 texCoord;

// ── 카메라 UBO ───────────────────────────────────────────────
layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
    vec4 cameraPos;
} camera;

// ── 유니폼 ───────────────────────────────────────────────────
uniform mat4  uModel;
uniform float uWaterHeight = 0.0;   // 수면 고도 (Z축)

// ── 출력 ────────────────────────────────────────────────────
out vec2 vTexCoord;
out vec4 vClipSpacePos;     // 반사/굴절 텍스처 NDC 좌표 계산용
out vec3 vWorldPos;
out vec3 vToCam;            // 카메라 방향 (프레넬용)

void main()
{
    // 수면은 Z를 수면 고도로 고정
    vec4 worldPos = uModel * vec4(position.xyz, 1.0);
    vWorldPos      = worldPos.xyz;
    vTexCoord      = texCoord;
    vToCam         = camera.cameraPos.xyz - worldPos.xyz;

    vClipSpacePos  = camera.vp * worldPos;
    gl_Position    = vClipSpacePos;
}

