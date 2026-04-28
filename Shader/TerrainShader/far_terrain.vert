#version 450 core
layout(location = 0) in vec3 position;
layout(location = 1) in vec2 texCoord;

layout(std140, binding = 0) uniform CameraBlock {
    mat4 view; mat4 proj; mat4 vp; vec4 cameraPos;
} camera;

uniform sampler2D uHeightMap;
uniform mat4 model;
uniform float baseHeight;
uniform float maxHeight;
uniform vec3 cameraPivot;

out vec2 vUv;
out vec4 fragPos;
out float viewDepth;
out vec3 viewPosOut;
out float vHRatio;

void main()
{
    float hRatio = texture(uHeightMap, texCoord).r;
    vec4 p = vec4(position, 1.0);
    float dist = length(cameraPivot - p.xyz);

    if (dist > 5000) {
        p.z = baseHeight + hRatio * (maxHeight - baseHeight) * (dist * 0.0001f);
    }
    else {
        p.z = baseHeight + hRatio * (maxHeight - baseHeight) * (dist * 0.0001f);
    }


    fragPos    = model * p;
    vec4 viewPos = camera.view * fragPos;
    viewDepth  = viewPos.z;
    viewPosOut = viewPos.xyz;
    vUv        = texCoord;
    vHRatio    = hRatio;

    gl_Position = camera.vp * fragPos;
}