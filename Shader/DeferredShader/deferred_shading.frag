#version 430 core

#include "inc_gbuffer.glsl"     // 같은 폴더 (Shader/DeferredShader)
#include "inc_aerial.glsl"      // GetAirTransmittance()
#include "./../../Renderer/Atmosphere/inc_cloud_map.glsl"    // CloudDirToUv()

uniform sampler2D gAlbedo;
uniform sampler2D gNormal;      // RGB10A2 : 팔면체 법선 + 모델별 값 + 셰이딩 모델 (inc_gbuffer.glsl)
uniform sampler2D gDepth;       // R32F 선형 깊이 (viewZ / GBUF_DEPTH_SCALE)

// 캐스케이드 섀도맵 (레이어 = 캐스케이드, 하드웨어 비교 샘플러). 값은 ShadowBlock UBO 에서 온다.
uniform sampler2DArrayShadow gCascadeShadowMap;

// 그림자 디버그 : 0 = 끔, 1 = 캐스케이드 색 (꺼져 있으면 자홍), 2 = 그림자 값만, 3 = UBO·위치 점검
uniform int uShadowDebug = 0;

// 나무를 섀도맵에 그리는 캐스케이드의 수. 그보다 먼 식생은 섀도맵 대신 G-버퍼 알베도의 A (스스로 가리고 남는 햇빛)를 쓴다
uniform int uFoliageShadowCascades = 2;

// ── 스카이 LUT ───────────────────────────────────────────────
// 128×64 RGBA16F, 산란된 빛의 적분값 (위상함수를 곱하기 전). 디스패치는 SkyLutShader.Dispatch() 가 담당.
uniform sampler2D uSkyLut;

// ── 구름 지도 ────────────────────────────────────────────────
// 위쪽 반구, 선형 HDR (rgb = 알파가 이미 곱해진 구름빛, a = 덮은 정도). 굽기는 CloudMapRenderer 가 담당.
uniform sampler2D uCloudMapPrev;                // 사라지는 장
uniform sampler2D uCloudMapCur;                 // 나타나는 장
uniform float     uCloudBlend      = 0.0;       // 0 = 사라지는 장, 1 = 나타나는 장
uniform vec3      uCloudOffsetPrev = vec3(0.0); // 사라지는 장을 구운 뒤 카메라와 구름이 움직인 거리 (m)
uniform vec3      uCloudOffsetCur  = vec3(0.0); // 나타나는 장을 구운 뒤 카메라와 구름이 움직인 거리 (m)
uniform float     uCloudHeight     = 0.0;       // 카메라에서 구름까지의 높이 (m). 0 = 구름 없음

// ── 공기 원근 ────────────────────────────────────────────────
uniform float uAirSunPeak = 6.0;                // 공기의 색에서 해 둘레의 밝은 봉우리를 여기까지만 쓴다. 그대로 쓰면 산 앞에 해가 비친다
uniform float uAirMaxUp   = 0.15;               // 공기의 색을 읽는 가장 높은 시선 (z 성분, 약 9도). 높은 하늘의 짙은 파랑이 가까운 봉우리에 묻지 않게 한다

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

// Light.LightingUBO 와 1:1 (6 × vec4 = 96 바이트). 복사휘도 값은 모두 하늘 LUT 와 같은 선형 HDR 이다.
layout(std140, binding = 1) uniform LightingBlock {
    vec4 ambientColor;      // rgb = 하늘 앰비언트 색(정규화), a = 크기 (알베도에 곱하면 반사 복사휘도)
    vec4 lightDirection;    // xyz = 표면 → 태양
    vec4 lightColor;        // rgb = 태양빛 색(대기 투과율, 정규화), a = 크기 (ESun×T/π × 지평선 페이드)
    vec4 groundAmbient;     // rgb = 지면 반사 앰비언트 (크기 포함)
    vec4 skyParams;         // x = 노출 (하늘·지면 공통, 자동 조절), yzw = 공기 원근 (inc_aerial.glsl)
    vec4 nightSky;          // rgb = 밤하늘 바닥 복사휘도 (밤에도 완전한 검정이 되지 않게)
} lighting;

layout(std140, binding = 2) uniform AtmosphereBlock {
    vec4  invWavelength;
    vec4  earthCenter;
    float innerRadius;
    float outerRadius;
    float krESun;
    float kmESun;
    float kr4PI;
    float km4PI;
    float scale;
    float scaleDepth;
    float scaleOverScaleDepth;
    float samplesF;
    float g;
    float g2;
    float exposure;
    float _pad;
} atmo;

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

/// 나무가 섀도맵에 없는 거리인가 (0 = 있음, 1 = 없음). 섀도맵이 다음 캐스케이드로 넘어가는 구간에서 함께 넘어간다.
///   p : 카메라 상대 위치
float GetFoliageShadowLoss(vec3 p)
{
    int k = uFoliageShadowCascades;
    if (shadowU.sparams0.x < 0.5 || k < 1 || k >= int(shadowU.sparams0.y + 0.5)) return 0.0;
    return clamp(dot(shadowU.cblend[k].xyz, p) + shadowU.cblend[k].w, 0.0, 1.0);
}

