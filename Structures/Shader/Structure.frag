#version 430 core

// =====================================================================
//  Structure.frag — 구조물 (불투명) → G버퍼
//  버텍스 셰이더는 Structure.vert (미리보기) 또는 StructureInstanced.vert (놓인 조각)
//  조명은 디퍼드 셰이더가 한다. 여기서는 표면 정보만 쓴다 (레이아웃은 inc_gbuffer.glsl)
//
//  재질 번호가 0 이상 : 텍스처 배열의 색(꼭짓점 색을 곱한다)과 법선
//  재질 번호가 음수   : 꼭짓점 색과 면의 법선 (화면 미분)
//  바위 (LAYER_ROCK)  : 세 방향에서 그림을 입히고, 윗면에 이끼를 얹는다 (inc_structure_rock.glsl)
//  가까운 면          : 높이로 텍스처 좌표를 밀어 틈이 파여 보이게 한다 (시차)
// =====================================================================

#include "./../../Shader/DeferredShader/inc_gbuffer.glsl"
#include "inc_structure.glsl"
#include "inc_structure_rock.glsl"

in vec3 vWorldPos;
in vec3 vColor;
in vec3 vNormal;
in vec3 vTangent;
in vec2 vTexCoord;
in vec3 vToEye;                             // 표면에서 눈까지 (m)
in float vViewZ;
flat in float vLayer;
flat in vec4 vTint;                         // 섞을 색, a = 섞는 비율 (미리보기, 지울 조각)

layout(binding = 0) uniform sampler2DArray uColorMaps;      // 텍스처 유닛 0: 색 (RGB) + 높이 (A, 1 = 가장 나온 곳)
layout(binding = 1) uniform sampler2DArray uNormalMaps;     // 텍스처 유닛 1: 법선 (R = 오른쪽, G = 위쪽, B = 바깥쪽) + 요철의 깊이 (A, mm)

uniform float uParallax = 2.0;              // 시차의 세기 (재질의 깊이에 곱한다). 0 이면 끈다

layout(location = 0) out vec4  gAlbedo;
layout(location = 1) out vec4  gNormal;
layout(location = 2) out float gDepth;

// ── 시차 ─────────────────────────────────────────────────────────
//  높이 1 이 메시의 면이고, 거기에서 안쪽으로 relief 미터까지 파여 있다고 본다
//  눈에서 온 선을 안쪽으로 조금씩 따라가다가 표면과 처음 만나는 곳의 텍스처 좌표를 쓴다
//    - 메시의 윤곽과 깊이는 바뀌지 않는다. 충돌과 발의 높이도 그대로이다
//    - 멀어지면 깊이를 줄여 없앤다. 그 밖에서는 셈을 하지 않는다

const float PARALLAX_MM         = 0.255;    // 법선 배열의 A 가 1 일 때의 깊이 (m)
const float PARALLAX_FAR_SCALE  = 750.0;    // 시차가 사라지는 거리 / 재질의 깊이. 깊은 재질일수록 멀리까지 보인다
const float PARALLAX_FAR_MIN    = 8.0;      // 사라지는 거리의 최소 (m)
const float PARALLAX_FAR_MAX    = 30.0;     // 사라지는 거리의 최대 (m)
const float PARALLAX_MIN_FACING = 0.25;     // 비스듬히 볼 때 미는 거리가 끝없이 커지지 않게 하는 아래 한계
const float PARALLAX_STEP       = 1.5;      // 한 번에 나아가는 텍셀 수. 크게 하면 빨라지고 돌의 가장자리가 거칠어진다
const float PARALLAX_MIN_STEPS  = 4.0;      // 나누는 수의 최소
const float PARALLAX_MAX_STEPS  = 32.0;     // 나누는 수의 최대
const float PARALLAX_CAVITY     = 0.45;     // 좁게 파인 곳을 어둡게 하는 정도 (0 = 어둡게 하지 않는다)
const float PARALLAX_CAVITY_LOD = 4.5;      // 둘레의 높이를 읽는 밉 레벨. 4.5 = 약 5 cm

// 거리에 따라 줄이는 비율 (1 = 온전히, 0 = 시차 없음). depth = 재질의 깊이 (m)
float GetParallaxFade(float depth, float eyeDistance)
{
    float far = clamp(depth * PARALLAX_FAR_SCALE, PARALLAX_FAR_MIN, PARALLAX_FAR_MAX);
    return 1.0 - smoothstep(far * 0.6, far, eyeDistance);
}

