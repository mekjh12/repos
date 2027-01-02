#version 430 core

// 여러 사람을 한 번에 그리는 스키닝. 사람마다의 뼈와 옷 조각마다의 물감을 버퍼에서 읽는다 (CrowdRenderer.cs)

const int PERSON_MATRICES = 161;    // 한 사람의 행렬 수: 뼈 160개, 모델 행렬 1개. CrowdRenderer.PERSON_MATRICES 와 같게
const int MAX_WEIGHTS = 4;          // 정점마다의 뼈 수

layout(location = 0) in vec3 in_position;
layout(location = 1) in vec2 in_textureCoords;
layout(location = 2) in vec3 in_normal;
layout(location = 4) in vec4 in_jointIndices;
layout(location = 5) in vec4 in_weights;

out vec3 pass_normals;              // 월드 법선
out vec2 pass_textureCoords;        // 텍스처 좌표
out float pass_viewZ;               // 뷰 공간 깊이
flat out vec4 pass_dye;             // 옷의 물감

// 카메라 UBO (CameraUBO 와 1:1)
layout(std140, binding = 0) uniform CameraBlock
{
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
    vec4 cameraPos;
} camera;

layout(std430, binding = 10) readonly buffer CrowdPeople { mat4 people[]; };   // 사람마다 PERSON_MATRICES 개
layout(std430, binding = 15) readonly buffer CrowdParts  { vec4 parts[];  };   // 조각마다 둘: 물감, (사람 번호, 0, 0, 0)

uniform mat4 vp = mat4(1.0);        // 뷰-투영 행렬
uniform int firstPart = 0;          // 이번에 그리는 첫 조각의 번호

void main(void)
{
    int part = (firstPart + gl_InstanceID) * 2;
    int person = int(parts[part + 1].x + 0.5) * PERSON_MATRICES;

    // 뼈의 행렬을 먼저 섞고 한 번만 곱한다
    mat4 skin = mat4(0.0);
    float weightSum = 0.0;
    for (int i = 0; i < MAX_WEIGHTS; i++)
    {
        float weight = in_weights[i];
        if (weight <= 0.0) continue;
        skin += people[person + int(in_jointIndices[i])] * weight;
        weightSum += weight;
    }
    if (weightSum > 0.0) skin /= weightSum;

    mat4 model = people[person + PERSON_MATRICES - 1];
    vec4 localPos = skin * vec4(in_position, 1.0);

    // 두 행렬을 먼저 곱한다. 점마다 월드 좌표(수천 m)를 거치면 반올림 오차로 얼굴의 삼각형이 튄다 (ani.vert 와 같다)
    mat4 mvp = vp * model;
    gl_Position = mvp * localPos;
    pass_viewZ = (camera.view * (model * localPos)).z;
    pass_normals = mat3(model) * (mat3(skin) * in_normal);
    pass_textureCoords = in_textureCoords;
    pass_dye = parts[part];
}
