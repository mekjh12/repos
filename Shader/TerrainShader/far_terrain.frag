#version 450 core

layout(location = 0) out vec4 gAlbedo;
layout(location = 1) out vec4 gPosition;
layout(location = 2) out vec4 gNormal;
layout(location = 3) out float gDepth;

layout(std140, binding = 0) uniform CameraBlock {
    mat4 view; mat4 proj; mat4 vp; vec4 cameraPos;
} camera;

in vec2 vUv;
in vec4 fragPos;
in float viewDepth;
in vec3 viewPosOut;

uniform sampler2D uHeightMap;
uniform sampler2D uNormalMap;   // ← 추가
uniform float heightScale;

uniform sampler2D gTextureHeight0;
uniform sampler2D gTextureHeight1;
uniform sampler2D gTextureHeight2;
uniform sampler2D gTextureHeight3;
uniform sampler2D gTextureHeight4;

uniform float gHeight0 = 0.1;
uniform float gHeight1 = 0.35;
uniform float gHeight2 = 0.5;
uniform float gHeight3 = 0.7;
uniform float gHeight4 = 0.8;
uniform float gColorTexcoordScaling = 800.0;

vec4 BlendByHeight(float height)
{
    float worldTexScale = gColorTexcoordScaling * 0.0009;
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
    float height = texture(uHeightMap, vUv).r;

    vec3 n = texture(uNormalMap, vUv).rgb * 2.0 - 1.0;  // 언패킹
    vec3 normal = normalize(n);  // XZY 없이 그대로

    vec4 albedo = BlendByHeight(height);

    gAlbedo   = vec4(albedo.rgb, 1.0);
    gPosition = vec4(fragPos.xyz, 1.0);
    gNormal   = vec4(normal, 1.0);
    gDepth    = viewDepth / 10000.0;
}