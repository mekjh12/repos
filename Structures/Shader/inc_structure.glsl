// ══════════════════════════════════════════════════════════════
//  inc_structure.glsl — 구조물 버텍스 셰이더들이 함께 쓰는 텍스처 좌표
//
//  꼭짓점에 UV 를 두지 않고 미터 단위 위치에서 구한다. 한 변 STRUCTURE_TEXTURE_SIZE 미터마다 반복된다
//    - 가로 = 접선 방향, 세로 = 위에서 아래로
//    - 가로는 조각의 가운데, 세로는 부르는 쪽이 meters.z 에 넣은 높이가 기준이다
//    - 늘여 그리는 기초도 미터로 바꾼 뒤에 구하므로 무늬의 크기가 같다
// ══════════════════════════════════════════════════════════════
#ifndef INC_STRUCTURE_GLSL
#define INC_STRUCTURE_GLSL

const float STRUCTURE_TEXTURE_SIZE = 2.4;   // 텍스처 한 변의 실제 길이 (m). StructureShader.cs 와 같아야 한다

// meters = 미터로 바꾼 위치, shift = 텍스처를 미는 거리 (m, 휜 지붕의 기와 줄을 잇는 데 쓴다)
vec2 StructureTexCoord(vec3 meters, vec3 normal, vec3 tangent, vec2 shift)
{
    vec3 up = cross(normal, tangent);
    return (vec2(dot(meters, tangent), -dot(meters, up)) + shift) / STRUCTURE_TEXTURE_SIZE;
}

#endif