// ════════════════════════════════════════════════════════════
//  스카이 LUT 샘플링
// ════════════════════════════════════════════════════════════

/// <summary>
/// 월드 공간 시선 방향 → LUT UV 변환
///
/// X축: 태양과의 수평 방위각 차이 0~180° (태양을 지나는 수직면 기준 좌우 대칭)
/// Y축: 월드 고도각 sqrt 워프 (지평선 중심에 텍셀 밀집)
///       Y=0.5 → 지평선, Y=1.0 → 천정, Y=0.0 → 지평선 아래
///
/// ※ SkyLut.comp 의 UvToRayDir() 와 정확히 역변환이어야 한다. 한쪽을 고치면 반드시 같이 고친다.
/// </summary>
vec2 SkyDirToUv(vec3 rayDir, vec3 sunDir)
{
    // ── 태양의 수평 방향 (SkyLut.comp 와 같은 규칙) ───────
    vec2 sunH  = dot(sunDir.xy, sunDir.xy) > 1e-8 ? normalize(sunDir.xy) : vec2(1.0, 0.0);
    vec2 perpH = vec2(-sunH.y, sunH.x);

    // ── 방위각 (0~π → 0~1) ────────────────────────────────
    // 시선의 수평 성분이 태양 수평 방향과 이루는 각. abs 로 좌우 대칭을 쓴다.
    // 시선이 거의 수직이면 방위각이 의미 없으므로 0 으로 둔다 (atan(0,0) 은 미정의).
    float hx = dot(rayDir.xy, sunH);
    float hy = dot(rayDir.xy, perpH);
    float azimuth = (hx * hx + hy * hy) > 1e-12 ? abs(atan(hy, hx)) : 0.0;   // 0 ~ π
    float uvX     = azimuth / 3.14159265;                                    // 0 ~ 1

    // ── 고도각 sqrt 워프 (−π/2 ~ π/2 → 0 ~ 1) ────────────
    float elevation = asin(clamp(rayDir.z, -1.0, 1.0));    // -π/2 ~ π/2
    float eNorm     = elevation / (3.14159265 * 0.5);       // -1 ~ 1
    float t         = sign(eNorm) * sqrt(abs(eNorm));        // sqrt 워프
    float uvY       = t * 0.5 + 0.5;                        // 0 ~ 1

    return vec2(uvX, uvY);
}

/// <summary>
/// 선형 HDR → 화면 값. 하늘과 지면이 같은 노출·같은 곡선을 쓴다.
/// 노출은 LightingBlock 에서 오며 태양 고도에 따라 자동으로 바뀐다 (AtmosphereBlock.exposure 는 기준값일 뿐 여기서는 쓰지 않는다).
/// </summary>
vec3 ToneMap(vec3 hdr)
{
    return 1.0 - exp(-lighting.skyParams.x * hdr);
}

/// <summary>
/// LUT 의 적분값에 산란 계수와 위상함수를 곱해 하늘의 복사휘도(선형 HDR)를 구한다.
/// 해는 미 위상함수의 뾰족한 봉우리다. 픽셀마다 계산하므로 LUT 해상도와 상관없이 둥글다.
/// sunPeak 는 그 봉우리의 상한이다.
/// </summary>
vec3 SkyRadiance(vec3 inscatter, vec3 rayDir, vec3 sunDir, float sunPeak)
{
    float fCos  = dot(-sunDir, rayDir);
    float fCos2 = fCos * fCos;

    float rayleighPhase = 0.75 * (1.0 + fCos2);

    float denom    = max(0.001, 1.0 + atmo.g2 - 2.0 * atmo.g * fCos);
    float miePhase = 1.5 * ((1.0 - atmo.g2) / (2.0 + atmo.g2))
                         * (1.0 + fCos2) / (denom * sqrt(denom));   // pow(denom,1.5) → denom*sqrt(denom)

    return inscatter * (atmo.invWavelength.xyz * (atmo.krESun * rayleighPhase) + atmo.kmESun * min(miePhase, sunPeak));
}

/// <summary>
/// 그 방향의 하늘빛 (선형 HDR). 구름은 넣지 않는다. 하늘 픽셀과 공기 원근이 함께 쓴다.
/// </summary>
vec3 GetSkyLight(vec3 rayDir, float sunPeak)
{
    vec3 sunDir = normalize(lighting.lightDirection.xyz);

    // ClampToEdge 로 지평선 아래는 자동으로 지평선 색에 고정
    vec3 hdr = SkyRadiance(texture(uSkyLut, SkyDirToUv(rayDir, sunDir)).rgb, rayDir, sunDir, sunPeak);

    // 밤하늘 바닥색: 제곱합으로 섞어서 낮에는 영향이 없고 LUT 가 0 으로 꺼지는 밤에만 남는다. 지평선 쪽이 살짝 밝다.
    float horizon = 1.0 - clamp(abs(rayDir.z), 0.0, 1.0);
    vec3  night   = lighting.nightSky.rgb * (1.0 + 1.5 * horizon * horizon);
    return sqrt(hdr * hdr + night * night);
}

