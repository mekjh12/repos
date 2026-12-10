#version 430 core

// UiText2 TileGridRenderer 전용 풀스크린-쿼드가 아닌, 임의 Rect 쿼드.
// position 은 이미 NDC 로 계산되어 들어온다.
// texCoord 는 격자 영역 내 0~1. v = 0 이 격자의 아래쪽 행(row 0).

layout(location = 0) in vec2 position;
layout(location = 1) in vec2 texCoord;

out vec2 vTexCoord;

void main()
{
    vTexCoord   = texCoord;
    gl_Position = vec4(position, 0.0, 1.0);
}
