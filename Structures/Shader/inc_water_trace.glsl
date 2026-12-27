//? #version 430 core
// ══════════════════════════════════════════════════════════════
//  inc_water_trace.glsl — 수면에 비친 풍경 찾기
//
//  풍경을 다시 그리지 않는다. 이미 그린 화면(uScene)과 깊이(gDepth)에서 비친 것을 찾는다
//
//    1. 잔물결이 없는 평평한 수면으로 본다. 물결은 결과를 읽을 때 자리를 흔들어 넣는다 (GetMirrored)
//    2. 비친 시선은 화면에서 곧은 선이다. 수면의 자리에서 소실점까지를 나누어 깊이와 견준다
//       선 위의 비율 t 에서 시선의 깊이는 z / (1 - t) 이다. 나누기 한 번이면 된다
//    3. 풍경의 뒤로 넘어간 곳을 찾으면 반씩 좁힌다
//    4. 찾지 못하면 하늘과 구름을 쓴다
//
//  절반 해상도로 그린다 (WaterReflect.frag, FarWaterReflect.frag)
//  속도 : 픽셀마다 깊이를 읽는 횟수는 TRACE_STEPS + TRACE_REFINES × TRACE_TRIES (12번)를 넘지 않는다
// ══════════════════════════════════════════════════════════════
#ifndef INC_WATER_TRACE_GLSL
#define INC_WATER_TRACE_GLSL

#include "./../../Shader/DeferredShader/inc_gbuffer.glsl"               // GBufDecodeDepth()
#include "./../../Shader/DeferredShader/inc_water.glsl"                 // GetWaterSky(), GetWaterMirror(), SkyToneMap()
#include "./../../Renderer/Atmosphere/inc_cloud_sample.glsl"            // SampleCloudMap()

uniform sampler2D gDepth;                   // G-버퍼의 선형 깊이
uniform sampler2D uScene;                   // 물을 그리기 전의 화면
uniform vec2 uScreenSize = vec2(1920.0, 1080.0);        // 전체 화면의 크기 (픽셀)

layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
    vec4 cameraPos;
} camera;

const int   TRACE_STEPS   = 8;              // 선을 나누는 수. 12 로 늘려도 화면은 거의 같다
const int   TRACE_REFINES = 4;              // 찾은 뒤 반씩 좁히는 수
const int   TRACE_TRIES   = 1;              // 좁혀 보는 최대 횟수. 앞에 선 것의 뒤를 지나갈 때 다시 찾으려면 늘린다
const float SKY_VIEW_Z    = 90000.0;        // 이보다 먼 깊이는 하늘이다 (m). 그린 것이 없는 픽셀은 100,000 이다
const vec2  MIRROR_START  = vec2(0.05, 0.09);       // 비치는 정도가 이 사이일 때 풍경이 나타난다. 덜 비치는 곳(약 30도보다 가파르게 내려다보는 물)에서는 찾지 않는다
const vec3  SCREEN_FADE   = vec3(0.04, 0.10, 0.02); // 화면의 옆, 위, 아래 가장자리에서 풍경이 사라지는 폭 (화면에 대한 비율)

float GetSceneZ(vec2 uv)
{
    return GBufDecodeDepth(textureLod(gDepth, uv, 0.0).r);
}

/// 화면의 가장자리에서 0 이 되는 값. 화면 밖의 풍경은 알 수 없으므로 미리 하늘로 넘긴다. uv = 찾은 자리, from = 물의 자리
float GetScreenFade(vec2 uv, vec2 from)
{
    // 시선이 화면에서 곧게 서 있으면 옆으로 벗어나지 않는다. 옆으로 간 만큼만 지운다
    float side = mix(1.0, smoothstep(0.0, SCREEN_FADE.x, min(uv.x, 1.0 - uv.x)), clamp(abs(uv.x - from.x) / SCREEN_FADE.x, 0.0, 1.0));
    return side * smoothstep(0.0, SCREEN_FADE.y, 1.0 - uv.y) * smoothstep(0.0, SCREEN_FADE.z, uv.y);
}

/// 그린 화면의 색. 네 픽셀의 한가운데를 읽어 평균을 얻는다. 절반 해상도에서 나뭇잎이 덜 반짝인다
vec3 GetSceneColor(vec2 uv)
{
    return textureLod(uScene, floor(uv * uScreenSize + 0.5) / uScreenSize, 0.0).rgb;
}

