#version 400 core

// =====================================================================
//  hi-z.frag — HiZ 밉 한 레벨 만들기 (앞 레벨에서 가장 먼 깊이)
//
//  굽는 텍셀 p 는 앞 레벨의 텍셀 2p ~ 2p + 1 을 덮는다.
//  앞 레벨의 크기가 홀수이면 마지막 텍셀이 남는 한 줄까지 덮는다.
//  컬링 셰이더가 `px >> lod` 로 읽는 자리와 같아야 한다 (cull_mid_terrain.comp, inc_hiz_cull.glsl).
//  레벨 0 은 깊이 텍스처와 크기가 같으므로 그대로 옮긴다.
// =====================================================================

uniform sampler2D DepthBuffer;      // 앞 레벨. 레벨 0 을 만들 때는 깊이 텍스처
uniform ivec2 LastMipSize;          // 지금 만드는 레벨의 크기

out float depth;

void main(void)
{
	ivec2 source = textureSize(DepthBuffer, 0);
	ivec2 p = ivec2(gl_FragCoord.xy);
	if (source == LastMipSize)
	{
		depth = texelFetch(DepthBuffer, p, 0).x;
		return;
	}

	ivec2 first = p * 2;
	ivec2 last = first + 1;
	if (p.x == LastMipSize.x - 1) last.x = source.x - 1;
	if (p.y == LastMipSize.y - 1) last.y = source.y - 1;

	float farthest = 0.0;
	for (int y = first.y; y <= last.y; y++)
		for (int x = first.x; x <= last.x; x++)
			farthest = max(farthest, texelFetch(DepthBuffer, ivec2(x, y), 0).x);
	depth = farthest;
}