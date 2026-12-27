// ══════════════════════════════════════════════════════════════
//  inc_cloud_sample.glsl — 구운 구름 지도 읽기
//
//  하늘을 그리는 디퍼드와, 하늘을 비추는 강(WaterReflect)이 함께 쓴다
//  값은 CloudMapRenderer 가 준다 (Common.CloudView)
// ══════════════════════════════════════════════════════════════
#ifndef INC_CLOUD_SAMPLE_GLSL
#define INC_CLOUD_SAMPLE_GLSL

#include "inc_cloud_map.glsl"       // CloudDirToUv()

// ── 구름 지도 ────────────────────────────────────────────────
// 위쪽 반구, 선형 HDR (rgb = 알파가 이미 곱해진 구름빛, a = 덮은 정도). 굽기는 CloudMapRenderer 가 담당.
uniform sampler2D uCloudMapPrev;                // 사라지는 장
uniform sampler2D uCloudMapCur;                 // 나타나는 장
uniform float     uCloudBlend      = 0.0;       // 0 = 사라지는 장, 1 = 나타나는 장
uniform vec3      uCloudOffsetPrev = vec3(0.0); // 사라지는 장을 구운 뒤 카메라와 구름이 움직인 거리 (m)
uniform vec3      uCloudOffsetCur  = vec3(0.0); // 나타나는 장을 구운 뒤 카메라와 구름이 움직인 거리 (m)
uniform float     uCloudHeight     = 0.0;       // 카메라에서 구름까지의 높이 (m). 0 = 구름 없음

/// <summary>
/// 구름 지도 샘플링. 구운 뒤에 움직인 만큼 읽는 자리를 옮긴다.
/// </summary>
vec4 SampleCloudMap(vec3 rayDir)
{
    if (uCloudHeight <= 0.0 || rayDir.z <= 0.0) return vec4(0.0);

    // 시선이 구름 높이에 닿는 거리 (지구 곡률 포함. 지평선 쪽에서 한없이 멀어지지 않게)
    const float EARTH_RADIUS = 6356000.0;
    float b = EARTH_RADIUS * rayDir.z;
    float c = uCloudHeight * (2.0 * EARTH_RADIUS + uCloudHeight);
    vec3  p = rayDir * (c / (b + sqrt(b * b + c)));

    return mix(textureLod(uCloudMapPrev, CloudDirToUv(p + uCloudOffsetPrev), 0.0),
               textureLod(uCloudMapCur,  CloudDirToUv(p + uCloudOffsetCur),  0.0), uCloudBlend);
}

#endif
