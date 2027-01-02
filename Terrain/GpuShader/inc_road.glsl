// ══════════════════════════════════════════════════════════════
//  inc_road.glsl — 놓은 길의 바닥
//
//  길 그림 (Landscape/Road/RoadLayer.cs, RGBA8, 0.5 m 간격, 존마다)
//    R : 길가까지의 거리 (거리 + 8) / 16. 음수면 길 안
//    G : 길 가운데까지의 거리 / 16
//    B : 종류 (0 한길, 1 마을 길, 2 산길, 3 돌길, 4 대로, 5 고샅, 6 둑길)
//  ! inc_feature_near.glsl 뒤에 넣는다 (GetRoadSoil, terrainHandles 를 쓴다)
// ══════════════════════════════════════════════════════════════
#ifndef INC_ROAD_GLSL
#define INC_ROAD_GLSL

uniform uvec2 uRoadHandle;                      // 존 길 그림 (없으면 0)

const float ROAD_EDGE_RANGE = 8.0;              // RoadLayer.EDGE_RANGE
const float ROAD_CENTER_RANGE = 16.0;           // RoadLayer.CENTER_RANGE
const float ROAD_RUT_OFFSET = 0.75;             // 가운데에서 수레바퀴 자국까지 (m)

vec2 RoadHash2(vec2 p)
{
    p = vec2(dot(p, vec2(127.1, 311.7)), dot(p, vec2(269.5, 183.3)));
    return fract(sin(p) * 43758.5453);
}

// 박석: 칸마다 점을 흩어 만든 불규칙한 돌. x = 줄눈까지의 정도, y = 돌마다의 밝기
vec2 RoadFlagstone(vec2 p)
{
    vec2 cell = floor(p), f = fract(p);
    float first = 8.0, second = 8.0, id = 0.0;
    for (int y = -1; y <= 1; y++)
        for (int x = -1; x <= 1; x++)
        {
            vec2 at = vec2(x, y);
            vec2 h = RoadHash2(cell + at);
            vec2 d = at + h * 0.8 + 0.1 - f;
            float dist = dot(d, d);
            if (dist < first) { second = first; first = dist; id = h.x; }
            else second = min(second, dist);
        }
    return vec2(sqrt(second) - sqrt(first), id);
}

