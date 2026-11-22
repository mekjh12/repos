#version 450 core
#extension GL_ARB_bindless_texture : require

#include "./../GpuShader/inc_camera.glsl"
#include "./../GpuShader/inc_terrain_params.glsl"   // DEPTH_SCALE, uDebugMode
#include "./../Grass/inc_grass_common.glsl"
#include "./../Grass/inc_grass_density.glsl"    // gGrassGround (풀밭 지면색) — 뿌리 색 상속

// ══════════════════════════════════════════════════════════════
//  풀잎 드로우 — 프래그먼트 셰이더
//
//  G-Buffer 레이아웃은 terrain_near.frag 와 동일하게 맞춘다.
//  ※ G버퍼 패스는 블렌딩이 꺼져 있어야 한다.
//
//  색 (P6)
//    뿌리 : 풀밭 지면색(gGrassGround)에서 시작 → 풀잎과 지면 경계가 사라진다
//    몸통 : 중간색 → 끝색 그라데이션
//    변주 : 마른 정도(dry)만큼 마른 풀 색으로. 컴퓨트가 군락 노이즈로 정한다
//    AO   : 뿌리 쪽을 어둡게 (이웃 풀잎에 가려 빛을 덜 받는다). 알베도에 굽는다
//
//  투과광 표시 (deferred_shading.frag 와의 약속)
//    gNormal.a = 2 + 투과 세기(0~1)
//    지형은 1.0 을 쓰므로 조명 패스는 a > 1.5 를 식생으로 본다.
//    법선 버퍼가 RGBA16F 라 1 보다 큰 값을 그대로 담을 수 있다.
//
//  ※ gStructure (location 4) 는 쓰지 않는다.
//    풀 픽셀마다 RGBA16F 한 장을 더 내보내는 비용이 해상도에 비례해 커서 뺐다
//    (측정 : 위치·깊이·구조 3장이 1080p 에서 약 0.4 ms → 구조 한 장은 0.1~0.2 ms 로 추정).
//    GrassRenderer.Draw() 가 그 첨부를 glDrawBuffers 에서 GL_NONE 으로 빼므로
//    풀 픽셀의 gStructure 에는 밑에 먼저 그려진 지형 값이 남는다.
//    출력 선언 자체를 없애야 드라이버가 내보내기를 생략한다 (선언만 남기면 내보낼 수 있다).
// ══════════════════════════════════════════════════════════════

layout(location = 0) out vec4  gAlbedo;
layout(location = 1) out vec4  gPosition;
layout(location = 2) out vec4  gNormal;
layout(location = 3) out float gDepth;
// location 4 (gStructure) 없음 — 위 설명 참고

in GRASS_OUT {
    vec3  worldPos;
    vec3  normal;
    float v;
    float viewDepth;
    flat int segs;
    flat float dry;
} grass_in;

// ── 디버그 ───────────────────────────────────────────────────
uniform int uGrassDebugLod = 0;   // 1 = LOD 색 보기 (초록 마디5 / 노랑 마디3 / 주황 마디2 / 빨강 삼각형1)

// ── P6 셰이딩 ────────────────────────────────────────────────
uniform vec3  uGrassMidColor     = vec3(0.16, 0.27, 0.06);   // 몸통
uniform vec3  uGrassTipColor     = vec3(0.32, 0.45, 0.11);   // 끝
uniform vec3  uGrassDryColor     = vec3(0.42, 0.37, 0.17);   // 마른 풀
uniform float uGrassAO           = 0.4;    // 뿌리 AO 강도 (0 = 끔)

