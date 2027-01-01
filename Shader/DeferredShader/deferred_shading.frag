#version 430 core

#include "inc_gbuffer.glsl"     // 같은 폴더 (Shader/DeferredShader)
#include "inc_sky_light.glsl"   // LightingBlock, AtmosphereBlock, 하늘빛, 톤맵, 공기 원근
#include "inc_sun_shade.glsl"   // GetSunReach() : 산과 구름의 그림자
#include "./../../Renderer/Atmosphere/inc_cloud_sample.glsl" // SampleCloudMap()

uniform sampler2D gAlbedo;
uniform sampler2D gNormal;      // RGB10A2 : 팔면체 법선 + 모델별 값 + 셰이딩 모델 (inc_gbuffer.glsl)
uniform sampler2D gDepth;       // R32F 선형 깊이 (viewZ / GBUF_DEPTH_SCALE)

// 캐스케이드 섀도맵 (레이어 = 캐스케이드, 하드웨어 비교 샘플러). 값은 ShadowBlock UBO 에서 온다.
uniform sampler2DArrayShadow gCascadeShadowMap;

// 그림자 디버그 : 0 = 끔, 1 = 캐스케이드 색 (꺼져 있으면 자홍), 2 = 그림자 값만, 3 = UBO·위치 점검
uniform int uShadowDebug = 0;

// 구석의 그늘 (Renderer.AmbientShade): 절반 해상도의 (열린 만큼, 깊이 m). 세기 0 = 끔
uniform sampler2D uAoMap;
uniform float uAoStrength = 0.0;

// 점광원과 스폿광 (Light.LocalLightRenderer): 이 픽셀에 들어오는 빛 (선형 HDR). 햇빛과 함께 알베도에 곱한다
uniform sampler2D uLocalLight;
uniform int uHasLocalLight = 0;

const float AO_FADE_START = 60.0;      // 이 거리에서부터 (m) 서서히 없앤다
const float AO_FADE_END   = 80.0;

// 나무를 섀도맵에 메시로 그리는 캐스케이드의 수. 그보다 먼 나무는 판이라 자기 잎의 그늘이 없으므로 G-버퍼 알베도의 A (스스로 가리고 남는 햇빛)를 곱한다
uniform int uFoliageShadowCascades = 2;

// 판으로 그린 나무가 제 그림자에 얼룩지지 않게, 식생은 햇빛 쪽으로 이만큼(m) 안에 있는 것의 그림자를 받지 않는다. 수관의 반지름쯤이다
const float FOLIAGE_SHADOW_SKIP = 4.0;

// 나뭇잎은 이 거리에서부터 (m) 잎마다의 그림자를 수관의 그늘(알베도의 A)로 서서히 바꾼다.
// 잎이 한 픽셀만큼 가늘어지면 그늘진 잎과 볕 든 잎이 번갈아 보여, 움직일 때 잎 둘레가 깜빡인다
const float LEAF_SOFT_START = 20.0;
const float LEAF_SOFT_END   = 70.0;
const float LEAF_LIGHT_MAX  = 0.9;      // 알베도의 A 가 이보다 작은 식생이 나뭇잎이다 (나뭇잎은 0.68 이하, 풀은 1)

in  vec2 TexCoord;
out vec4 fragColor;

// ── UBO ─────────────────────────────────────────────────────
layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
    vec4 cameraPos;
} camera;

// 캐스케이드 섀도맵 값 (Renderer.Shadow.ShadowUbo 와 1:1, 19 × vec4)
// p_rel = 카메라 상대 월드 위치
layout(std140, binding = 4) uniform ShadowBlock {
    vec4 coord0[3];     // 캐스케이드 0 좌표 = dot(xyz, p_rel) + w  (x, y, z)
    vec4 cscale[4];     // 캐스케이드 k 좌표 = coord0 * cscale[k].xyz + coffset[k].xyz
    vec4 coffset[4];
    vec4 cblend[4];     // 블렌드 평면 : u_k = dot(xyz, p_rel) + w  (0 = 시작, 1 = 이전 캐스케이드 끝)
    vec4 ctexel;        // 캐스케이드별 텍셀 크기 (m)
    vec4 czrange;       // 캐스케이드별 깊이 범위 (m)
    vec4 sparams0;      // x 켜짐, y 캐스케이드 수, z 페이드 시작, w 페이드 끝 (뷰 깊이 m)
    vec4 sparams1;      // x 법선 오프셋(텍셀), y 깊이 바이어스(텍셀), z 1/해상도
} shadowU;

