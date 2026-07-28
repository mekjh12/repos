#version 450 core

layout(triangles) in;
layout(triangle_strip, max_vertices = 3) out;

// CameraBlock UBO — vert와 동일하게 선언
layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    vec4 cameraPos;
} camera;

in vec2  vUv_gs[];
in vec4  fragPos_gs[];
in float viewDepth_gs[];

out vec2  vUv;
out vec4  fragPos;
out float viewDepth;

uniform usampler2D gFeatureMap;

const uint FEATURE_RIVER = 1u;


void main()
{
    float z0 = fragPos_gs[0].z;
    float z1 = fragPos_gs[1].z;
    float z2 = fragPos_gs[2].z;

    // 각 버텍스가 강 픽셀인지 확인
    bool r0 = (texture(gFeatureMap, vUv_gs[0]).r & FEATURE_RIVER) != 0u;
    bool r1 = (texture(gFeatureMap, vUv_gs[1]).r & FEATURE_RIVER) != 0u;
    bool r2 = (texture(gFeatureMap, vUv_gs[2]).r & FEATURE_RIVER) != 0u;

    // 삼각형 안에 강 픽셀과 비강 픽셀이 섞여 있으면 경계 삼각형
    bool isBoundary = (r0 != r1) || (r1 != r2);

    float z[3];
    if (isBoundary)
    {
        // 강이 아닌 버텍스의 높이를 강 버텍스 평균으로 낮춤
        float riverZ = 0.0;
        int   riverCount = 0;
        if (r0) { riverZ += z0; riverCount++; }
        if (r1) { riverZ += z1; riverCount++; }
        if (r2) { riverZ += z2; riverCount++; }
        riverZ /= max(riverCount, 1);

        z[0] = r0 ? z0 : riverZ;
        z[1] = r1 ? z1 : riverZ;
        z[2] = r2 ? z2 : riverZ;
    }
    else
    {
        z[0] = z0;
        z[1] = z1;
        z[2] = z2;
    }

    for (int i = 0; i < 3; i++)
    {
        vec4 wPos = fragPos_gs[i];
        wPos.z    = z[i];

        gl_Position = camera.vp * wPos;
        vUv         = vUv_gs[i];
        fragPos     = wPos;
        viewDepth   = viewDepth_gs[i];

        EmitVertex();
    }
    EndPrimitive();
}