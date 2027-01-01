#version 430 core
// ══════════════════════════════════════════════════════════════
//  ChimneySmoke.vert — 굴뚝 연기 (인스턴스 하나 = 굴뚝 하나, 꼭짓점 6개 = 연기 뭉치 하나)
//
//  뭉치의 자리와 크기를 저장하지 않는다. 시계와 번호로 바로 구하므로, 언제 봐도 이미 피어 있고 껐다 켜도 이어진다
//
//    뭉치마다 태어난 때가 다르고, SMOKE_LIFE 초 뒤에 사라지면서 굴뚝에서 다시 태어난다
//    처음에는 오르고, 식으면서 덜 오르고, 바람에 실려 눕는다. 그날의 바람은 억새와 같은 것이다 (inc_wind.glsl)
//    이웃한 뭉치가 떨어져 보이지 않게, 가는 쪽으로 길쭉하게 늘인다
//    멀면 뭉치의 수를 줄이고 남은 것을 키운다. 화면에 덮는 양은 같게 한다
//
//  빛은 꼭짓점에서 다 구한다. 픽셀은 모양만 만든다 (ChimneySmoke.frag)
// ══════════════════════════════════════════════════════════════
#include "./../../Shader/DeferredShader/inc_sky_light.glsl"    // 조명, 톤맵, 공기 원근
#include "./../../Shader/DeferredShader/inc_sun_shade.glsl"    // GetSunReach() : 산과 구름의 그림자
#include "./../../Structures/Shader/inc_fog.glsl"      // GetFogTransmittance()
#include "./../../Terrain/GpuShader/inc_wind.glsl"             // uWindFlow, GetGust(), GNoise(), GHash12()

layout(location = 0) in vec4 aChimney;      // xyz = 연기가 나오는 자리 (카메라 상대, m), w = 굴뚝마다의 난수 (0 ~ 1)

const int   PUFF_COUNT = 32;                // 굴뚝 하나의 뭉치 수. ChimneySmoke.PUFF_COUNT 와 같아야 한다. 2 의 거듭제곱 (GetPuffRank)
const int   PUFF_BITS  = 5;                 // log2(PUFF_COUNT)
const float SMOKE_LIFE = 26.0;              // 뭉치 하나의 목숨 (초)

uniform bool uIsFogged = false;             // 안개가 끼어 있는가 (FogRenderer.IsVisible)
uniform float uDrift      = 1.8;            // 바람에 실려 가는 빠르기 (m/s)
uniform float uRise       = 11.0;           // 끝까지 올랐을 때의 높이 (m)
uniform float uRiseTime   = 8.0;            // 식는 데 걸리는 시간 (초). 처음 오르는 빠르기 = uRise / uRiseTime
uniform float uWidth      = 0.36;           // 굴뚝에서 나올 때의 반지름 (m)
uniform float uSpread     = 0.17;           // 1초에 퍼지는 반지름 (m)
uniform float uOpacity    = 0.80;           // 굴뚝에서 나올 때의 짙기 (0 ~ 1)
uniform vec3  uSmokeColor = vec3(0.60, 0.62, 0.66);     // 연기의 색 (알베도). 장작 연기라 조금 푸르다
uniform vec2  uFade       = vec2(2400.0, 2900.0);       // 이 거리에서 옅어져 없어진다 (m)

layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
    vec4 cameraPos;
} camera;

out vec2  vCorner;                          // 뭉치 안의 자리 (-1 ~ 1)
out vec2  vNoiseUv;                         // 무늬의 자리
out vec3  vColor;                           // 톤맵까지 끝난 색
flat out float vAlpha;                      // 짙기
flat out float vErode;                      // 가장자리가 뜯긴 정도 (0 ~ 1). 오래될수록 크다
flat out float vViewZ;                      // 뷰 깊이 (m)
flat out float vSoftness;                   // 이만큼 앞에서부터 옅어진다 (m)

const vec2 CORNERS[6] = vec2[6](vec2(-1.0, -1.0), vec2(1.0, -1.0), vec2(1.0, 1.0), vec2(-1.0, -1.0), vec2(1.0, 1.0), vec2(-1.0, 1.0));

/// 뭉치를 줄일 때 남는 순서. 번호의 비트를 뒤집은 값이라, 앞에서 몇 개를 남겨도 고르게 떨어져 있다
int GetPuffRank(int puff)
{
    return int(bitfieldReverse(uint(puff)) >> uint(32 - PUFF_BITS));
}

/// 이 거리에서 쓸 뭉치의 수. 소수도 있어서, 마지막 뭉치는 서서히 나타나고 사라진다
float GetPuffCount(float dist)
{
    return clamp(float(PUFF_COUNT) * pow(80.0 / max(dist, 80.0), 0.72), 3.0, float(PUFF_COUNT));
}

