#version 430 core
// ══════════════════════════════════════════════════════════════
//  River.vert — 강의 수면 (RiverRenderer)
//
//  존마다 4 m 간격의 판이다. 높이와 흐름은 강의 지도(RiverMap)에서 온다
//  깊이 테스트를 쓰지 않는다. 가려졌는지는 픽셀에서 G-버퍼의 깊이로 본다
// ══════════════════════════════════════════════════════════════
layout(location = 0) in vec3 aPosition;     // 존 원점 기준 자리 (높이는 월드)
layout(location = 1) in vec3 aFlow;         // xy = 흐름 (m/s), z = 물가까지의 거리 (m, 물 안쪽은 음수)
layout(location = 2) in float aRapid;       // 여울의 세기 (0 ~ 1)

layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
    vec4 cameraPos;
} camera;

uniform vec2 uZoneEye;                      // 존 원점 기준 카메라 자리

out vec3  vLocal;                           // 존 원점 기준 자리
out vec3  vRelative;                        // 카메라 상대 자리 (m)
out vec3  vFlow;
out float vRapid;
out float vViewZ;                           // 뷰 깊이 (m)

void main()
{
    vLocal = aPosition;
    vFlow = aFlow;
    vRapid = aRapid;
    vRelative = vec3(aPosition.xy - uZoneEye, aPosition.z - camera.cameraPos.z);

    vec4 viewPos = camera.view * vec4(vRelative, 0.0);      // w = 0 : 카메라 상대 자리이므로 돌리기만 한다
    vViewZ = viewPos.z;
    vec4 clip = camera.proj * viewPos;
    gl_Position = vec4(clip.xy, 0.0, viewPos.z);
}