/// <summary>
/// 공기의 색 (선형 HDR). 같은 방향의 지평선 하늘빛이라 가장 먼 산이 하늘과 이어진다.
/// 시선이 지평선 아래면 지평선에서 읽는다.
/// </summary>
vec3 GetAirLight(vec3 rayDir)
{
    return GetSkyLight(normalize(vec3(rayDir.xy, clamp(rayDir.z, 0.0, uAirMaxUp))), uAirSunPeak);
}

/// <summary>
/// 구름 지도 샘플링. 구운 뒤에 움직인 만큼 읽는 자리를 옮긴다.
/// </summary>
vec4 SampleCloudMap(vec3 rayDir)
{
    if (uCloudHeight <= 0.0 || rayDir.z <= 0.0) return vec4(0.0);

    // 시선이 구름 높이에 닿는 거리 (지구 곡률 포함. 지평선 쪽에서 한없이 멀어지지 않게)
    const float EARTH_RADIUS = 6356000.0;
    float b = EARTH_RADIUS * rayDir.z;
    float c = uCloudHeight * (2.0 * EARTH_RADIUS + uCloudHeight);
    vec3  p = rayDir * (c / (b + sqrt(b * b + c)));

    return mix(textureLod(uCloudMapPrev, CloudDirToUv(p + uCloudOffsetPrev), 0.0),
               textureLod(uCloudMapCur,  CloudDirToUv(p + uCloudOffsetCur),  0.0), uCloudBlend);
}

/// <summary>
/// LUT에서 하늘 색을 읽고 구름을 덮은 뒤 톤맵 적용
/// </summary>
vec3 SampleSkyLut(vec3 rayDir)
{
    vec3 color = ToneMap(GetSkyLight(rayDir, 1e9));

    // 하늘과 구름을 따로 톤맵한 뒤 섞는다. HDR 로 섞으면 태양 둘레의 얇은 구름이 하얗게 날아간다
    vec4 cloud = SampleCloudMap(rayDir);
    if (cloud.a > 0.001)
        color = mix(color, ToneMap(cloud.rgb / cloud.a), cloud.a);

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

    // 태양 반대편 면은 어차피 그림자와 무관하므로 샘플을 생략한다 (식생은 투과광 때문에 항상 계산)
    if (isFoliage || nDotL > -0.2)
    {
        // 식생 법선은 믿을 수 없으므로 태양 쪽으로 민다
        shadow = ComputeShadow(relPos, isFoliage ? lightDir : normal, GBufDecodeDepth(depth), cascade);

        // 먼 나무는 섀도맵에 없으므로 자기 잎에 가려지는 만큼을 따로 곱한다
        if (isFoliage)
            shadow *= mix(1.0, albedo.a, GetFoliageShadowLoss(relPos));
    }

    // 명암 경계 근처부터만 그림자를 적용한다 (식생은 하프 램버트라 태양 반대편에도 빛이 닿으므로 항상 적용)
    float shadowWeight   = isFoliage ? 1.0 : smoothstep(-0.1, 0.2, nDotL);
    float combinedShadow = mix(1.0, shadow, shadowWeight);

    // 일반 표면은 램버트 (태양 반대편에는 직사광 없음). 식생은 법선을 믿을 수 없어 하프 램버트로 부드럽게.
    float halfLambert = nDotL * 0.5 + 0.5;
    halfLambert       = halfLambert * halfLambert;                // pow(x,2.0) → 곱셈
    float diffuseTerm = isFoliage ? halfLambert : max(nDotL, 0.0);

    // 태양 복사휘도 계수 (ESun×T/π, 지평선 페이드 포함). 알베도 × diffuseTerm 에 곱한다.
    vec3 sunRadiance = lighting.lightColor.rgb * lighting.lightColor.a;

    // 반구 앰비언트: 위를 보는 면은 하늘빛, 아래를 보는 면은 지면 반사광 (월드 Z-up)
    vec3 skyAmbient = lighting.ambientColor.rgb * lighting.ambientColor.a;
    vec3 ambient    = mix(lighting.groundAmbient.rgb, skyAmbient, normal.z * 0.5 + 0.5);

    vec3 light = ambient + combinedShadow * diffuseTerm * sunRadiance;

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

    // ── 공기 원근 ────────────────────────────────────────────
    // 멀수록 물체의 빛이 줄고 하늘빛이 더해진다. 톤맵 전에 섞어야 하늘과 이어진다
    if (lighting.skyParams.y > 0.0 && uShadowDebug == 0)
    {
        vec3 left = GetAirTransmittance(relPos, camera.cameraPos.z, lighting.skyParams, atmo.invWavelength.xyz);
        result = result * left + GetAirLight(relPos / length(relPos)) * (1.0 - left);
    }

    // ── 톤맵: 하늘과 같은 노출·곡선. 디버그 2·3 은 0~1 값을 그대로 보여 주므로 건너뛴다 ──
    if (uShadowDebug < 2)
        result = ToneMap(result);

    fragColor = vec4(result, 1.0);
}