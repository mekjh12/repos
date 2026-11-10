#version 450 core
#extension GL_ARB_bindless_texture : require

#include "./../GpuShader/inc_camera.glsl"
#include "./../GpuShader/inc_terrain_params.glsl"
#include "./../Grass/inc_grass_common.glsl"

// 뎁스 프리패스(grass_depth.frag)와 본 패스(grass.frag)는 서로 다른 프로그램이다.
// 다른 프로그램 사이에서 같은 정점이 비트 단위로 같은 위치를 내도록 보장하려면 invariant 가 필요하다.
// 이게 없으면 GL_EQUAL 깊이 테스트에서 풀잎 픽셀이 듬성듬성 빠진다.
invariant gl_Position;

// ══════════════════════════════════════════════════════════════
//  풀잎 드로우 — 버텍스 셰이더
//
//  정점 버퍼 없음. gl_VertexID 로 마디 띠를 만든다.
//  블레이드 속성(방향·높이·폭)은 컴퓨트가 확정해 SSBO에 넣어 두므로
//  여기서는 해시도 삼각함수도 돌리지 않는다.
//
//  P4 : 끝점 P2 는 컴퓨트가 바람·고정 기울기·길이 보존까지 적용해 레코드 [2] 에 넣는다.
//       여기서는 그 점으로 베지어만 만든다.
// ══════════════════════════════════════════════════════════════

// ── LOD 버킷 (드로우마다 C# 이 바꾼다) ───────────────────────
uniform uint uGrassMaxPerLod = 131072u;   // 이번 버킷의 용량
uniform uint uGrassBladeBase = 0u;        // 이번 버킷의 첫 레코드
uniform int  uGrassSegs      = 5;         // 이번 버킷의 마디 수 (5 / 3 / 1)
//uniform uint uGrassGroup     = 32u;       // 인스턴스 하나에 담긴 풀잎 수 (컴퓨트와 같은 값)
uniform uint  uGrassGroup       = 128u;
uniform int  uGrassBucket    = 0;         // 이번 드로우의 버킷 번호 (풀잎 수 grassBladeCount 를 읽는다)

out GRASS_OUT {
    vec3  worldPos;
    vec3  normal;
    float v;
    float viewDepth;
    vec3  viewPos;
    flat int segs;      // LOD 디버그 색 (grass.frag)
    flat float dry;     // 마른 정도 0~1 (grass.frag 색 변주)
} grass_out;

void main()
{
    // ── 묶음 안 위치 ────────────────────────────────────────
    // 인덱스 버퍼에 풀잎 GRASS_GROUP_MAX 장분 메시가 이어져 있고, k 번째 풀잎의 정점 번호는 k × V 만큼 밀려 있다.
    int  S     = uGrassSegs;
    int  V     = 2 * S + 1;                       // 풀잎 하나의 고유 정점 수 (11 / 7 / 3)
    int  k     = gl_VertexID / V;                 // 묶음 안 풀잎 번호
    int  vid   = gl_VertexID - k * V;             // 풀잎 안 정점 번호
    uint blade = uint(gl_InstanceID) * uGrassGroup + uint(k);

    // 마지막 묶음의 빈자리, 그리고 버킷 포화로 용량을 넘은 몫은 버린다 (다음 버킷 구역을 읽지 않게)
    uint bladeCount = min(grassBladeCount[uGrassBucket], uGrassMaxPerLod);
    if (blade >= bladeCount)
    {
        gl_Position = vec4(2.0, 2.0, 2.0, 1.0);
        grass_out.worldPos = vec3(0.0);
        grass_out.normal   = vec3(0.0, 0.0, 1.0);
        grass_out.v        = 0.0;
        grass_out.viewDepth = 0.0;
        grass_out.viewPos  = vec3(0.0);
        grass_out.segs     = uGrassSegs;
        grass_out.dry      = 0.0;
        return;
    }

    int  rec = int(uGrassBladeBase + blade) * GRASS_STRIDE;
    vec4 a   = grassBlade[rec];
    vec4 b   = grassBlade[rec + 1];
    vec4 c   = grassBlade[rec + 2];

    vec3  root   = a.xyz;
    vec3  facing = vec3(b.xy, 0.0);
    float h      = b.z;
    float w      = b.w;
    vec3  tip    = c.xyz;           // 뿌리 기준 끝점 (컴퓨트가 바람·길이 보존까지 적용)
    vec3  sideV  = vec3(-facing.y, facing.x, 0.0);

    // ── 정점 → (마디 row, 좌우 across) ──────────────────────
    // 인덱스 드로우라 풀잎마다 고유 정점 2S+1 개만 돈다 (LOD0 11개, LOD1 7개, LOD2 3개)
    //   vid 0 ~ 2S-1 : row = vid/2, across = 짝수 -1 / 홀수 +1
    //   vid 2S       : 끝점 (row = S, across = 0)
    float row, across;
    if (vid < S * 2)
    {
        row    = float(vid >> 1);
        across = ((vid & 1) == 0) ? -1.0 : 1.0;
    }
    else
    {
        row    = float(S);
        across = 0.0;
    }
    float v = row / float(S);

    // ── 2차 베지어 중심선 ───────────────────────────────────
    // P1 을 뿌리 바로 위(끝과 거의 같은 높이)에 두면 아래는 곧게 서고 끝으로 갈수록 휜다.
    // 바람은 P2 만 옮겼지만 곡선 전체가 자연스럽게 따라 휜다.
    vec3 P0 = root;
    vec3 P2 = root + tip;
    vec3 P1 = P0 + vec3(0.0, 0.0, tip.z * 0.9);

    float iv  = 1.0 - v;
    vec3  pos = iv * iv * P0 + 2.0 * v * iv * P1 + v * v * P2;
    vec3  tng = normalize(2.0 * iv * (P1 - P0) + 2.0 * v * (P2 - P1) + vec3(0.0, 0.0, 1e-4));

    float wv = w * pow(max(iv, 0.0), 0.7);

    // 풀잎 법선 : 바람이 풀잎 옆(sideV) 방향으로 밀면 접선이 sideV 와 평행해져
    // cross 가 0 이 될 수 있다. sideV 를 접선에 직교화하고, 그래도 퇴화하면 facing 으로 대체한다.
    vec3 sideO = sideV - tng * dot(sideV, tng);
    vec3 bn    = dot(sideO, sideO) > 1e-4
               ? normalize(cross(sideO, tng))
               : normalize(cross(tng, facing) + vec3(0.0, 0.0, 1e-4));

    // ── 시선 두께 보정 ──────────────────────────────────────
    vec3  camRight = normalize(vec3(camera.view[0][0], camera.view[1][0], camera.view[2][0]));
    float ortho    = abs(dot(bn, normalize(cameraPos - pos)));
    pos += sideV * across * wv * 0.5
         + camRight * across * wv * 0.5 * (1.0 - ortho);

    // ── 둥근 법선 ───────────────────────────────────────────
    vec3 n = normalize(bn + sideV * across * 0.6);

    vec4 worldPos = vec4(pos, 1.0);
    vec4 viewPos  = camera.view * worldPos;

    grass_out.worldPos  = pos;
    grass_out.normal    = n;
    grass_out.v         = v;
    grass_out.viewDepth = viewPos.z;
    grass_out.viewPos   = viewPos.xyz;
    grass_out.segs      = S;
    grass_out.dry       = c.w;

    gl_Position = camera.vp * worldPos;
}
