#version 430 core

#include "./../../Shader/DeferredShader/inc_gbuffer.glsl"

// G-버퍼 출력. 섀도맵에 그릴 때는 컬러 버퍼가 없어 깊이만 남는다
layout(location = 0) out vec4  gAlbedo;
layout(location = 1) out vec4  gNormal;
layout(location = 2) out float gDepth;

in vec2 pass_textureCoords;
in vec3 pass_normals;
in float pass_viewZ;
flat in vec4 pass_dye;              // 옷의 물감. rgb = 물들일 색 / 천의 밝기, a = 물드는 정도

uniform sampler2D diffuseMap;

void main(void)
{
    vec4 color = texture(diffuseMap, pass_textureCoords);
    if (color.a < 0.1) discard;

    // 천의 밝기(주름, 바느질)는 남기고 색만 바꾼다 (ani.frag 와 같다)
    color.rgb = mix(color.rgb, vec3(dot(color.rgb, vec3(0.299, 0.587, 0.114))) * pass_dye.rgb, pass_dye.a);

    vec3 n = dot(pass_normals, pass_normals) > 1e-8 ? normalize(pass_normals) : vec3(0.0, 0.0, 1.0);

    gAlbedo = vec4(color.rgb, 1.0);
    gNormal = GBufPackNormal(n, GM_OPAQUE, 0.0);
    gDepth  = GBufEncodeDepth(pass_viewZ);
}