// ════════════════════════════════════════════════════════════
//  시선 광선 / 위치 복원
// ════════════════════════════════════════════════════════════

/// 이 픽셀을 지나는 시선 광선 (카메라 → far 평면 위의 점, 정규화하지 않음)
vec3 ViewRayWorld(vec2 uv)
{
    vec4 p = camera.invVp * vec4(uv * 2.0 - 1.0, 1.0, 1.0);
    return p.xyz / p.w - camera.cameraPos.xyz;
}

// 선형 깊이에서 월드 위치를 복원한다. (수식은 개발노트 참고)
vec3 ReconstructWorldPos(vec3 ray, float linearDepth)
{
    vec3  viewRowZ = vec3(camera.view[0][2], camera.view[1][2], camera.view[2][2]);
    float viewZ    = GBufDecodeDepth(linearDepth);
    return camera.cameraPos.xyz + ray * (viewZ / dot(ray, viewRowZ));
}

/// 카메라 상대 위치 (월드 위치 - 카메라 위치). 그림자는 이 값으로 계산한다 (정밀도).
vec3 ReconstructRelativePos(vec3 ray, float linearDepth)
{
    vec3  viewRowZ = vec3(camera.view[0][2], camera.view[1][2], camera.view[2][2]);
    float viewZ    = GBufDecodeDepth(linearDepth);
    return ray * (viewZ / dot(ray, viewRowZ));
}

// ════════════════════════════════════════════════════════════
//  캐스케이드 섀도맵
// ════════════════════════════════════════════════════════════

/// 캐스케이드 0 의 섀도맵 좌표
vec3 ShadowCoord0(vec3 p)
{
    return vec3(dot(shadowU.coord0[0].xyz, p) + shadowU.coord0[0].w,
                dot(shadowU.coord0[1].xyz, p) + shadowU.coord0[1].w,
                dot(shadowU.coord0[2].xyz, p) + shadowU.coord0[2].w);
}

/// 캐스케이드 k 에서 그림자(1 = 빛, 0 = 그림자)를 샘플한다. 4탭 PCF (탭마다 하드웨어 2×2).
float SampleCascade(int k, vec3 p, vec3 n)
{
    float T = shadowU.ctexel[k];

    // 법선 오프셋 : 표면을 법선 쪽으로 살짝 밀어 셀프 섀도를 줄인다
    vec3 q = p + n * (T * shadowU.sparams1.x);

    vec3 c = ShadowCoord0(q) * shadowU.cscale[k].xyz + shadowU.coffset[k].xyz;

    // 깊이 바이어스 : 빛 쪽으로 당긴다 (텍셀 × 텍셀크기 m → 정규화 깊이)
    c.z -= T * shadowU.sparams1.y / shadowU.czrange[k];

    float o = 0.5 * shadowU.sparams1.z;
    float layer = float(k);
    float s = texture(gCascadeShadowMap, vec4(c.xy + vec2(-o, -o), layer, c.z))
            + texture(gCascadeShadowMap, vec4(c.xy + vec2( o, -o), layer, c.z))
            + texture(gCascadeShadowMap, vec4(c.xy + vec2(-o,  o), layer, c.z))
            + texture(gCascadeShadowMap, vec4(c.xy + vec2( o,  o), layer, c.z));
    return s * 0.25;
}

