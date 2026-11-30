//-----------------------------------------------------------------------------
// shadow_combine.frag - 섀도맵 합치기 (정적 레이어 + 동적 묶음 레이어 → 캐스케이드 한 장)
//-----------------------------------------------------------------------------
// 결과 깊이 = min(정적 레이어, 묶음 레이어 0 .. N-1).
//   · 작업 레이어는 비교 모드 없이 Nearest 로 읽는다 (texelFetch)
//   · 뷰포트가 섀도맵 해상도와 같으므로 gl_FragCoord 가 곧 텍셀 번호다
//   · 깊이만 쓴다 (gl_FragDepth). 호출 측이 DepthFunc 를 ALWAYS 로 두고 깊이 쓰기를 켠다.
// 풀스크린 쿼드는 dummy.vert + post.gs.glsl 이 만든다.
//-----------------------------------------------------------------------------
#version 430 core

uniform sampler2DArray uWorkArray;   // 작업 깊이 레이어 모음 (텍스처 유닛 0)
uniform int uStaticLayer = 0;        // 정적 레이어 번호
uniform int uGroupFirst  = 0;        // 첫 묶음 레이어 번호 (묶음 레이어는 연속)
uniform int uGroupCount  = 1;        // 묶음 수

in vec2 TexCoord;

void main()
{
    ivec2 p = ivec2(gl_FragCoord.xy);

    float d = texelFetch(uWorkArray, ivec3(p, uStaticLayer), 0).r;
    for (int g = 0; g < uGroupCount; g++)
        d = min(d, texelFetch(uWorkArray, ivec3(p, uGroupFirst + g), 0).r);

    gl_FragDepth = d;
}