//-----------------------------------------------------------------------------
// shadow_debug.frag - 캐스케이드 섀도맵 디버그 보기
//-----------------------------------------------------------------------------
// uSingleLayer < 0  : 화면을 2x2 로 나눠 레이어 0~3 을 보인다
//                     (왼쪽 위 0, 오른쪽 위 1, 왼쪽 아래 2, 오른쪽 아래 3)
// uSingleLayer >= 0 : 그 레이어를 전체 화면으로 보인다
// 풀스크린 쿼드는 dummy.vert + post.gs.glsl 이 만든다 (TexCoord (0,0) = 왼쪽 아래).
//-----------------------------------------------------------------------------
#version 430 core

uniform sampler2DArray gShadowArray;   // 비교 모드를 끈 상태로 읽는다 (C# 쪽에서 처리)
uniform int uLayerCount  = 4;
uniform int uSingleLayer = -1;

in  vec2 TexCoord;
out vec4 fragColor;

const vec3 TINT[4] = vec3[4](vec3(1.0, 0.25, 0.25), vec3(0.25, 1.0, 0.25),
                             vec3(0.30, 0.45, 1.0), vec3(1.0, 1.0, 0.25));

void main()
{
    int  layer;
    vec2 uv;
    bool split = (uSingleLayer < 0);

    if (split)
    {
        vec2  q = TexCoord * 2.0;
        ivec2 c = clamp(ivec2(floor(q)), ivec2(0), ivec2(1));
        uv      = q - vec2(c);
        layer   = c.x + (1 - c.y) * 2;
    }
    else
    {
        uv    = TexCoord;
        layer = uSingleLayer;
    }

    // 칸 테두리 (분할 보기에서만)
    if (split)
    {
        vec2 e = min(uv, 1.0 - uv);
        if (min(e.x, e.y) < 0.006)
        {
            fragColor = vec4(layer < uLayerCount ? TINT[layer] : vec3(0.3), 1.0);
            return;
        }
    }

    if (layer >= uLayerCount)
    {
        fragColor = vec4(vec3(0.15), 1.0);
        return;
    }

    float d = texture(gShadowArray, vec3(uv, float(layer))).r;

    // 1.0 = 아무것도 안 그려진 텍셀
    if (d >= 0.99999)
        fragColor = vec4(0.10, 0.13, 0.22, 1.0);
    else
        fragColor = vec4(vec3(d), 1.0);
}