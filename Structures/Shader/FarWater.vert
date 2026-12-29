#version 430 core
// ══════════════════════════════════════════════════════════════
//  FarWater.vert — 화면에서 지평선 아래를 덮는 네모 하나 (RiverRenderer)
//
//  꼭짓점 버퍼가 없다. 번호로 자리를 정한다. 물은 지평선 위에 보이지 않으므로 하늘은 칠하지 않는다
// ══════════════════════════════════════════════════════════════

layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
    vec4 cameraPos;
} camera;

const float HORIZON_MARGIN = 0.05;      // 지평선보다 이만큼 위까지 덮는다 (기울기). 눈보다 높은 상류의 물이 빠지지 않게 한다. RiverRenderer 의 값과 같게
const float COVER = 2.0;                // 화면의 모서리(1.42)보다 큰 값

void main()
{
    // 화면의 자리 p 로 보낸 시선의 기울기 = dot(up, p) + middle. 지평선은 화면에서 곧은 선이다
    vec3  row    = mat3(camera.view)[2];                                    // 월드의 위쪽을 뷰 공간에서 본 것
    vec2  up     = row.xy / vec2(camera.proj[0][0], camera.proj[1][1]);
    float steep  = max(length(up), 1e-5);
    vec2  toSky  = up / steep;
    float height = clamp((HORIZON_MARGIN - row.z) / steep, -COVER, COVER);  // 화면 가운데에서 지평선까지. -COVER 이면 모두 하늘이다

    float along  = (gl_VertexID & 1) == 0 ? -COVER : COVER;
    float across = (gl_VertexID & 2) == 0 ? -COVER : height;
    gl_Position  = vec4(toSky * across + vec2(-toSky.y, toSky.x) * along, 0.0, 1.0);
}
