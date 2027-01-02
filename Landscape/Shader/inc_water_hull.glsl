// ══════════════════════════════════════════════════════════════
//  inc_water_hull.glsl — 배 안에는 물을 그리지 않는다 (RiverHulls)
//
//  배 안의 바닥은 수면보다 조금 높을 뿐이다. 여울처럼 수면이 비탈진 곳에서는 수면이나 거품의 판이 바닥 위로 올라온다
//  그래서 화면의 그 자리에 보이는 것(G-버퍼의 깊이)이 배의 속에 있으면 물과 거품을 버린다
//  자리는 모두 카메라 상대이다 (m)
// ══════════════════════════════════════════════════════════════
const int   MAX_HULLS = 8;                  // RiverHulls.CAPACITY 와 같게
const float HULL_END  = 0.70;               // 끝의 너비 (가운데 너비에 대한 비율)
const float HULL_LOW  = 0.02;               // 수면에서 이보다 높은 것만 배의 속이다 (m). 바깥 널의 잠긴 곳은 물이 덮는다
const float HULL_HIGH = 3.0;                // 이보다 높은 것은 보지 않는다 (m)

uniform int  uHullCount = 0;
uniform vec4 uHullPlace[MAX_HULLS];         // xyz = 한가운데의 수면, w = 앞으로 1 m 갈 때 오르는 높이
uniform vec4 uHullShape[MAX_HULLS];         // xy = 앞쪽 (길이 1), z = 길이의 절반, w = 가운데 안너비의 절반

bool IsInHull(vec3 point)
{
    for (int i = 0; i < uHullCount; i++)
    {
        vec2  from = point.xy - uHullPlace[i].xy;
        vec2  axis = uHullShape[i].xy;
        float ahead = dot(from, axis);
        float along = ahead / uHullShape[i].z;
        if (abs(along) >= 1.0) continue;

        float wide = uHullShape[i].w * mix(1.0, HULL_END, along * along);
        if (abs(from.y * axis.x - from.x * axis.y) >= wide) continue;

        float rise = point.z - (uHullPlace[i].z + ahead * uHullPlace[i].w);
        if (rise > HULL_LOW && rise < HULL_HIGH) return true;
    }
    return false;
}
