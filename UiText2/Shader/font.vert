#version 420

in vec2 in_position;      // em 단위 글리프 좌표 (줄 높이 = 1, Y 아래쪽 +)
in vec2 textureCoords;

out vec2 pass_textureCoords;

uniform vec2 translation = vec2(0.0, 0.0);   // 텍스트 원점. 0~1 화면 좌표 (Y top-down)
uniform vec2 scale = vec2(0.03, 0.03);       // em 1개의 화면 크기 (0~1 비율, X 는 화면 비율 보정됨)

void main(void)
{
	vec2 p = translation + in_position * scale;               // 0~1 화면 좌표
	gl_Position = vec4(p.x * 2.0 - 1.0, 1.0 - p.y * 2.0, 0.0, 1.0);
	pass_textureCoords = textureCoords;
}