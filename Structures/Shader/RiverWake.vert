#version 430 core
// ══════════════════════════════════════════════════════════════
//  RiverWake.vert — 바위 둘레의 물살 (RiverWakes)
//
//  바위(또는 물속을 걷는 캐릭터) 하나가 인스턴스 하나이다. 꼭짓점 넷(TriangleStrip)으로 수면에 네모를 놓는다
//  네모는 흐름을 따라 길다. 바위의 앞은 짧고, 빠를수록 뒤가 길다
// ══════════════════════════════════════════════════════════════
layout(location = 0) in vec4 aPlace;        // xyz = 바위의 가운데와 수면의 높이 (월드), w = 수면에서의 반지름 (m)
layout(location = 1) in vec4 aStream;       // xy = 흐름 (m/s), z = 하류로 1 m 갈 때 수면이 오르는 높이, w = 바위마다의 난수 (0 ~ 1). 음수이면 움직이는 캐릭터이고, 부호를 뗀 값이 지금까지 물을 가른 거리 (m)

layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
    vec4 cameraPos;
} camera;

const float SPREAD = 0.14;                  // 갈래가 벌어지는 정도 (1 m 에 이만큼). RiverWake.frag 와 같게

uniform float uTime = 0.0;                  // 시계 (초)
uniform vec2 uFade = vec2(150.0, 230.0);    // 이 거리에서 옅어져 없어진다 (m). 존 하나(256 m)보다 짧아야 한다

out vec2  vPlace;                           // 바위 기준 자리. x = 하류로, y = 옆으로 (m)
out vec3  vRelative;                        // 카메라 상대 자리 (m)
out float vViewZ;                           // 뷰 깊이 (m)
flat out float vRadius;                     // 반지름 (m)
flat out float vMove;                       // 무늬가 하류로 흘러간 거리 (m)
flat out float vTail;                       // 꼬리가 옅어지는 거리 (반지름의 배수)
flat out float vSeed;                       // 난수 (0 ~ 1)
flat out float vStrength;                   // 물살의 세기 (0 ~ 1)

void main()
{
    vRadius = aPlace.w;
    float speed = length(aStream.xy);
    vSeed   = max(aStream.w, 0.0);
    vMove   = aStream.w < 0.0 ? -aStream.w : uTime * speed;     // 캐릭터는 빠르기가 바뀌므로 시계를 곱하면 무늬가 튄다
    vec2 along = speed > 0.001 ? aStream.xy / speed : vec2(1.0, 0.0);

    float far = length(vec3(aPlace.xy - camera.cameraPos.xy, aPlace.z - camera.cameraPos.z));
    vStrength = smoothstep(0.05, 1.1, speed) * (1.0 - smoothstep(uFade.x, uFade.y, far));

    vTail = 1.0 + 1.2 * min(speed, 1.5) / vRadius;         // 바위가 작아도 빠른 물에서는 꼬리가 길다
    float back = 1.0 + 2.6 * vTail;
    vec2  corner = vec2(float(gl_VertexID & 1), float(gl_VertexID >> 1));
    vPlace = vec2(mix(-2.0, back, corner.x), (corner.y * 2.0 - 1.0) * (1.95 + SPREAD * back)) * vRadius;

    vec2 offset = along * vPlace.x + vec2(-along.y, along.x) * vPlace.y;
    vRelative = vec3(aPlace.xy - camera.cameraPos.xy + offset, aPlace.z - camera.cameraPos.z + aStream.z * vPlace.x);
    vec4 viewPos = camera.view * vec4(vRelative, 0.0);      // w = 0 : 카메라 상대 자리이므로 돌리기만 한다
    vViewZ = viewPos.z;
    vec4 clip = camera.proj * viewPos;
    gl_Position = vStrength > 0.004 ? vec4(clip.xy, 0.0, viewPos.z) : vec4(2.0, 2.0, 2.0, 1.0);     // 안 보이는 것은 화면 밖으로 접는다
}