/// 그림자 값 (1 = 빛, 0 = 그림자). cascade 는 고른 캐스케이드 번호.
///   p     : 카메라 상대 위치
///   n     : 법선 오프셋에 쓸 방향 (표면 법선)
///   viewZ : 뷰 깊이 (m)
float ComputeShadow(vec3 p, vec3 n, float viewZ, out int cascade)
{
    cascade = 0;
    if (shadowU.sparams0.x < 0.5 || viewZ >= shadowU.sparams0.w)
        return 1.0;

    int count = int(shadowU.sparams0.y + 0.5);

    // 앞면 평면을 넘은 가장 먼 캐스케이드를 고른다 (평면은 거리 순으로 놓여 있다)
    int k = 0;
    for (int i = 1; i < 4; ++i)
    {
        if (i < count && dot(shadowU.cblend[i].xyz, p) + shadowU.cblend[i].w > 0.0)
            k = i;
    }
    cascade = k;

    float s = SampleCascade(k, p, n);

    // 겹침 구간 : 이전 캐스케이드 → 이 캐스케이드로 부드럽게 넘어간다
    if (k > 0)
    {
        float u = clamp(dot(shadowU.cblend[k].xyz, p) + shadowU.cblend[k].w, 0.0, 1.0);
        if (u < 1.0)
            s = mix(SampleCascade(k - 1, p, n), s, u);
    }

    // 마지막 캐스케이드 끝에서 그림자를 서서히 지운다
    float fade = clamp((shadowU.sparams0.w - viewZ) / (shadowU.sparams0.w - shadowU.sparams0.z), 0.0, 1.0);
    return mix(1.0, s, fade);
}

/// 나무가 섀도맵에 판으로만 있는 거리인가 (0 = 메시, 1 = 판). 섀도맵이 다음 캐스케이드로 넘어가는 구간에서 함께 넘어간다.
///   p : 카메라 상대 위치
float GetFoliageShadowLoss(vec3 p)
{
    int k = uFoliageShadowCascades;
    if (shadowU.sparams0.x < 0.5 || k < 1 || k >= int(shadowU.sparams0.y + 0.5)) return 0.0;
    return clamp(dot(shadowU.cblend[k].xyz, p) + shadowU.cblend[k].w, 0.0, 1.0);
}

/// 나뭇잎이 잎마다의 그림자 대신 수관의 그늘을 쓰는 비율 (0 = 잎마다, 1 = 수관).
///   loss : GetFoliageShadowLoss 의 값
float GetLeafSoftness(float loss, float viewZ)
{
    return shadowU.sparams0.x < 0.5 ? 0.0 : max(loss, smoothstep(LEAF_SOFT_START, LEAF_SOFT_END, viewZ));
}

// ════════════════════════════════════════════════════════════
//  구석의 그늘
// ════════════════════════════════════════════════════════════

/// 이 픽셀의 하늘빛에 곱할 값. 절반 해상도의 이웃 넷을 깊이가 비슷한 것일수록 많이 섞는다
float GetAmbientOpen(float viewZ)
{
    if (uAoStrength <= 0.0 || viewZ >= AO_FADE_END) return 1.0;

    ivec2 pixel = ivec2(gl_FragCoord.xy);
    ivec2 base  = pixel / 2;
    vec2  part  = vec2(pixel - base * 2) * 0.5;

    // 이웃 넷을 한 번에 읽는다. 차례는 왼쪽 위, 오른쪽 위, 오른쪽 아래, 왼쪽 아래이다
    vec2 middle = vec2(base + 1) / vec2(textureSize(uAoMap, 0));
    vec4 values = textureGather(uAoMap, middle, 0);
    vec4 depths = textureGather(uAoMap, middle, 1);
    vec4 near   = vec4(1.0 - part.x, part.x, part.x, 1.0 - part.x) * vec4(part.y, part.y, 1.0 - part.y, 1.0 - part.y);
    vec4 weight = (near + 0.001) / (0.005 + abs(depths - viewZ) / viewZ);
    float value = clamp(dot(values, weight) / dot(weight, vec4(1.0)), 0.0, 1.0);

    return mix(pow(value, uAoStrength), 1.0, smoothstep(AO_FADE_START, AO_FADE_END, viewZ));
}

// ════════════════════════════════════════════════════════════
//  하늘과 구름
// ════════════════════════════════════════════════════════════

