#version 430 core
layout(location = 0) in vec3 aPos;  // 0~1 범위 로컬 좌표

struct AABB {
    vec4 minPt;
    vec4 maxPt;
};
layout(std430, binding = 0) readonly buffer AABBBuffer {
    AABB aabbs[];
};

layout(std430, binding = 1) readonly buffer VisibleIndexBuffer {
    uint visibleIndices[];
};

uniform mat4 vp;

void main()
{
    uint realIdx = visibleIndices[gl_InstanceID];

    vec3 wMin = aabbs[realIdx].minPt.xyz;
    vec3 wMax = aabbs[realIdx].maxPt.xyz;

    // AABB 바닥면(minPt.z 기준) 중점 계산
    vec3 bottomCenter = vec3(
        (wMin.x + wMax.x) * 0.5,
        (wMin.y + wMax.y) * 0.5,
        230.0
    );

    // 월드 변환 행렬: 바닥면 중점을 원점으로, 스케일 1024
    const float SCALE = 1024.0;

    mat4 model = mat4(
        vec4(SCALE,  0.0,    0.0,    0.0),   // col 0: X축 스케일
        vec4(0.0,    SCALE,  0.0,    0.0),   // col 1: Y축 스케일
        vec4(0.0,    0.0,    SCALE,  0.0),   // col 2: Z축 스케일
        vec4(bottomCenter,   1.0)             // col 3: 이동(바닥 중점)
    );

    // aPos가 -0.5~0.5 중심 기준이라면 그대로 사용
    // aPos가 0~1 범위라면 -0.5 오프셋으로 중심 정렬
    vec3 centeredPos = aPos - vec3(0.5, 0.5, 0.0);  // 바닥면 중점 기준 정렬

    gl_Position = vp * model * vec4(centeredPos, 1.0);
}