// ── V1 조명 맞추기 ───────────────────────────────────────────
// 서 있는 풀잎의 법선은 옆을 향해서, 해가 높을수록 같은 빛을 받는 지면보다 훨씬 어둡게 조명된다.
// 법선을 위쪽으로 섞으면 풀밭 전체가 지면과 비슷한 밝기로 빛을 받아 하나의 표면처럼 보인다.
uniform float uGrassNormalUp     = 0.5;    // 0 = 풀잎 법선 그대로, 1 = 완전히 위쪽
uniform float uGrassInherit      = 1.0;    // 뿌리 지면색 상속 (0 = 끔)
uniform float uGrassDryAmount    = 1.0;    // 마른 풀 비중 (0 = 전부 싱싱)
uniform float uGrassTranslucency = 0.6;    // 투과 세기 (0 = 역광 발광 끔)


void main()
{
    vec3 V = normalize(cameraPos - grass_in.worldPos);
    vec3 N = normalize(grass_in.normal);
    if (dot(N, V) < 0.0) N = -N;        // 양면 — 뒷면이면 법선 뒤집기

    float v = grass_in.v;

    // ── V1 : 법선을 위쪽으로 섞기 ────────────────────────────
    // 반드시 양면 뒤집기 다음에 섞는다. 섞은 뒤에 뒤집으면 수평 시선에서 법선이 아래를 향해 검게 나온다.
    // 뿌리 쪽을 더 섞어 아래는 지면에 녹아들고, 끝은 풀잎 고유의 명암을 조금 남긴다.
    float upMix = uGrassNormalUp * mix(1.0, 0.7, v);
    N = normalize(mix(N, vec3(0.0, 0.0, 1.0), upMix));

    // ── 기본 색 : 뿌리 → 몸통 → 끝 ──────────────────────────
    // 뿌리는 그 자리 풀밭 지면색으로 시작한다. 지면색이 꺼져 있으면 몸통색을 어둡게 쓴다.
    vec3 groundCol = (gGrassRange.w > 0.5) ? gGrassGround.rgb : uGrassMidColor * 0.6;
    vec3 rootCol   = mix(uGrassMidColor * 0.6, groundCol, uGrassInherit);

    vec3 albedo = mix(rootCol, uGrassMidColor, smoothstep(0.0, 0.35, v));
    albedo      = mix(albedo,  uGrassTipColor, smoothstep(0.35, 1.0, v));

    // ── 색 변주 : 마른 풀 (끝으로 갈수록 더 마른다) ──────────
    float dry = grass_in.dry * uGrassDryAmount * mix(0.6, 1.0, v);
    albedo = mix(albedo, uGrassDryColor * mix(0.7, 1.0, v), dry);

    // ── 뿌리 AO (pow 대신 sqrt 사용) ────────────────────────
    float aoCurve = sqrt(clamp(v, 0.0, 1.0));
    albedo *= mix(1.0 - uGrassAO, 1.0, aoCurve);

    // ── 디버그 ───────────────────────────────────────────────
    if (uDebugMode == MODE_LIT) albedo = vec3(0.5);   // 라이팅 결과 모드 : 지형과 같은 회색

    if (uGrassDebugLod != 0)
    {
        vec3 c = grass_in.segs >= 5 ? vec3(0.10, 0.75, 0.15)   // 마디 5 초록
               : grass_in.segs >= 3 ? vec3(0.85, 0.75, 0.05)   // 마디 3 노랑
               : grass_in.segs >= 2 ? vec3(0.95, 0.45, 0.05)   // 마디 2 주황
               :                      vec3(0.90, 0.15, 0.10);  // 마디 1 빨강
        albedo = c * mix(0.4, 1.0, v);
    }

    // ── 투과 세기 : 끝 쪽 얇은 부분만, 마른 풀은 덜 비친다 ──
    float trans = uGrassTranslucency * smoothstep(0.1, 0.8, v) * (1.0 - 0.5 * grass_in.dry);

    gAlbedo    = vec4(albedo, 1.0);
    gPosition  = vec4(grass_in.worldPos, 1.0);
    gNormal    = vec4(N, 2.0 + trans);                 // a > 1.5 = 식생 (deferred_shading.frag)
    gDepth     = grass_in.viewDepth / DEPTH_SCALE;
}