/// <summary>
/// LUT에서 하늘 색을 읽고 구름을 덮은 뒤 톤맵 적용
/// </summary>
vec3 SampleSkyLut(vec3 rayDir)
{
    vec3 color = SkyToneMap(GetSkyLight(rayDir));

    // 하늘과 구름을 따로 톤맵한 뒤 섞는다. HDR 로 섞으면 태양 둘레의 얇은 구름이 하얗게 날아간다
    vec4 cloud = SampleCloudMap(rayDir);
    if (cloud.a > 0.001)
        color = mix(color, SkyToneMap(cloud.rgb / cloud.a), cloud.a);

    return color;
}

// ════════════════════════════════════════════════════════════
void main()
{
    vec4  albedo = texture(gAlbedo, TexCoord);
    float depth  = texture(gDepth,  TexCoord).r;

    // 카메라 → far 평면. 정규화하지 않는다 (깊이로 위치를 복원할 때 쓴다)
    vec3  viewRay = ViewRayWorld(TexCoord);

    // ── 하늘 픽셀 ────────────────────────────────────────────
    if (depth > 0.9999)
    {
        // 지평선 아래도 LUT 가 ClampToEdge 라서 지평선 색으로 자연스럽게 이어진다
        fragColor = vec4(SampleSkyLut(normalize(viewRay)), 1.0);
        return;
    }

    vec3 relPos = ReconstructRelativePos(viewRay, depth);   // 카메라 상대 위치 (m)
    albedo.rgb  = ToLinear(albedo.rgb);                     // a 는 색이 아니라 식생이 스스로 가리고 남는 햇빛이다

    // ── G-버퍼 디코드 : 법선 / 셰이딩 모델 / 모델별 값 ───────
    vec3  normal;
    int   model;
    float param;     // 식생(GM_FOLIAGE) 이면 투과 세기 (0~1)
    GBufUnpackNormal(texture(gNormal, TexCoord), normal, model, param);

    // ── 태양광 (램버트, 식생만 하프 램버트) + 캐스케이드 그림자 ─
    vec3  lightDir = normalize(lighting.lightDirection.xyz);   // 표면 → 태양
    float nDotL    = dot(normal, lightDir);

    bool  isFoliage = (model == GM_FOLIAGE);
    int   cascade   = 0;
    float shadow    = 1.0;

    // 산과 구름에 가리고 남는 햇빛. 멀리 있는 것이 가리므로 표면의 방향과 상관없이 곱한다
    float reach = GetSunReach(camera.cameraPos.xyz + relPos);

    // 태양 반대편 면은 어차피 그림자와 무관하므로 샘플을 생략한다 (식생은 투과광 때문에 항상 계산). 산그늘 속도 그렇다
    if ((isFoliage || nDotL > -0.2) && reach > 0.002)
    {
        // 식생 법선은 믿을 수 없으므로 태양 쪽으로 민다
        float viewZ = GBufDecodeDepth(depth);
        float loss  = isFoliage ? GetFoliageShadowLoss(relPos) : 0.0;
        if (isFoliage && albedo.a < LEAF_LIGHT_MAX)
        {
            // 나뭇잎: 가까우면 잎마다의 그림자, 멀면 다른 것이 드리운 그림자에 수관의 그늘을 곱한 것. 그 사이에서만 두 번 읽는다
            float soft = GetLeafSoftness(loss, viewZ);
            shadow = 0.0;
            if (soft < 1.0) shadow += (1.0 - soft) * ComputeShadow(relPos, lightDir, viewZ, cascade);
            if (soft > 0.0) shadow += soft * albedo.a * ComputeShadow(relPos + lightDir * FOLIAGE_SHADOW_SKIP, lightDir, viewZ, cascade);
        }
        else
        {
            shadow = ComputeShadow(relPos + lightDir * (FOLIAGE_SHADOW_SKIP * loss), isFoliage ? lightDir : normal, viewZ, cascade);
        }
    }

    // 명암 경계 근처부터만 그림자를 적용한다 (식생은 하프 램버트라 태양 반대편에도 빛이 닿으므로 항상 적용)
    float shadowWeight   = isFoliage ? 1.0 : smoothstep(-0.1, 0.2, nDotL);
    float combinedShadow = mix(1.0, shadow, shadowWeight) * reach;

    // 일반 표면은 램버트 (태양 반대편에는 직사광 없음). 식생은 법선을 믿을 수 없어 하프 램버트로 부드럽게.
    float halfLambert = nDotL * 0.5 + 0.5;
    halfLambert       = halfLambert * halfLambert;                // pow(x,2.0) → 곱셈
    float diffuseTerm = isFoliage ? halfLambert : max(nDotL, 0.0);

    // 태양 복사휘도 계수 (ESun×T/π, 지평선 페이드 포함). 알베도 × diffuseTerm 에 곱한다.
    vec3 sunRadiance = lighting.lightColor.rgb * lighting.lightColor.a;

    // 반구 앰비언트: 위를 보는 면은 하늘빛, 아래를 보는 면은 지면 반사광 (월드 Z-up)
    vec3 skyAmbient = lighting.ambientColor.rgb * lighting.ambientColor.a;
    vec3 ambient    = mix(lighting.groundAmbient.rgb, skyAmbient, normal.z * 0.5 + 0.5);

    ambient *= GetAmbientOpen(GBufDecodeDepth(depth));     // 하늘빛만 가린다. 햇빛은 그대로이다

    vec3 light = ambient + combinedShadow * diffuseTerm * sunRadiance;
    if (uHasLocalLight != 0) light += texture(uLocalLight, TexCoord).rgb;

    vec3 result = light * albedo.rgb;

    // ── 그림자 디버그 ────────────────────────────────────────
    if (uShadowDebug == 1)
    {
        const vec3 tint[4] = vec3[4](vec3(1.0, 0.45, 0.45), vec3(0.45, 1.0, 0.45),
                                     vec3(0.45, 0.45, 1.0), vec3(1.0, 1.0, 0.45));
        // 그림자가 꺼져 있으면(UBO 가 비었거나 태양이 낮음) 캐스케이드 0 과 구분되도록 자홍으로 칠한다
        result *= (shadowU.sparams0.x < 0.5) ? vec3(1.0, 0.2, 1.0) : tint[cascade];
    }
    else if (uShadowDebug == 3)
    {
        // R = 그림자 켜짐, G = 카메라 앞 방향 거리 (UBO 기준), B = G-버퍼 뷰 깊이. 둘 다 0 ~ far(m)
        // 정상 : 가까운 곳 빨강 → 먼 곳 흰색 (G 와 B 가 같이 밝아진다)
        vec3  fwd  = shadowU.cblend[1].xyz;
        float farD = max(shadowU.sparams0.w, 1.0);
        float dist = dot(fwd, fwd) > 0.0 ? dot(normalize(fwd), relPos) : 0.0;
        result = vec3(shadowU.sparams0.x,
                      clamp(dist / farD, 0.0, 1.0),
                      clamp(GBufDecodeDepth(depth) / farD, 0.0, 1.0));
    }
    else if (uShadowDebug == 2)
    {
        result = vec3(combinedShadow);
    }

    // ── 식생 투과광 ──────────────────────────────────────────
    // 태양 쪽을 바라볼 때(역광) 얇은 잎이 노랗게 비친다. 태양이 지평선 아래면 꺼진다.
    if (isFoliage && uShadowDebug == 0)
    {
        vec3  rayDir   = normalize(viewRay);
        float backLit  = pow(max(dot(rayDir, lightDir), 0.0), 3.0);
        float sunAbove = smoothstep(-0.05, 0.10, lightDir.z);

        result += albedo.rgb * vec3(1.0, 0.95, 0.5) * sunRadiance
                * combinedShadow * backLit * sunAbove * param * 0.55;
    }

    // ── 톤맵과 감마. 디버그 2·3 은 0~1 값을 그대로 보여 주므로 건너뛴다 ──
    if (uShadowDebug < 2)
        result = ToneMap(result);

    // ── 공기 원근 ────────────────────────────────────────────
    // 멀수록 물체의 빛이 줄고 하늘빛이 더해진다. 하늘과 같은 곡선에서 섞어 가장 먼 산이 하늘과 이어진다
    if (uShadowDebug == 0)
        result = ApplyAir(result, relPos, camera.cameraPos.z);

    fragColor = vec4(result, 1.0);
}