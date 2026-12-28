using OpenGL;
using System;

namespace Physics.Characters
{
    /// <summary>
    /// # 캐릭터의 몸 모양 (CharacterShape)
    /// 충돌에 쓰는 몸의 모양. 위에서 보면 둥근 막대(눕힌 캡슐)와 머리 원 하나이다
    ///
    /// ```
    ///   엉덩이 (====== 발 ======) 가슴   ( 머리 )   -> 보는 방향
    ///          |<- HalfLength ->|
    ///                 |<------ HeadOffset ----->|
    /// ```
    ///
    /// | 이름 | 설명 |
    /// |---|---|
    /// | `Radius` / `Height` | 몸통의 반지름 / 높이 |
    /// | `HalfLength` | 발 위치에서 앞뒤로 뻗은 길이. 0 이면 사람처럼 원 하나이다 |
    /// | `HeadOffset` / `HeadRadius` | 발 위치에서 머리 가운데까지의 거리 / 머리 원의 반지름. 반지름이 0 이면 머리가 없다 |
    /// | `HeadBottom` / `HeadTop` | 머리와 목이 차지하는 높이 구간 (발에서) |
    ///
    /// ---
    /// > 발 위치는 몸통의 가운데이다. 엉덩이가 아니다
    /// > 머리 밑으로는 낮은 것이 지나갈 수 있다
    /// </summary>
    public struct CharacterShape
    {
        const float BODY_SPACING = 1.8f;         // 이웃한 세운 캡슐 사이의 거리 (반지름에 대한 비율). 2 보다 작아야 틈이 없다

        /// <summary>몸통의 반지름 (m)</summary>
        public float Radius;

        /// <summary>몸통의 높이 (m)</summary>
        public float Height;

        /// <summary>발 위치에서 앞뒤로 뻗은 길이 (m). 반지름은 뺀 값이다</summary>
        public float HalfLength;

        /// <summary>발 위치에서 머리 가운데까지의 거리 (m)</summary>
        public float HeadOffset;

        /// <summary>머리 원의 반지름 (m). 0 이면 머리를 따로 보지 않는다</summary>
        public float HeadRadius;

        /// <summary>머리와 목의 아래 높이 (발에서, m)</summary>
        public float HeadBottom;

        /// <summary>머리의 위 높이 (발에서, m)</summary>
        public float HeadTop;

        /// <summary>머리를 따로 보는가</summary>
        public bool HasHead => HeadRadius > 0.0f;

        /// <summary>몸이 앞뒤로 긴가</summary>
        public bool IsLong => HalfLength > 0.0f;

        /// <summary>발 위치에서 몸 끝까지의 가장 먼 거리 (m). 멀리 있는 것을 빨리 거르는 데 쓴다</summary>
        public float Reach => Math.Max(HalfLength + Radius, HasHead ? HeadOffset + HeadRadius : 0.0f);

        /// <summary>몸통을 틈 없이 채우는 세운 캡슐의 수</summary>
        internal int TrunkCount => IsLong ? 1 + (int)Math.Ceiling(2.0f * HalfLength / (Radius * BODY_SPACING)) : 1;

        /// <summary>
        /// 사람처럼 원 하나인 모양을 만든다.
        /// </summary>
        public static CharacterShape Upright(float radius, float height)
        {
            return new CharacterShape { Radius = radius, Height = height };
        }

        /// <summary>몸통의 세운 캡슐 하나가 발 위치에서 앞으로 얼마나 떨어져 있는가 (m)</summary>
        internal float GetTrunkOffset(int index)
        {
            int count = TrunkCount;
            return count == 1 ? 0.0f : -HalfLength + 2.0f * HalfLength * index / (count - 1);
        }
    }
}
