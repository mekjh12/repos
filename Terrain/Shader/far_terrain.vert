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


out vec2 vUv;
out vec4 fragPos;
out float viewDepth;
out vec3 viewPosOut;
out float vHRatio;

void main()
{
    float height = texture(uHeightMap, texCoord).r;
    vec4 p = vec4(position, 1.0);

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

    // 중심맵 반경을 벗어나면 높이가 거리에 따라 점점 높아지도록 조정 (최대 1.5배까지)
    
    // 중심맵 반경의 절반으로 임계값 계산
    float threshold = (1024*7 / 2.0)*0.99f;

    if (abs(offsetFromCenter.x) > threshold || abs(offsetFromCenter.y) > threshold) {
        float distanceFactor = (distanceToCamera - centerMapRadius) / 9126;
		distanceFactor = clamp(distanceFactor, 0.0, 1.0);
		float heightMultiplier = mix(1.0, 2.0, distanceFactor);
		p.z *= heightMultiplier;
	} else {
        //p.z = 0.0f;
    }


    vec4 viewPos = camera.view * fragPos;
    fragPos    = model * p;
    viewDepth  = viewPos.z;
    viewPosOut = viewPos.xyz;
    vUv        = texCoord;
    vHRatio    = height;

    gl_Position = camera.vp * fragPos;
}