//? #version 450 core

#ifndef INC_GRASS_COMMON_GLSL
#define INC_GRASS_COMMON_GLSL

#include "./../Grass/inc_grass_noise.glsl"    // GHash12 / GHash22 / GNoise

// ══════════════════════════════════════════════════════════════
//  풀 렌더링 공통 — 컴퓨트(생성)와 버텍스(드로우)가 함께 쓴다
// ══════════════════════════════════════════════════════════════

// ── 블레이드 메시 / LOD ───────────────────────────────────────
// 인덱스 드로우 : 마디 S 개 블레이드 = 고유 정점 2S+1 개, 인덱스 (S-1)×6+3 개
//   정점 id : row*2 + (0=왼쪽, 1=오른쪽), 마지막 2*S = 끝점
//
//   LOD | 마디 | 정점 | 인덱스 | 삼각형 | 거리 (기본값)
//    0  |  5   |  11  |   27   |   9    | ~ 20m
//    1  |  3   |   7  |   15   |   5    | 20 ~ 35m
//    2  |  2   |   5  |    9   |   3    | 35 ~ 55m
//    3  |  1   |   3  |    3   |   1    | 55m ~
//
// 마디 수는 드로우마다 유니폼(uGrassSegs)으로 넘긴다. GRASS_SEGS 는 최대값(LOD0)이다.
// C# GrassRenderer.LOD_SEGS 와 같아야 한다.
const int GRASS_SEGS      = 5;
const int GRASS_LOD_COUNT = 4;

// ── 거리 버킷 ─────────────────────────────────────────────────
// 풀잎은 카메라 거리로 버킷에 나뉘어 담기고, C# 이 버킷 0 (가장 가까움) 부터 차례로 그린다.
// 앞 풀잎이 깊이를 먼저 써서 뒤 풀잎의 프래그먼트가 Early-Z 로 걸러진다.
//   고리 방식 : 0~3 / 3~7 / 7~14 / 14~LOD1 (마디 5) / LOD1~LOD2 (마디 3) / LOD2~ (마디 1)
//   이전 방식 : LOD 버킷 3개
// 버킷 경계·마디 수·구역 시작·용량은 C# 이 유니폼 배열로 넘긴다. 최대 개수만 여기서 정한다.
const int GRASS_BUCKET_MAX = 8;

// ── 존 격자 (terrain_near.tcs 와 동일) ───────────────────────
const int   GRASS_CELL_DIM  = 16;
const float GRASS_ZONE_SIZE = 256.0;
const float GRASS_CELL_SIZE = GRASS_ZONE_SIZE / float(GRASS_CELL_DIM);  // 16m

// ── 블레이드 SSBO ─────────────────────────────────────────────
// 버킷마다 구역을 나눠 쓴다 : 버킷 b 의 i 번째 풀잎 = 레코드 (uGrassBucketBase[b] + i)
// 구역 크기(용량)는 버킷마다 다르다 — 가까운 고리는 면적이 작아 풀잎이 적다
// 레코드 = vec4 3개 (48B)
//   [0] xyz = 뿌리 월드 좌표,            w = 해시 시드
//   [1] xy  = 방향 벡터(cos/sin),        z = 높이(m),    w = 폭(m)
//   [2] xyz = 끝점 월드 오프셋(바람 적용), w = 마른 정도 (0 싱싱 ~ 1 마름)
// ※ 해시·삼각함수·바람을 컴퓨트에서 1회 계산하고 정점 11개가 읽어 쓴다
const int GRASS_STRIDE = 3;
layout(std430, binding = 13) buffer GrassBlades { vec4 grassBlade[]; };

// ── 간접 드로우 명령 (glDrawElementsIndirect) ────────────────
// 버킷마다 1개, 최대 GRASS_BUCKET_MAX 개. std430 에서 이 구조체 배열의 스트라이드는 20B 로
// DrawElementsIndirectCommand 와 정확히 같다 → C# 은 오프셋 버킷 × 20 으로 드로우한다.
struct GrassDrawCmd
{
    uint count;          // 인덱스 수 (C#이 버킷의 마디 수에 맞춰 넣는다 : 27 / 15 / 3)
    uint instanceCount;  // 컴퓨트가 atomicAdd 로 채운다
    uint firstIndex;     // 공용 IBO 안의 시작 위치 (마디 5 → 0, 마디 3 → 27, 마디 1 → 42)
    int  baseVertex;
    uint baseInstance;   // 사용 안 함 (구역 시작은 uGrassBladeBase 유니폼으로 넘긴다)
};
// ── 풀잎 묶음 ─────────────────────────────────────────────────
// 인스턴스 하나 = 풀잎 uGrassGroup 장 (최대 GRASS_GROUP_MAX).
// 풀잎 하나를 인스턴스 하나로 그리면 정점 3~11개짜리 인스턴스가 수만 개가 되는데,
// AMD GCN(RX 580) 은 인스턴스마다 정점 웨이브와 앞단 비용이 따로 들어 풀잎 수에 비례해 느려진다.
// 묶으면 인스턴스 수가 1/32 로 줄고 웨이브 하나가 풀잎 여러 장의 정점을 처리한다.
//   instanceCount = ⌈버킷 풀잎 수 / uGrassGroup⌉ (컴퓨트가 자리 % uGrassGroup == 0 일 때 +1)
//   마지막 묶음의 빈자리는 정점 셰이더가 grassBladeCount 와 비교해 버린다.
//const int GRASS_GROUP_MAX = 32;
const int GRASS_GROUP_MAX = 128;

// 명령 배열 뒤에 버킷별 풀잎 수를 둔다 (오프셋 GRASS_BUCKET_MAX × 20 = 160B).
// 간접 드로우는 앞쪽 명령만 읽으므로 같은 버퍼에 있어도 상관없다. 새 바인딩이 필요 없다.
layout(std430, binding = 12) buffer GrassCmdBuf
{
    GrassDrawCmd grassCmd[GRASS_BUCKET_MAX];
    uint         grassBladeCount[GRASS_BUCKET_MAX];   // 컴퓨트가 atomicAdd 로 채운다 (용량을 넘을 수 있음)
};

#endif // INC_GRASS_COMMON_GLSL
