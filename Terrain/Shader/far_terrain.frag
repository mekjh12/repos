#version 450 core
layout(location = 0) out vec4 gAlbedo;
layout(location = 1) out vec4 gPosition;
layout(location = 2) out vec4 gNormal;
layout(location = 3) out float gDepth;

// 카메라 UBO
layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
    vec4 cameraPos;
} camera;

in vec2 vUv;
in vec4 fragPos;
in float viewDepth;
in vec3 viewPosOut;
in float vHRatio;


uniform sampler2D uHeightMap;
uniform sampler2D uNormalMap;
uniform sampler2D gTextureHeight0;
uniform sampler2D gTextureHeight1;
uniform sampler2D gTextureHeight2;
uniform sampler2D gTextureHeight3;
uniform sampler2D gTextureHeight4;
uniform sampler2D gDetailMap;
uniform sampler2D gRockTexture;          // ⭐ 바위 텍스처

uniform float gHeight0 = 100;
uniform float gHeight1 = 200;
uniform float gHeight2 = 500;
uniform float gHeight3 = 800;
uniform float gHeight4 = 1200;
uniform float gColorTexcoordScaling = 800.0;
uniform float gSlopeBlendEdge0 = 0.35;  // ⭐ smoothstep 시작 (평지→바위 전환 시작)
uniform float gSlopeBlendEdge1 = 0.60;  // ⭐ smoothstep 끝   (완전 바위 전환 완료)

// ── 헬퍼 함수: 노이즈 ──
float hash21(vec2 p) {
    return fract(sin(dot(p, vec2(12.9898, 78.233))) * 43758.5453123);
}

float noise2d(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(hash21(i), hash21(i + vec2(1.0, 0.0)), f.x),
               mix(hash21(i + vec2(0.0, 1.0)), hash21(i + vec2(1.0, 1.0)), f.x), f.y);
}

vec4 BlendByHeight(float height)
{
    float worldTexScale = gColorTexcoordScaling * 0.0001 * 9;
    vec2 uv = fragPos.xy * worldTexScale;

    if (height < gHeight0)
        return texture(gTextureHeight0, uv);
    else if (height < gHeight1) {
        float f = (height - gHeight0) / (gHeight1 - gHeight0);
        return mix(texture(gTextureHeight0, uv), texture(gTextureHeight1, uv), f);
    }
    else if (height < gHeight2) {
        float f = (height - gHeight1) / (gHeight2 - gHeight1);
        return mix(texture(gTextureHeight1, uv), texture(gTextureHeight2, uv), f);
    }
    else if (height < gHeight3) {
        float f = (height - gHeight2) / (gHeight3 - gHeight2);
        return mix(texture(gTextureHeight2, uv), texture(gTextureHeight3, uv), f);
    }
    else {
        float f = clamp((height - gHeight3) / (gHeight4 - gHeight3), 0.0, 1.0);
        return mix(texture(gTextureHeight3, uv), texture(gTextureHeight4, uv), f);
    }
}

void main()
{
    float baseWorldHeight = vHRatio;

    // 1. 노멀 계산
    float pixelDist = 100.0;
    float strength  = baseWorldHeight / pixelDist;
    vec3 n = texture(uNormalMap, vUv).rgb * 2.0 - 1.0;
    n.xy *= strength;
    vec3 normal = normalize(n);

    // 2. 경사도 계산
    float slope = 1.0 - clamp(normal.z, 0.0, 1.0);

    // 3. 고도 노이즈 변조
    float noiseScale  = 0.01;
    float noiseWeight = mix(60.0, 150.0, slope);
    float noiseVal    = noise2d(fragPos.xy * noiseScale);
    float slopeOffset = slope * 250.0;
    float finalModHeight = baseWorldHeight + (noiseVal - 0.5) * noiseWeight + slopeOffset;

    // 4. 고도 기반 텍스처 블렌딩
    vec4 albedo = BlendByHeight(finalModHeight);

    // 5. ⭐ 바위 텍스처 블렌딩
    float worldTexScale = gColorTexcoordScaling * 0.00001;
    vec4  rockColor     = texture(gRockTexture, fragPos.xy * worldTexScale);
    float slopeBlend    = smoothstep(gSlopeBlendEdge0, gSlopeBlendEdge1, slope);
    albedo = mix(albedo, rockColor, slopeBlend);

    // 6. 디테일맵
    albedo.rgb *= texture(gDetailMap, vUv * 50.0).rgb;

    gAlbedo   = vec4(albedo.rgb, 1.0);
    gPosition = vec4(fragPos.xyz, 1.0);
    gNormal   = vec4(normal, 1.0);
    gDepth    = viewDepth / 100000.0;
}