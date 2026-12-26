using OpenGL;
using System;

namespace Common
{
    /// <summary>
    /// # 바람 (Wind)
    /// 풀과 나무가 함께 읽는 바람 하나. 돌풍의 무늬가 바람 방향으로 흘러가고, 셰이더가 그 자리의 세기를 읽는다 (`inc_wind.glsl`)
    /// > 풀과 나무가 같은 무늬를 읽으므로, 들판을 지나온 물결이 나무에 닿으면 나무도 크게 흔들린다
    /// </summary>
    public sealed class Wind
    {
        private float _travel;      // 돌풍의 무늬가 흘러간 거리 (m)
        private float _time;        // 흔들림의 시계 (초)

        /// <summary>바람이 불어 가는 방향 (도, +X 에서 반시계)</summary>
        public float Direction { get; set; } = 30.0f;

        /// <summary>돌풍이 흘러가는 빠르기 (m/s)</summary>
        public float Speed { get; set; } = 6.0f;

        /// <summary>풀이 눕는 세기 (0 = 움직이지 않는다)</summary>
        public float PlantStrength { get; set; } = 1.0f;

        /// <summary>나무가 흔들리는 세기 (0 = 움직이지 않는다)</summary>
        public float TreeStrength { get; set; } = 0.1f;

        /// <summary>셰이더에 올리는 값. xy = 방향, z = 돌풍이 흘러간 거리 (m), w = 시계 (초)</summary>
        public Vertex4f Flow
        {
            get
            {
                double angle = Direction * Math.PI / 180.0;
                return new Vertex4f((float)Math.Cos(angle), (float)Math.Sin(angle), _travel, _time);
            }
        }

        /// <summary>바람을 흘린다. 프레임에 한 번 부른다.</summary>
        /// <param name="duration">이번 프레임 시간 (초)</param>
        public void Update(float duration)
        {
            _travel += Speed * duration;
            _time += duration;
        }
    }
}