/// 비친 풍경 (rgb = 화면 값, a = 믿는 정도).
///   from : 수면의 자리 (카메라 상대, m), dir : 비친 방향 (단위벡터), bias : 처음 만난 것으로 치지 않는 깊이의 여유 (비율)
vec4 TraceScene(vec3 from, vec3 dir, float bias)
{
    vec3 start = mat3(camera.view) * from, move = mat3(camera.view) * dir;
    if (start.z <= 0.0 || move.z <= 0.02) return vec4(0.0);             // 카메라 쪽으로 돌아오는 시선은 화면에 없다

    vec2 focal = vec2(camera.proj[0][0], camera.proj[1][1]) * 0.5;
    vec2 near  = start.xy / start.z * focal + 0.5;
    vec2 path  = move.xy / move.z * focal + 0.5 - near;                 // 소실점까지

    // 화면을 벗어나는 곳까지만 나눈다
    vec2  safe  = mix(vec2(1e-6), path, greaterThan(abs(path), vec2(1e-6)));
    vec2  room  = (step(0.0, safe) - near) / safe;
    float reach = clamp(min(room.x, room.y), 0.0, 1.0);

    float before = 0.0, sceneZ = 0.0;
    int   tries  = 0;
    for (int i = 1; i <= TRACE_STEPS; i++)
    {
        float part = float(i) / float(TRACE_STEPS);
        float t    = reach * part * sqrt(part);                         // 물가에서 촘촘하고 멀수록 성기다
        float rayZ = start.z / max(1.0 - t, 1e-4);
        sceneZ = GetSceneZ(near + path * t);
        if (tries < TRACE_TRIES && rayZ - sceneZ > bias * rayZ && sceneZ < SKY_VIEW_Z)         // 하늘은 막지 않는다
        {
            // 풍경의 앞(low)과 뒤(high) 사이를 반씩 좁힌다
            tries++;
            float low = before, high = t, foundZ = sceneZ;
            for (int k = 0; k < TRACE_REFINES; k++)
            {
                float middle = (low + high) * 0.5, middleZ = start.z / (1.0 - middle);
                float behindZ = GetSceneZ(near + path * middle);
                if (middleZ - behindZ > bias * middleZ && behindZ < SKY_VIEW_Z)
                {
                    high = middle;
                    rayZ = middleZ;
                    foundZ = behindZ;
                }
                else low = middle;
            }

            // 좁힌 뒤에도 멀리 떨어져 있으면 앞에 선 것의 뒤를 지나간 것이다. 지나쳐서 더 찾는다
            float thick = 1.5 + foundZ * 0.08 + foundZ * foundZ / start.z * (high - low) * 2.0;
            if (rayZ - foundZ < thick)
            {
                vec2 uv = near + path * high;
                return vec4(GetSceneColor(uv), GetScreenFade(uv, near));
            }
        }
        before = t;
    }

    // 끝까지 막히지 않았다. 소실점이 화면 안의 하늘이면 그 하늘이 곧 비친 하늘이다 (마지막 걸음이 소실점이다)
    vec2 end = near + path;
    if (reach < 1.0 || sceneZ < SKY_VIEW_Z) return vec4(0.0);
    return vec4(GetSceneColor(end), GetScreenFade(end, near));
}

/// 수면에 비친 것 (화면 값). from = 수면의 자리 (카메라 상대, m)
vec3 GetReflection(vec3 from, float bias)
{
    vec3  toEye  = normalize(-from);
    toEye.z = max(toEye.z, 0.004);
    vec3  dir    = vec3(-toEye.xy, toEye.z);
    float amount = smoothstep(MIRROR_START.x, MIRROR_START.y, GetWaterMirror(toEye.z));
    vec4  found  = amount > 0.0 ? TraceScene(from, dir, bias) : vec4(0.0);
    found.a *= amount;
    if (found.a >= 1.0) return found.rgb;

    vec3 up    = normalize(vec3(dir.xy, dir.z + 0.02));     // 비침을 껐을 때와 같은 하늘 (River.frag)
    vec3 sky   = GetWaterSky(up);
    vec4 cloud = SampleCloudMap(up);
    if (cloud.a > 0.001) sky = mix(sky, SkyToneMap(cloud.rgb / cloud.a), cloud.a);
    return mix(sky, found.rgb, found.a);
}

#endif
