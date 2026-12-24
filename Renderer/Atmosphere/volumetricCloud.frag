#version 450 core

#include "inc_cloud.glsl"       // 같은 폴더 (Renderer/Atmosphere)

// ── 출력 ────────────────────────────────────────────────────────
// 구름만 담는다. 하늘색은 디퍼드의 하늘 LUT 가 맡는다.
layout(location = 0) out vec4 fragColor;    // rgb = 구름색 (톤맵 후, 알파가 이미 곱해짐), a = 덮은 정도

// ── 입력 ────────────────────────────────────────────────────────
in vec2 vTexCoord;

// ── UBO ─────────────────────────────────────────────────────────
layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;              // 뷰 행렬
    mat4 proj;              // 투영 행렬
    mat4 vp;                // 뷰-투영 행렬
    mat4 invVp;             // 역 뷰-투영 (ray 생성용)
    vec4 cameraPos;         // 월드 카메라 위치 (w 미사용)
} camera;

// Light.LightingUBO 와 1:1 (deferred_shading.frag 와 같은 배치)
layout(std140, binding = 1) uniform LightingBlock {
    vec4 ambientColor;      // rgb = 하늘 앰비언트 색, a = 크기
    vec4 lightDirection;    // xyz = 표면 -> 태양
    vec4 lightColor;        // rgb = 태양빛 색, a = 크기
    vec4 groundAmbient;     // rgb = 지면 반사 앰비언트 (크기 포함)
    vec4 skyParams;         // x = 노출
    vec4 nightSky;          // rgb = 밤하늘 바닥 복사휘도
} lighting;

// ── Sampler ──────────────────────────────────────────────────────
uniform sampler2D uHistoryTex;      // 이전 프레임의 구름 결과

// ── 프레임 종속 개별 uniform ─────────────────────────────────────
uniform mat4  uPrevVP;              // 이전 프레임 VP (리프로젝션용)
uniform int   uFrameIndex;          // 체커보드 번호 0~3 (이번 프레임에 계산할 픽셀)
uniform int   uIsFirstFrame;        // 첫 프레임 여부 (히스토리 무효)

// 화면 좌표 -> 월드 시선 방향
vec3 GetRayDir(vec2 uv)
{
    vec4 worldPos = camera.invVp * vec4(uv * 2.0 - 1.0, 1.0, 1.0);
    return normalize(worldPos.xyz / worldPos.w - camera.cameraPos.xyz);
}

// 이 방향의 구름이 이전 프레임의 버퍼 어디에 있었는지 찾는다. 버퍼 밖이면 false
bool FindHistoryUV(vec3 camPos, vec3 rayDir, out vec2 historyUV)
{
    historyUV = vec2(0.0);
    if (uIsFirstFrame != 0) return false;

    float dist = RaySphereIntersect(camPos, rayDir, cloud.earthCenter.xyz,
                    0.5 * (cloud.atmosphereInnerRadius + cloud.atmosphereOuterRadius)).y;
    vec4  prevClip = uPrevVP * vec4(camPos + rayDir * dist, 1.0);
    if (prevClip.w <= 0.0) return false;

    vec2 prevUV = prevClip.xy / prevClip.w * 0.5 + 0.5;
    historyUV   = (prevUV - 0.5) / cloud.oversampleFactor + 0.5;

    return all(greaterThanEqual(historyUV, vec2(0.0))) && all(lessThanEqual(historyUV, vec2(1.0)));
}

// 구름을 계산하고 하늘, 지면과 같은 노출로 톤맵한다
vec4 ComputeCloud(vec3 camPos, vec3 rayDir)
{
    vec4 c = RaymarchCloud(camPos, rayDir, lighting.lightDirection.xyz,
                           lighting.lightColor.rgb   * lighting.lightColor.a,
                           lighting.ambientColor.rgb * lighting.ambientColor.a);
    if (c.a <= 0.0) return vec4(0.0);

    vec3 hdr = c.rgb / c.a;
    return vec4((1.0 - exp(-lighting.skyParams.x * hdr)) * c.a, c.a);
}

// ════════════════════════════════════════════════════════════════
void main()
{
    vec2 screenUV = (vTexCoord - 0.5) * cloud.oversampleFactor + 0.5;
    vec3 rayDir   = GetRayDir(screenUV);
    vec3 camPos   = camera.cameraPos.xyz;

    // 땅으로 향하거나 지평선에서 지워질 픽셀은 여기서 끝낸다
    if (CloudHorizonFade(rayDir) <= 0.0 || HitsGround(camPos, rayDir))
    {
        fragColor = vec4(0.0);
        return;
    }

    // 2x2 가운데 한 픽셀만 새로 계산하고 나머지는 이전 프레임에서 가져온다
    ivec2 coord    = ivec2(gl_FragCoord.xy);
    int   pixelIdx = (coord.x % 2) + (coord.y % 2) * 2;
    vec2  historyUV;

    if (pixelIdx != uFrameIndex && FindHistoryUV(camPos, rayDir, historyUV))
    {
        fragColor = textureLod(uHistoryTex, historyUV, 0.0);
        return;
    }

    fragColor = ComputeCloud(camPos, rayDir);
}