// 길바닥의 색. under = 길이 없을 때의 땅색, soil = 길 흙 텍스처, soft = 한 화소의 크기 (m)
// cover 에 덮은 정도를 돌려준다
vec3 RoadColor(vec3 under, vec3 soil, vec4 picture, int kind, vec2 xy, float soft, out float cover)
{
    float edge   = picture.r * (2.0 * ROAD_EDGE_RANGE) - ROAD_EDGE_RANGE;
    float center = picture.g * ROAD_CENTER_RANGE;
    float rough  = GNoise(xy * 1.3 + 3.7) * 0.6 + GNoise(xy * 5.1 + 9.2) * 0.4 - 0.5;
    float wide   = max(soft, 0.08);

    float amount = kind == 3 ? 0.12 : kind == 4 ? 0.2 : kind == 2 ? 0.55 : kind >= 5 ? 0.3 : 0.4;          // 가장자리를 흔드는 폭 (m)
    cover = 1.0 - smoothstep(-wide, wide, edge + rough * amount);
    if (cover <= 0.0) return under;

    vec3 color;
    if (kind == 0)          // 한길: 다진 흙과 수레바퀴 자국
    {
        color = soil * ROAD_MID_TONE;
        float rut = 1.0 - smoothstep(0.10, 0.22 + wide, abs(center - ROAD_RUT_OFFSET + rough * 0.1));
        color *= 1.0 - 0.22 * rut;
        color *= 1.0 + 0.08 * (1.0 - smoothstep(0.1, 0.45, center));       // 바퀴 사이의 볼록한 곳
    }
    else if (kind == 1)     // 마을 길: 가장자리에 풀이 먹어 들어온다
    {
        color = soil * ROAD_LOW_TONE;
        float grassy = smoothstep(-0.7, 0.0, edge) * smoothstep(0.42, 0.7, GNoise(xy * 3.3 + 17.0));
        cover *= 1.0 - grassy * 0.75;
    }
    else if (kind == 2)     // 산길: 흙과 드러난 돌
    {
        color = soil * ROAD_LOW_TONE * 0.82;
        float stone = smoothstep(0.68, 0.76, GNoise(xy * 3.4 + 41.0)) * (1.0 - smoothstep(0.15, 0.4, wide));
        color = mix(color, vec3(0.43, 0.41, 0.37) * (0.8 + 0.5 * GNoise(xy * 11.0)), stone);
    }
    else if (kind == 4)     // 대로: 넓게 다진 흙, 수레바퀴 자국 두 벌, 양옆의 도랑
    {
        color = soil * ROAD_MID_TONE * 1.05;
        float rut = max(1.0 - smoothstep(0.10, 0.24 + wide, abs(center - ROAD_RUT_OFFSET - 0.4 + rough * 0.15)),
                        1.0 - smoothstep(0.10, 0.24 + wide, abs(center - ROAD_RUT_OFFSET - 2.6 + rough * 0.15)));
        color *= 1.0 - 0.16 * rut * (1.0 - smoothstep(0.4, 1.2, wide));
        float ditch = smoothstep(-1.15 - wide, -0.95, edge) * (1.0 - smoothstep(-0.40, -0.25 + wide, edge));
        float curb  = 1.0 - smoothstep(0.08, 0.16 + wide, abs(edge + 1.2));      // 도랑 안쪽의 돌 가장자리
        color = mix(color, soil * ROAD_LOW_TONE * 0.45, ditch * 0.85);
        color = mix(color, vec3(0.44, 0.42, 0.38) * (0.8 + 0.4 * GNoise(xy * 4.0)), curb * (1.0 - smoothstep(0.2, 0.6, wide)));
    }
    else if (kind == 5)     // 고샅: 좁은 흙길과 드문드문한 디딤돌
    {
        color = soil * ROAD_LOW_TONE * 0.95;
        vec2 stone = RoadFlagstone(xy * 1.8 + 5.0);
        float flat_ = step(0.62, stone.y) * smoothstep(0.16, 0.24 + wide, stone.x) * (1.0 - smoothstep(0.35, 0.65, center));
        color = mix(color, vec3(0.46, 0.44, 0.40) * (0.85 + 0.3 * GNoise(xy * 9.0)), flat_ * (1.0 - smoothstep(0.15, 0.4, wide)));
    }
    else if (kind == 6)     // 둑길: 풀이 섞인 흙. 가운데만 밟혀 드러난다
    {
        color = soil * ROAD_LOW_TONE * 0.9;
        float bare = 1.0 - smoothstep(0.12, 0.40, center + rough * 0.3);
        float grassy = smoothstep(0.35, 0.65, GNoise(xy * 2.7 + 23.0));
        cover *= 1.0 - (1.0 - bare) * (0.35 + 0.55 * grassy);
    }
    else                    // 돌길: 박석
    {
        vec2 stone = RoadFlagstone(xy * 1.5);
        vec3 face  = mix(vec3(0.40, 0.39, 0.36), vec3(0.56, 0.54, 0.49), stone.y);
        face *= 0.88 + 0.24 * GNoise(xy * 9.0 + 2.0);
        float joint = 1.0 - smoothstep(0.04, 0.10 + wide * 1.5, stone.x);
        vec3 near  = mix(face, soil * ROAD_LOW_TONE * 0.7, joint);
        vec3 far   = mix(vec3(0.48, 0.465, 0.425), soil * ROAD_LOW_TONE * 0.7, 0.12);
        color = mix(near, far, smoothstep(0.25, 0.6, wide));
    }
    return color;
}

#endif
