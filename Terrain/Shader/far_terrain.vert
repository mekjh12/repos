#version 450 core
layout(location = 0) in vec3 position;
layout(location = 1) in vec2 texCoord;

// 카메라 UBO
layout(std140, binding = 0) uniform CameraBlock {
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
    vec4 cameraPos;
} camera;

const float EARTH_RADIUS = 6371000.0;   // 지구 반지름 (미터 단위)

uniform sampler2D uHeightMap;
uniform mat4 model;
uniform vec3 cameraPivot;
uniform float centerMapRadius = 3584; // 중심맵 반경 (1024*9 / 2 = 4608)
uniform float fadeZoneWidth = 1500.0;   // 경계 페이드 거리 (예: 1000~2000 정도)
const  float NEAR_ZONE_DEPRESSION = 500.0;  // 값 자체는 줄여도 됨

uniform int regionX;
uniform int regionY;
uniform int cameraRegionX;
uniform int cameraRegionY;

out vec2 vUv;
out vec4 fragPos;
out float viewDepth;
out vec3 viewPosOut;
out float vHRatio;


void main()
{
    vec2 mapTexCoord = vec2( texCoord.x / 9.0f + regionX * 0.1111111f, texCoord.y / 9.0f + regionY * 0.1111111f);

    float height = texture(uHeightMap, mapTexCoord).r;
    vec4 p = vec4(position.x + 9126 * (regionX - 4), position.y + 9126 * (regionY - 4), 0.0f, 1.0);

    // 중심맵 영역 판별 (XY 평면 기준)
    vec2 offsetFromCenter = p.xy - cameraPivot.xy;
    float distFromCenter = max(abs(offsetFromCenter.x), abs(offsetFromCenter.y)); // AABB 방식

    // 중심맵 안쪽 → 0으로, 경계 페이드 존 → smoothstep으로 블렌딩
    float outerEdge = centerMapRadius;
    float innerEdge = centerMapRadius - fadeZoneWidth;
    float blend = smoothstep(innerEdge, outerEdge, distFromCenter);

    vec2 horizDiff = p.xy - cameraPivot.xy;
    float L = length(horizDiff);
    float curvatureDrop = (L * L) / (2.0 * EARTH_RADIUS);

    // 카메라로부터 프래그까지의 거리
    fragPos    = model * p;
    float distanceToCamera = length(fragPos.xyz - cameraPivot);

    p.z = height - NEAR_ZONE_DEPRESSION * (1.0 - blend) - curvatureDrop;


    // T-Junction Crack 방지를 위하여 Skirting기법을 적용한다.
    if (regionX > cameraRegionX && texCoord.x < 0.005f) p.z -= 50.0f;
    if (regionX < cameraRegionX && texCoord.x > 0.995f) p.z -= 50.0f;
    if (regionY > cameraRegionY && texCoord.y < 0.005f) p.z -= 50.0f;
    if (regionY < cameraRegionY && texCoord.y > 0.995f) p.z -= 50.0f;

    // 프래그먼트 셰이더로 전달할 데이터 계산
    vec4 viewPos = camera.view * fragPos;
    fragPos    = model * p;
    viewDepth  = viewPos.z;
    viewPosOut = viewPos.xyz;
    vUv        = mapTexCoord;
    vHRatio    = height;


    gl_Position = camera.vp * fragPos;

    // 원거리 지형과 고해상도 맵이 겹치는 지역은 원거리 지형이 고해상도맵의 높이보다 높게 보이는 현상이 발생할 수 있다.
    // 낮으면 문제가 없는데 높으면 원거리 지형이 고해상도 맵보다 높게 보이는 현상이 발생한다.
    // 왜냐하면 원거리 지형의 버텍스 간격이 더 크기 때문에 중간에 만약 고해상도 지형이 낮게 생기면
    // 원거리 지형이 고해상도 맵보다 높게 보이는 현상이 발생한다.

}