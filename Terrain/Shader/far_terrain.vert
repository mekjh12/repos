#version 450 core
layout(location = 0) in vec3 position;
layout(location = 1) in vec2 texCoord;

layout(std140, binding = 0) uniform CameraBlock {
    mat4 view; mat4 proj; mat4 vp; vec4 cameraPos;
} camera;

uniform sampler2D uHeightMap;
uniform mat4 model;
uniform vec3 cameraPivot;
uniform float centerMapRadius = 9126; // 중심맵 반경 (1024*9 / 2 = 4608)
uniform float fadeZoneWidth = 200;   // 경계 페이드 거리 (예: 1000~2000 정도)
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

    // 카메라로부터 프래그까지의 거리
    fragPos    = model * p;
    float distanceToCamera = length(fragPos.xyz - cameraPivot);

    p.z = height;//

    // T-Junction Crack 방지를 위하여 Skirting기법을 적용한다.
    if (regionX > cameraRegionX && texCoord.x < 0.005f) p.z -= 50.0f;
    if (regionX < cameraRegionX && texCoord.x > 0.995f) p.z -= 50.0f;
    if (regionY > cameraRegionY && texCoord.y < 0.005f) p.z -= 50.0f;
    if (regionY < cameraRegionY && texCoord.y > 0.995f) p.z -= 50.0f;

    // 중심맵 반경을 벗어나면 높이가 거리에 따라 점점 높아지도록 조정 (최대 1.5배까지)
    
    // 중심맵 반경의 절반으로 임계값 계산
    float threshold = (1024*7 / 2.0)*0.99f;

    if (abs(offsetFromCenter.x) > threshold || abs(offsetFromCenter.y) > threshold) {
        float distanceFactor = (distanceToCamera - centerMapRadius) / 9126;
		distanceFactor = clamp(distanceFactor, 0.0, 1.0);
		float heightMultiplier = mix(1.0, 2.0, distanceFactor);
		p.z *= heightMultiplier;
	}

    // 프래그먼트 셰이더로 전달할 데이터 계산
    vec4 viewPos = camera.view * fragPos;
    fragPos    = model * p;
    viewDepth  = viewPos.z;
    viewPosOut = viewPos.xyz;
    vUv        = mapTexCoord;
    vHRatio    = height;

    gl_Position = camera.vp * fragPos;

    // 카메라 근처에서는 원거리 지형이 LOD가 낮아 현재 주변에서보다 높이가 높게 보이는 경우가 발생할 수 있기 때문에, 
    // 중심맵 반경의 절반을 임계값으로 설정하여 그 안쪽에서는 원거리 지형이 보이지 않도록 한다.
    // 폐기하는 방법은 gl_Position을 클립 범위를 초과하도록 설정하여 컬링하는 것이다.
    if (abs(offsetFromCenter.x) < 1024.0f && abs(offsetFromCenter.y) < 1024.0f) {
        gl_Position = vec4(2.0, 2.0, 2.0, 1.0); // 클립 범위(-1~1) 초과 → 컬링
    }

}