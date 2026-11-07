//? #version 450 core

#ifndef INC_GRASS_NOISE_GLSL
#define INC_GRASS_NOISE_GLSL

// ══════════════════════════════════════════════════════════════
//  풀 해시 / 노이즈 — 컴퓨트(풀잎 생성)와 지형 프래그먼트(풀밭 지면색)가 공유한다
//
//  ※ 반드시 월드 좌표로 해시할 것.
//    존 로컬 셀 번호로 해시하면 3×3 윈도우가 이동할 때 풀 배치가 통째로 바뀐다.
//  ※ inc_noise.glsl 의 ValueNoise 는 sin() 해시라 월드 좌표가 커지면 GPU 에서 정밀도가 무너진다.
//    여기는 fract 기반 해시만 쓴다.
// ══════════════════════════════════════════════════════════════

float GHash12(vec2 p)
{
    vec3 p3 = fract(vec3(p.xyx) * 0.1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return fract((p3.x + p3.y) * p3.z);
}

vec2 GHash22(vec2 p)
{
    vec3 p3 = fract(vec3(p.xyx) * vec3(0.1031, 0.1030, 0.0973));
    p3 += dot(p3, p3.yzx + 33.33);
    return fract((p3.xx + p3.yz) * p3.zy);
}

// 값 노이즈 (0~1)
float GNoise(vec2 p)
{
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(GHash12(i),                  GHash12(i + vec2(1.0, 0.0)), f.x),
               mix(GHash12(i + vec2(0.0, 1.0)), GHash12(i + vec2(1.0, 1.0)), f.x), f.y);
}

#endif // INC_GRASS_NOISE_GLSL
