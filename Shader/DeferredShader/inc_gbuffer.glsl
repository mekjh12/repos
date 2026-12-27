// ══════════════════════════════════════════════════════════════
//  inc_gbuffer.glsl — G-버퍼 인코딩 (기록하는 셰이더와 디퍼드가 함께 쓴다)
//
//  G-버퍼 레이아웃 (픽셀당 12B)
//    location 0 : RGBA8     gAlbedo   RGB = 알베도, A = 식생이면 스스로 가리고 남는 햇빛의 비율 (풀 = 1), 물이면 덮는 정도, 나머지는 예비
//    location 1 : RGB10A2   gNormal   RG = 팔면체 법선 (각 10비트)
//                                     B  = 모델별 값 (10비트, 0~1)   식생 = 투과 세기, 물 = 깊이 / GBUF_WATER_DEPTH
//                                     A  = 셰이딩 모델 (2비트, 값 = 모델 / 3)
//    location 2 : R32F      gDepth    선형 깊이 = viewZ / GBUF_DEPTH_SCALE
//
//  셰이딩 모델
//    0 GM_EMPTY   : 아무것도 안 그려진 픽셀 (클리어 값 A = 0)
//    1 GM_OPAQUE  : 지형 · 일반 불투명
//    2 GM_FOLIAGE : 식생 (풀, 나뭇잎). B = 투과 세기
//    3 GM_WATER   : 먼 물. 디퍼드는 물 밑의 모래를 불투명한 땅으로 그리고, 강을 그리는 패스(FarWater.frag)가 그 위에 물을 칠한다
//
//  ※ 월드 위치와 Structure 는 저장하지 않는다. 위치가 필요하면 gDepth 로 복원한다.
//  ※ 기록하는 셰이더는 아래 선언을 각자 둔다.
//       layout(location = 0) out vec4  gAlbedo;
//       layout(location = 1) out vec4  gNormal;
//       layout(location = 2) out float gDepth;
//     gNormal = GBufPackNormal(N, GM_OPAQUE, 0.0);
//     gDepth  = GBufEncodeDepth(viewPos.z);
//
//  ※ include 경로 (이 파일은 Shader/DeferredShader 에 둔다)
//       Shader 프로젝트 안      : "inc_gbuffer.glsl" 또는 "./../DeferredShader/inc_gbuffer.glsl"
//       Terrain/GpuShader, Grass : "./../../Shader/DeferredShader/inc_gbuffer.glsl"
// ══════════════════════════════════════════════════════════════
#ifndef INC_GBUFFER_GLSL
#define INC_GBUFFER_GLSL

const int GM_EMPTY   = 0;
const int GM_OPAQUE  = 1;
const int GM_FOLIAGE = 2;
const int GM_WATER   = 3;

const float GBUF_WATER_DEPTH = 8.0;     // GM_WATER 의 모델별 값이 1 일 때의 깊이 (m)

// ── 선형 깊이 ────────────────────────────────────────────────
// 저장값 = camera.view 로 변환한 뷰 공간 Z / GBUF_DEPTH_SCALE (이 엔진은 앞쪽이 +Z)
// 클리어 값 1.0 = 아무것도 안 그려진 픽셀
// ※ inc_terrain_params.glsl 의 DEPTH_SCALE 과 같은 값이어야 한다.
const float GBUF_DEPTH_SCALE = 100000.0;

float GBufEncodeDepth(float viewZ)  { return viewZ / GBUF_DEPTH_SCALE; }
float GBufDecodeDepth(float stored) { return stored * GBUF_DEPTH_SCALE; }

// ── 팔면체 인코딩 : 단위 벡터 → [0,1]² ───────────────────────
vec2 GBufOctEncode(vec3 n)
{
    n /= (abs(n.x) + abs(n.y) + abs(n.z));
    vec2 e = n.xy;
    if (n.z < 0.0)
        e = (1.0 - abs(e.yx)) * vec2(n.x >= 0.0 ? 1.0 : -1.0, n.y >= 0.0 ? 1.0 : -1.0);
    return e * 0.5 + 0.5;
}

vec3 GBufOctDecode(vec2 f)
{
    f = f * 2.0 - 1.0;
    vec3  n = vec3(f.x, f.y, 1.0 - abs(f.x) - abs(f.y));
    float t = clamp(-n.z, 0.0, 1.0);
    n.x += (n.x >= 0.0) ? -t : t;
    n.y += (n.y >= 0.0) ? -t : t;
    return normalize(n);
}

// ── 법선 타깃 쓰기 / 읽기 ────────────────────────────────────
// n 은 단위 벡터여야 한다.
vec4 GBufPackNormal(vec3 n, int model, float param)
{
    return vec4(GBufOctEncode(n), clamp(param, 0.0, 1.0), float(model) / 3.0);
}

void GBufUnpackNormal(vec4 d, out vec3 n, out int model, out float param)
{
    n     = GBufOctDecode(d.xy);
    param = d.z;
    model = int(d.w * 3.0 + 0.5);
}

#endif