// coord  = xy 텍스처 좌표, z 재질 번호
// view   = 표면에서 눈으로 가는 방향 (x = 접선, y = 위쪽, z = 바깥쪽, 길이 1)
// relief = 깊이 (m), lod = 읽을 밉 레벨
// 돌려주는 값 : xy = 텍스처 좌표에 더할 값, z = 만난 곳의 깊이 (0 = 면, 1 = 가장 깊은 곳)
vec3 GetParallaxOffset(vec3 coord, vec3 view, float relief, float lod)
{
    // 가장 깊은 곳까지 들어갈 때 미는 거리. 텍스처의 세로는 아래쪽이 + 이다
    vec2 reach = vec2(-view.x, view.y) / max(view.z, PARALLAX_MIN_FACING) * (relief / STRUCTURE_TEXTURE_SIZE);
    float texels = length(reach) * float(textureSize(uColorMaps, 0).x) * exp2(-lod);
    float steps = clamp(ceil(texels / PARALLAX_STEP), PARALLAX_MIN_STEPS, PARALLAX_MAX_STEPS);
    float stepSize = 1.0 / steps;

    // 선의 깊이가 표면의 깊이보다 깊어질 때까지 들어간다
    float ray = 0.0;
    float gap = 1.0 - textureLod(uColorMaps, coord, lod).a;       // 표면의 깊이 - 선의 깊이
    float lastGap = gap;
    for (int i = 0; i < int(steps) && gap > 0.0; i++)
    {
        lastGap = gap;
        ray += stepSize;
        gap = 1.0 - textureLod(uColorMaps, vec3(coord.xy + reach * ray, coord.z), lod).a - ray;
    }

    // 마지막 두 곳 사이에서 만나는 자리
    if (gap < 0.0 && ray > 0.0) ray -= stepSize * gap / (gap - lastGap);
    return vec3(reach * ray, ray);
}

// 바로 둘레보다 깊은 곳을 어둡게 하는 값. 이음줄이 돌에 가려도 줄이 끊겨 보이지 않는다
// > 둘레의 높이는 거친 밉에서 읽는다. 재질 전체의 평균과 견주면 넓게 우묵한 벽과 창호지까지 어두워진다
float GetCavityShade(vec3 coord, float depth)
{
    float around = 1.0 - textureLod(uColorMaps, coord, PARALLAX_CAVITY_LOD).a;
    return 1.0 - PARALLAX_CAVITY * clamp((depth - around) * 2.0, 0.0, 1.0);
}

void main()
{
    // 화면 미분으로 구한 면의 법선. 늘 카메라를 향한다
    vec3 N = cross(dFdx(vWorldPos), dFdy(vWorldPos));
    float len = length(N);
    N = len > 0.0000001 ? N / len : vec3(0.0, 0.0, 1.0);

    // 밉 레벨을 바르게 고르도록 분기 밖에서 읽는다
    vec3 coord = vec3(vTexCoord, max(vLayer, 0.0));
    vec3 texColor = texture(uColorMaps, coord).rgb;
    vec4 texNormal = texture(uNormalMaps, coord);
    vec2 dx = dFdx(vTexCoord), dy = dFdy(vTexCoord);
    float lod = textureQueryLod(uColorMaps, vTexCoord).x;

    vec3 baseColor = vColor;
    if (vLayer == LAYER_ROCK)
    {
        N = GetRockSurface(uColorMaps, uNormalMaps, vWorldPos, normalize(vNormal), baseColor);
    }
    else if (vLayer >= 0.0)
    {
        vec3 face = normalize(vNormal);
        vec3 right = normalize(vTangent);
        vec3 up = cross(face, right);
        float side = dot(face, N) < 0.0 ? -1.0 : 1.0;       // 뒷면을 보고 있으면 뒤집는다

        float eyeDistance = length(vToEye);
        float depth = texNormal.a * PARALLAX_MM;
        float fade = GetParallaxFade(depth, eyeDistance);
        float relief = depth * fade * uParallax;
        if (relief > 0.0005 && side > 0.0)
        {
            vec3 view = vec3(dot(vToEye, right), dot(vToEye, up), dot(vToEye, face)) / eyeDistance;
            vec3 hit = GetParallaxOffset(coord, view, relief, lod);
            coord.xy += hit.xy;
            texColor = textureGrad(uColorMaps, coord, dx, dy).rgb;      // 밀기 전의 미분을 쓴다. 돌의 가장자리에서 밉이 튀지 않는다
            texColor *= mix(1.0, GetCavityShade(coord, hit.z), fade);
            texNormal = textureGrad(uNormalMaps, coord, dx, dy);
        }

        vec3 bump = texNormal.xyz * 2.0 - 1.0;
        N = normalize(right * bump.x + up * bump.y + face * bump.z) * side;
        baseColor *= texColor;
    }
    baseColor = mix(baseColor, vTint.rgb, vTint.a);

    gAlbedo = vec4(baseColor, 1.0);
    gNormal = GBufPackNormal(N, GM_OPAQUE, 0.0);
    gDepth  = GBufEncodeDepth(vViewZ);
}