void main()
{
    int   puff   = gl_VertexID / 6;
    vec2  corner = CORNERS[gl_VertexID % 6];
    float seed   = aChimney.w;

    // ── 거리마다의 수 ────────────────────────────────────────
    float dist   = length(aChimney.xyz);
    float count  = GetPuffCount(dist);
    float weight = clamp(count - float(GetPuffRank(puff)), 0.0, 1.0) * (1.0 - smoothstep(uFade.x, uFade.y, dist));

    gl_Position = vec4(0.0, 0.0, -2.0, 1.0);    // 버릴 때 쓰는 자리 (화면 밖)
    vCorner = corner;  vNoiseUv = vec2(0.0);  vColor = vec3(0.0);
    vAlpha = 0.0;  vErode = 0.0;  vViewZ = 0.0;  vSoftness = 1.0;
    if (weight <= 0.0) return;

    // ── 나이 ─────────────────────────────────────────────────
    float turn  = uWindFlow.w / SMOKE_LIFE + float(puff) / float(PUFF_COUNT) + seed;
    float life  = fract(turn);                                  // 0 = 막 태어남, 1 = 사라짐
    float age   = life * SMOKE_LIFE;                            // 나이 (초)
    float birth = uWindFlow.w - age;                            // 태어난 때 (초). 이웃한 뭉치끼리 이어지는 값이라, 줄기가 끊기지 않고 구불거린다
    vec2  dice  = GHash22(vec2(floor(turn) + 0.5, float(puff) + floor(seed * 997.0) * 3.0));

    // ── 자리 ─────────────────────────────────────────────────
    float swing  = (GNoise(vec2(birth / 9.0, seed * 91.0)) - 0.5) * 0.9;                    // 바람이 조금씩 바뀌는 방향 (라디안)
    vec2  toward = mat2(cos(swing), sin(swing), -sin(swing), cos(swing)) * uWindFlow.xy;
    float drift  = uDrift * (0.6 + 0.8 * GNoise(vec2(birth / 6.0, seed * 37.0 + 5.0)));
    float along  = drift * (age - 5.0 * (1.0 - exp(-age / 5.0)));                           // 처음 5초쯤에 걸쳐 바람을 탄다
    float cool   = exp(-age / uRiseTime);
    float gust   = GetGust(camera.cameraPos.xy + aChimney.xy + toward * along);
    along += gust * 0.06 * along;

    vec3 center   = aChimney.xyz + vec3(toward * along, uRise * (1.0 - cool) * (1.0 - 0.25 * gust));
    vec3 velocity = vec3(toward * drift * (1.0 - exp(-age / 5.0)), uRise / uRiseTime * cool);

    // ── 크기 ─────────────────────────────────────────────────
    float fewer  = float(PUFF_COUNT) / count;                   // 줄인 만큼 남은 뭉치가 맡는 몫
    float radius = uWidth + uSpread * age * (0.75 + 0.5 * dice.x);
    float wide   = radius * pow(fewer, 0.35);
    center += (vec3(dice, fract(dice.x * 7.0 + dice.y * 3.0)) - 0.5) * radius * 0.7;

    vec3  toEye  = -center / max(length(center), 0.01);
    vec3  moving = velocity - toEye * dot(velocity, toEye);     // 화면에서 보이는 빠르기
    float speed  = length(moving);
    vec3  axis   = speed > 0.01 ? moving / speed : normalize(cross(toEye, vec3(0.0, 1.0, 0.0)));
    vec3  side   = cross(axis, toEye);
    float gap    = speed * SMOKE_LIFE / float(PUFF_COUNT) * fewer;      // 옆 뭉치까지의 거리 (m)
    float tall   = max(wide, gap * 1.3);

    vec3 pos = center + axis * (corner.x * tall) + side * (corner.y * wide);
    vec4 viewPos = camera.view * vec4(center, 0.0);             // w = 0 : 카메라 상대 위치이므로 돌리기만 한다
    vViewZ = viewPos.z;
    if (vViewZ < 1.0) return;

    // ── 짙기 ─────────────────────────────────────────────────
    // 퍼진 만큼 옅어진다. 뭉치를 줄이고 키웠을 때는 화면에 덮는 양이 같도록 맞춘다
    float thin = pow(uWidth / radius, 0.62) * smoothstep(0.0, 0.05, life) * pow(1.0 - life, 0.9);
    float same = fewer * radius * max(radius, gap / fewer * 1.3) / (wide * tall);
    vAlpha    = min(uOpacity * thin * same, 0.75) * weight * smoothstep(1.5, 6.0, vViewZ);   // 카메라 바로 앞의 뭉치는 화면을 덮으므로 옅게 한다
    vErode    = mix(0.25, 0.80, life);
    vSoftness = max(radius * 0.8, 0.15);

    // ── 무늬 ─────────────────────────────────────────────────
    vNoiseUv = corner * vec2(tall, wide) / max(wide, 0.6) * 0.23 + dice * 7.0 + vec2(-0.012, 0.008) * age;

    // ── 빛 ───────────────────────────────────────────────────
    // 뭉치를 공이라 보고 해 쪽을 조금 밝게 한다. 해를 마주 보면 얇은 연기가 훤히 비친다
    vec3  sunDir  = normalize(lighting.lightDirection.xyz);
    vec3  normal  = normalize(axis * corner.x + side * corner.y + toEye * 0.8);
    float forward = pow(max(dot(-toEye, sunDir), 0.0), 8.0);
    vec3  sun     = lighting.lightColor.rgb * (lighting.lightColor.a * GetSunReach(center)) * (0.30 + 0.35 * max(dot(normal, sunDir), 0.0) + 0.9 * forward);
    vec3  sky     = lighting.ambientColor.rgb * lighting.ambientColor.a;
    vec3  ambient = mix(lighting.groundAmbient.rgb, sky, normal.z * 0.3 + 0.7);

    vColor = ApplyAir(ToneMap(ToLinear(uSmokeColor) * (ambient + sun)), pos, camera.cameraPos.z);

    // 안개에 잠긴 만큼 옅어진다. 안개는 연기보다 먼저 화면에 덮여 있다
    if (uIsFogged) vAlpha *= GetFogTransmittance(center, camera.cameraPos.xyz, 4);

    // 가려졌는지는 픽셀에서 G-버퍼의 깊이로 본다. 그래서 z 는 잘리지 않는 값이면 된다
    vec4 clip = camera.proj * camera.view * vec4(pos, 0.0);
    gl_Position = vec4(clip.xy, 0.0, dot(vec3(camera.view[0][2], camera.view[1][2], camera.view[2][2]), pos));
}