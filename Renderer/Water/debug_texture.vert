#version 450 core

// VAO 없이 gl_VertexID 만으로 풀스크린 쿼드 생성
// DrawArrays(Triangles, 0, 6) 으로 호출
out vec2 vUV;

void main()
{
    // 삼각형 2개(6 버텍스)로 쿼드
    const vec2 pos[6] = vec2[](
        vec2(-1, -1), vec2( 1, -1), vec2( 1,  1),
        vec2(-1, -1), vec2( 1,  1), vec2(-1,  1)
    );
    const vec2 uv[6] = vec2[](
        vec2(0, 0), vec2(1, 0), vec2(1, 1),
        vec2(0, 0), vec2(1, 1), vec2(0, 1)
    );

    vUV         = uv[gl_VertexID];
    gl_Position = vec4(pos[gl_VertexID], 0.0, 1.0);
}