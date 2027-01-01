// ══════════════════════════════════════════════════════════════
//  inc_structure_door.glsl — 문짝을 열린 만큼 돌린다
//
//  메시는 닫힌 모습이다. 문짝의 꼭짓점에는 돌쩌귀의 자리와 활짝 열린 각도가 적혀 있다 (KoreaPieceBuilder.Door.cs)
//  화면, HiZ, 섀도맵이 함께 쓴다. 텍스처 좌표는 돌리기 전의 자리로 구해야 그림이 문짝에 붙어 있다
// ══════════════════════════════════════════════════════════════
#ifndef INC_STRUCTURE_DOOR_GLSL
#define INC_STRUCTURE_DOOR_GLSL

// xy = 돌쩌귀 자리 (메시 좌표), z = 활짝 열린 각도 (라디안, 위에서 볼 때 반시계). 문짝이 아니면 z = 0
layout(location = 6) in vec3 aHinge;

// 방향을 돌린다. open = 열린 정도 (0 = 닫힘, 1 = 활짝)
vec3 SwingDirection(vec3 direction, float open)
{
    float angle = aHinge.z * open;
    float c = cos(angle), s = sin(angle);
    return vec3(c * direction.x - s * direction.y, s * direction.x + c * direction.y, direction.z);
}

// 자리를 돌쩌귀 둘레로 돌린다
vec3 SwingPosition(vec3 position, float open)
{
    vec3 hinge = vec3(aHinge.xy, 0.0);
    return SwingDirection(position - hinge, open) + hinge;
}

#endif