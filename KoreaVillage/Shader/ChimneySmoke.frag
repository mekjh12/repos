#version 430 core
// ══════════════════════════════════════════════════════════════
//  ChimneySmoke.frag — 굴뚝 연기의 모양
//
//  깊이 테스트를 쓰지 않는다. G-버퍼의 선형 깊이와 견주어 뒤에 있으면 버리고, 가까우면 옅게 한다
//  그래서 지붕과 땅에 닿는 곳에 칼로 자른 듯한 줄이 생기지 않는다
//
//  내보내는 색에는 알파가 이미 곱해져 있다 (블렌드 One, OneMinusSrcAlpha)
// ══════════════════════════════════════════════════════════════
#include "./../../Shader/DeferredShader/inc_gbuffer.glsl"      // GBufDecodeDepth()

uniform sampler2D gDepth;                   // G-버퍼의 선형 깊이
uniform sampler2D uSmokeNoise;              // 되풀이되는 무늬 (R, 평균 0.5)
uniform vec2 uScreenSize = vec2(1920.0, 1080.0);        // 그리는 화면의 크기 (픽셀)

in vec2  vCorner;
in vec2  vNoiseUv;
in vec3  vColor;
flat in float vAlpha;
flat in float vErode;
flat in float vViewZ;
flat in float vSoftness;

out vec4 fragColor;

void main()
{
    float round2 = dot(vCorner, vCorner);
    if (round2 >= 1.0) discard;

    float sceneZ = GBufDecodeDepth(textureLod(gDepth, gl_FragCoord.xy / uScreenSize, 0.0).r);
    float soft   = clamp((sceneZ - vViewZ) / vSoftness + 0.5, 0.0, 1.0);
    if (soft <= 0.0) discard;

    // 가장자리로 갈수록 무늬에 뜯긴다
    float noise = texture(uSmokeNoise, vNoiseUv).r * 0.65 + texture(uSmokeNoise, vNoiseUv * 2.3 + 0.37).r * 0.35;
    float body  = (1.0 - round2) * (1.0 - round2 * 0.5);
    float shape = clamp(body * 1.5 - (1.0 - noise) * vErode * 1.1, 0.0, 1.0);

    float alpha = vAlpha * shape * soft;
    fragColor = vec4(vColor * alpha, alpha);
}