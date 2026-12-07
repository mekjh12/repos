using System;

namespace Animate
{
    /// <summary>
    /// 액터의 충돌 크기 (세운 원기둥). 나무 충돌 등 월드 충돌 질의에 넘기는 값이다.
    /// 액터가 하나씩 가지며(조합), 값은 모델 크기에 맞춰 사람이 정한다.
    /// 월드 충돌 쪽(Terrain.Streamer)을 참조하지 않는다 — 호출하는 쪽이 Radius·Height 를 넘겨 준다.
    /// </summary>
    public sealed class ActorCollider
    {
        // =================================================================
        //  상수
        // =================================================================

        public const float DEFAULT_RADIUS = 0.3f;      // 기본 반지름 [m]
        public const float DEFAULT_HEIGHT = 1.8f;      // 기본 키 [m]
        private const float MIN_RADIUS = 0.01f;        // 이보다 작으면 이 값으로 맞춘다 [m]

        // =================================================================
        //  멤버변수
        // =================================================================

        private float _radius = DEFAULT_RADIUS;        // 수평 반지름 [m]
        private float _height = DEFAULT_HEIGHT;        // 발에서 머리 위까지의 키 [m]

        // =================================================================
        //  속성
        // =================================================================

        /// <summary>수평 반지름 [m]. 0.01 m 보다 작게 설정하면 0.01 m 로 맞춘다.</summary>
        public float Radius
        {
            get => _radius;
            set => _radius = Math.Max(value, MIN_RADIUS);
        }

        /// <summary>발에서 머리 위까지의 키 [m]. 음수는 0 으로 맞춘다.</summary>
        public float Height
        {
            get => _height;
            set => _height = Math.Max(value, 0f);
        }

        // =================================================================
        //  생성자
        // =================================================================

        public ActorCollider()
        {
        }

        public ActorCollider(float radius, float height)
        {
            Radius = radius;
            Height = height;
        }
    }
}