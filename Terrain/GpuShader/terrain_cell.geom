#version 430 core

layout(triangles) in;
layout(triangle_strip, max_vertices = 36) out;

layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
    vec4 cameraPos;
} camera;

in TES_OUT {
    vec3       cellMin;
    vec3       cellMax;
    flat float debugValue;
    flat int   cellId;
} geom_in[];

out GEOM_OUT {
    flat float debugValue;
    flat int   cellId;
} geom_out;

void EmitWorldVertex(vec3 p, float dbg, int id)
{
    gl_Position         = camera.vp * vec4(p, 1.0);
    geom_out.debugValue = dbg;
    geom_out.cellId     = id;
    EmitVertex();
}

void EmitFace(vec3 v0, vec3 v1, vec3 v2, vec3 v3, float dbg, int id)
{
    EmitWorldVertex(v0, dbg, id);
    EmitWorldVertex(v1, dbg, id);
    EmitWorldVertex(v2, dbg, id);
    EndPrimitive();

    EmitWorldVertex(v2, dbg, id);
    EmitWorldVertex(v1, dbg, id);
    EmitWorldVertex(v3, dbg, id);
    EndPrimitive();
}

void main()
{
    vec3  mn  = geom_in[0].cellMin;
    vec3  mx  = geom_in[0].cellMax;
    float dbg = geom_in[0].debugValue;
    int   id  = geom_in[0].cellId;

    vec3 v0 = vec3(mn.x, mn.y, mn.z);
    vec3 v1 = vec3(mx.x, mn.y, mn.z);
    vec3 v2 = vec3(mx.x, mx.y, mn.z);
    vec3 v3 = vec3(mn.x, mx.y, mn.z);
    vec3 v4 = vec3(mn.x, mn.y, mx.z);
    vec3 v5 = vec3(mx.x, mn.y, mx.z);
    vec3 v6 = vec3(mx.x, mx.y, mx.z);
    vec3 v7 = vec3(mn.x, mx.y, mx.z);

    EmitFace(v0, v1, v3, v2, dbg, id); // 하면  (-Z)
    EmitFace(v4, v7, v5, v6, dbg, id); // 상면  (+Z)
    EmitFace(v0, v4, v1, v5, dbg, id); // 앞면  (-Y)
    EmitFace(v3, v2, v7, v6, dbg, id); // 뒷면  (+Y)
    EmitFace(v0, v3, v4, v7, dbg, id); // 왼면  (-X)
    EmitFace(v1, v5, v2, v6, dbg, id); // 오른면(+X)
}
