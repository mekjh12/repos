#version 430 core
// ══════════════════════════════════════════════════════════════
//  RiverSplash.vert — 물에 들어간 캐릭터가 일으키는 물결과 물방울 (RiverSplashes)
//
//  하나가 인스턴스 하나이다. 꼭짓점 넷(TriangleStrip)
//    물결   : 수면에 누운 네모
//    물방울 : 카메라를 보는 네모. 빠를수록 위아래로 길다
// ══════════════════════════════════════════════════════════════
layout(location = 0) in vec4 aPlace;        // xyz = 가운데 (월드), w = 네모의 절반 크기 (m)
layout(location = 1) in vec4 aShape;        // x = 종류 (0 물결, 1 물방울), y = 세기 (0 ~ 1), z = 물결이 퍼진 반지름 (m) / 물방울이 늘어난 정도, w = 물결의 폭 (m)

layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
    vec4 cameraPos;
} camera;

uniform vec2 uFade = vec2(35.0, 60.0);      // 이 거리에서 옅어져 없어진다 (m)

out vec2  vPlace;                           // 가운데 기준 자리. 물결은 m, 물방울은 -1 ~ 1
out vec3  vRelative;                        // 카메라 상대 자리 (m)
out float vViewZ;                           // 뷰 깊이 (m)
flat out float vKind;                       // 종류
flat out float vStrength;                   // 세기 (0 ~ 1)
flat out float vReach;                      // 물결이 퍼진 반지름 (m)
flat out float vWidth;                      // 물결의 폭 (m)

void main()
{
    vec2 corner = vec2(float(gl_VertexID & 1), float(gl_VertexID >> 1)) * 2.0 - 1.0;
    vec3 center = aPlace.xyz - camera.cameraPos.xyz;
    vKind     = aShape.x;
    vStrength = aShape.y * (1.0 - smoothstep(uFade.x, uFade.y, length(center)));
    vReach    = aShape.z;
    vWidth    = aShape.w;

    vec4 viewPos;                                           // w = 0 으로 돌리기만 한다. 카메라 상대 자리이기 때문이다
    if (vKind < 0.5)
    {
        vPlace    = corner * aPlace.w;
        vRelative = center + vec3(vPlace, 0.0);
        viewPos   = camera.view * vec4(vRelative, 0.0);
    }
    else
    {
        vPlace    = corner;
        vRelative = center;
        viewPos   = camera.view * vec4(center, 0.0);
        viewPos.xy += corner * aPlace.w * vec2(1.0, aShape.z);
    }
    vViewZ = viewPos.z;
    vec4 clip = camera.proj * viewPos;
    gl_Position = vStrength > 0.004 ? vec4(clip.xy, 0.0, viewPos.z) : vec4(2.0, 2.0, 2.0, 1.0);     // 안 보이는 것은 화면 밖으로 접는다
}
