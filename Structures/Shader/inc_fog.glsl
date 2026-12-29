//? #version 430 core
// ══════════════════════════════════════════════════════════════
//  inc_fog.glsl — 안개 : 눈에서 그 자리까지 안개를 얼마나 지나는가
//
//  안개는 둘이다. 모두 그 자리의 바닥(둘레의 낮은 땅, 강에서는 수면)에서 잰 높이로 옅어진다
//    깔린 안개 : 새벽에 골짜기와 강에 낮게 깔린다. 무늬가 바람에 흘러 짙고 옅은 곳이 생긴다. 지붕과 나무 꼭대기는 나온다
//    온통 안개 : 흐린 날. 두껍고 거의 고르다. 100 ~ 200 m 앞까지만 보인다
//
//  깔린 안개는 시선이 안개의 층을 지나는 구간만 몇 걸음으로 나누어 더한다. 위에서 내려다보면 땅 바로 위의 짧은 구간뿐이다
//  값은 FogBlock 으로 온다 (Structures.FogRenderer). 안개가 없으면 모두 0 이다
//
//  화면 전체는 FogTrace.frag 가, 연기는 ChimneySmoke.vert 가 부른다. 같은 식을 쓰므로 함께 잠긴다
// ══════════════════════════════════════════════════════════════
#ifndef INC_FOG_GLSL
#define INC_FOG_GLSL

layout(std140, binding = 8) uniform FogBlock {
    vec4 window;        // xy = 바닥 지도의 왼쪽 아래 (월드 m), z = 1 / 지도 한 변 (1/m)
    vec4 low;           // 깔린 안개. x = 짙기 (1/m), y = 높이 (m), z = 땅의 안개의 양, w = 강의 안개의 양 (0 ~ 1.5)
    vec4 wide;          // 온통 안개. x = 짙기 (1/m), y = 1 / 두께 (1/m), w = 하늘이 흐린 정도 (0 ~ 1)
    vec4 drift;         // 무늬가 바람에 흘러간 거리 (무늬 한 변의 비율). xy = 큰 무늬, zw = 작은 무늬
} fog;

uniform sampler2D uFogMap;          // 32 m 간격. R = 바닥의 높이 (m), G = 안개가 고이는 땅인가, B = 강인가 (0 ~ 1)
uniform sampler2D uFogNoise;        // 되풀이되는 무늬 둘 (R, G)

const float FOG_DISTANCE   = 6000.0;        // 이보다 먼 곳은 여기까지만 잰다 (m). 하늘도 이 거리로 본다
const float FOG_LARGE      = 1.0 / 520.0;   // 1 / 큰 무늬 한 변 (1/m)
const float FOG_SMALL      = 1.0 / 170.0;   // 1 / 작은 무늬 한 변 (1/m)
const float FOG_TEXELS     = 256.0;         // 무늬 한 변의 텍셀 수. FogNoise.SIZE 와 같아야 한다
const float FOG_TOP_RANGE  = 2.3;           // 무늬와 강 때문에 가장 높아지는 비율

/// 바닥 지도에서 읽는다. 지도의 밖에는 안개가 없다 (가장자리의 양이 0 이다)
vec3 GetFogGround(vec2 worldXY)
{
    return textureLod(uFogMap, (worldXY - fog.window.xy) * fog.window.z, 0.0).rgb;
}

