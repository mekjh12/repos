#version 430
layout(triangles) in;
layout(line_strip, max_vertices = 2) out;

// 카메라 UBO
layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
    vec4 cameraPos;
} camera;

in vec4 fragPos[];   // far_terrain.vert에서 출력해야 함

out vec3 lineColor;

uniform float normalLength = 100.0;  // 원거리라 길게

void main()
{
    vec3 v0 = fragPos[0].xyz;
    vec3 v1 = fragPos[1].xyz;
    vec3 v2 = fragPos[2].xyz;
    vec3 normal = normalize(cross(v1 - v0, v2 - v0));

    vec3 colors[3] = vec3[3](
        vec3(1,0,0), vec3(0,1,0), vec3(0,0,1)
    );

    for (int i = 0; i < 1; i++)
    {
        gl_Position = camera.vp * fragPos[i];
        lineColor = colors[i];
        EmitVertex();

        gl_Position = camera.vp * vec4(fragPos[i].xyz + normal * normalLength, 1.0);
        lineColor = colors[i];
        EmitVertex();

        EndPrimitive();
    }
}