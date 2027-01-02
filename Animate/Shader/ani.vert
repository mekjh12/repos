#version 430 core

// 상수 정의
const int MAx_JOINTS = 160;    // 최대 조인트 수
const int MAx_WEIGHTS = 4;     // 정점당 최대 가중치 수

// 입력 속성
layout(location = 0) in vec3 in_position;      // 정점 위치
layout(location = 1) in vec2 in_textureCoords; // 텍스처 좌표
layout(location = 2) in vec3 in_normal;        // 정점 법선
layout(location = 4) in vec4 in_jointIndices;  // 조인트 인덱스들
layout(location = 5) in vec4 in_weights;       // 조인트 가중치들

// 출력 속성
out vec3 pass_normals;         // 프래그먼트 셰이더로 전달할 법선
out vec2 pass_textureCoords;   // 프래그먼트 셰이더로 전달할 텍스처 좌표
out vec4 pass_weights;         // 프래그먼트 셰이더로 전달할 가중치
out float pass_viewZ;          // 뷰 공간 깊이 (G-버퍼 선형 깊이)

// 카메라 UBO (CameraUBO 와 1:1)
layout(std140, binding = 0) uniform CameraBlock
{
    mat4 view;
    mat4 proj;
    mat4 vp;
    mat4 invVp;
    vec4 cameraPos;
} camera;

// 유니폼 변수
//uniform mat4 finalAnimatedBoneMatrix[MAx_JOINTS]; // 애니메이션된 뼈대 변환 행렬들

// 새로 추가
layout (std140) uniform BoneMatrices
{
    mat4 finalAnimatedBoneMatrix[160];
};

uniform mat4 vp = mat4(1.0);				// 뷰-투영 행렬
uniform mat4 model = mat4(1.0);				// 모델 행렬

uniform mat4 pmodel = mat4(1.0);
uniform bool isSkinningEnabled = false; // 스키닝 활성화 여부

uniform vec3 lightDirection = vec3(0.0, 0.0, 1.0);   // 조명 방향

void main(void)
{	
    vec4 totalLocalPos = vec4(0.0);  // 최종 변환된 정점 위치
    vec4 totalNormal = vec4(0.0);    // 최종 변환된 법선
        
	if (isSkinningEnabled)
    {
        // ---------------------------------------------------------------
        // 스키닝 활성화: 가중치 기반 다중 본 변환
        // ---------------------------------------------------------------
        
        // 가중치 합 계산 (정규화용)
        float weightSum = 0.0;
        for (int i = 0; i < MAx_WEIGHTS; i++)
        {
            weightSum += in_weights[i];
        }
        
        // 각 조인트별 변환 적용
        for (int i = 0; i < MAx_WEIGHTS; i++)
        {
            float weight = in_weights[i];
            if (weight > 0.0) // 0인 가중치는 스킵
            {
                int index = int(in_jointIndices[i]);
                mat4 jointTransform = finalAnimatedBoneMatrix[index];
                mat4 transform = jointTransform;
            
                // 정점 위치 변환
                vec4 posePosition = transform * vec4(in_position, 1.0);
                totalLocalPos += posePosition * weight;
            
                // 법선 변환 (역전치 행렬 사용)
                mat3 normalMatrix = mat3(transpose(inverse(transform)));
                vec4 worldNormal = vec4(normalMatrix * in_normal, 0.0);
                totalNormal += worldNormal * weight;
            }
        }
        
        // 가중치가 1이 아닌 경우 정규화
        if (weightSum > 0.0 && abs(weightSum - 1.0) > 0.001)
        {
            totalLocalPos /= weightSum;
            totalNormal /= weightSum;
        }
    }
    else
    {
        // ---------------------------------------------------------------
        // 스키닝 비활성화: 단일 강체 본 변환
        // ---------------------------------------------------------------        
        // 정점 위치 변환
        totalLocalPos = pmodel * vec4(in_position, 1.0);
        
        // 법선 변환 (역전치 행렬 사용)
        mat3 normalMatrix = mat3(transpose(inverse(pmodel)));
        totalNormal = vec4(normalMatrix * in_normal, 0.0);
    }
    
    // 최종 변환: 모델-뷰-투영 변환 적용
    // 화면 자리는 두 행렬을 먼저 곱해서 구한다. 점마다 월드 좌표(수천 m)를 거치면 반올림 오차가 점마다 달라져,
    // 얼굴에서 2 mm 안쪽에 있는 입속과 눈알이 겉 피부를 뚫고 튄다. 행렬끼리의 오차는 모든 점에 똑같아 괜찮다
    mat4 mvp = vp * model;
    gl_Position = mvp * totalLocalPos;
    vec4 worldPos = model * totalLocalPos;
    pass_viewZ  = (camera.view * worldPos).z;
    
    // 프래그먼트 셰이더로 데이터 전달
    pass_normals = mat3(model) * totalNormal.xyz;   // 월드 법선 (모델 배율은 균등해야 함)
    pass_textureCoords = in_textureCoords;
    pass_weights = in_weights;
}