/// 그 자리의 깔린 안개의 짙기 (1/m).
///   p : 월드 자리 (m), stepLength : 걸음의 길이 (m). 걸음이 길면 무늬도 흐린 것을 읽는다
float GetLowFog(vec3 p, float stepLength)
{
    vec3  ground = GetFogGround(p.xy);
    float amount = ground.g * fog.low.z + ground.b * fog.low.w;
    float height = max(p.z - ground.r, 0.0);
    if (amount < 0.01 || height > fog.low.y * FOG_TOP_RANGE) return 0.0;

    float lod   = floor(log2(max(stepLength * 0.4 * FOG_TEXELS * FOG_LARGE, 1.0)) + 0.5);     // 밉맵 두 장을 섞지 않는다. 읽는 값이 절반으로 준다
    float large = textureLod(uFogNoise, p.xy * FOG_LARGE + fog.drift.xy, lod).r;
    float small = textureLod(uFogNoise, (p.xy + height * vec2(3.0, 2.0)) * FOG_SMALL + fog.drift.zw, lod + 1.0).g;
    float shape = large * 0.62 + small * 0.38;

    // 양이 적으면 무늬의 짙은 곳에만 남는다
    float start = mix(0.62, 0.31, clamp(amount, 0.0, 1.0));
    float cover = smoothstep(start, start + 0.36, shape);

    // 윗면은 무늬를 따라 너울지고, 위로 갈수록 천천히 옅어진다. 높이가 고르면 멀리서 벽처럼 보인다
    float swell = smoothstep(0.28, 0.72, large) + (small - 0.5) * 0.7;
    float top   = fog.low.y * clamp(0.25 + 1.35 * swell, 0.25, 1.7) * (1.0 + 0.3 * ground.b);
    float under = 1.0 - min(height / top, 1.0);
    return fog.low.x * max(amount, 0.5) * cover * under * sqrt(under);
}

/// 눈에서 그 자리까지 남는 빛의 비율 (1 = 안개 없음).
///   relPos : 카메라 상대 위치 (m), eye : 눈의 자리 (월드), steps : 깔린 안개를 나누는 걸음 수
float GetFogTransmittance(vec3 relPos, vec3 eye, int steps)
{
    if (fog.low.x + fog.wide.x <= 0.0) return 1.0;

    float len = length(relPos);
    relPos *= min(1.0, FOG_DISTANCE / max(len, 0.01));

    // 강바닥까지 재면 물 위가 너무 짙어진다. 강에서는 바닥 지도의 높이인 수면에서 멈춘다
    float eyeFloor = GetFogGround(eye.xy).r;
    vec3  endGround = GetFogGround(eye.xy + relPos.xy);
    float endFloor = endGround.r;
    if (endGround.b > 0.3 && eye.z > endFloor && eye.z + relPos.z < endFloor) relPos *= (eye.z - endFloor) / -relPos.z;

    len = length(relPos);
    float eyeHeight = eye.z - eyeFloor;
    float endHeight = eye.z + relPos.z - endFloor;
    float rise      = endHeight - eyeHeight;
    float depth     = 0.0;

    // ── 온통 안개 : 식 하나로 구한다 ─────────────────────────
    if (fog.wide.x > 0.0)
    {
        float a = max(eyeHeight, 0.0) * fog.wide.y, b = max(endHeight, 0.0) * fog.wide.y, d = b - a;
        float mean  = abs(d) < 0.01 ? exp(-a) * (1.0 - 0.5 * d) : (exp(-a) - exp(-b)) / d;
        vec2  halfway = eye.xy + relPos.xy * min(0.5, 60.0 / max(len, 1.0));       // 가까운 곳의 무늬만 보인다
        float uneven = textureLod(uFogNoise, halfway * FOG_SMALL + fog.drift.zw, 2.0).r;
        depth += fog.wide.x * mean * len * (0.8 + 0.4 * uneven);
    }

    // ── 깔린 안개 : 층을 지나는 구간만 걷는다 ────────────────
    float top = fog.low.y * FOG_TOP_RANGE;
    if (fog.low.x > 0.0 && min(eyeHeight, endHeight) < top)
    {
        float from = eyeHeight > top ? (top - eyeHeight) / rise : 0.0;
        float to   = endHeight > top ? (top - eyeHeight) / rise : 1.0;
        float bend = eyeHeight > top ? 1.0 : 2.0;       // 안개 속에서 보면 가까운 곳을 촘촘히 걷는다

        float before = 0.0;
        for (int i = 0; i < steps; i++)
        {
            float after  = pow(float(i + 1) / float(steps), bend);
            float middle = from + (to - from) * (before + after) * 0.5;
            float stride = (to - from) * (after - before) * len;
            depth += GetLowFog(eye + relPos * middle, stride) * stride;
            before = after;
        }
    }
    return exp(-depth);
}

#endif
