using System;

namespace Terrain.Edit
{
    /// <summary>브러시 동작 모드.</summary>
    public enum BrushMode
    {
        Dig = 0,    // 파기 (고도 감소)
        Raise = 1,  // 올리기 (고도 증가)
    }

    /// <summary>
    /// 곡괭이 한 번의 지형 편집 형태.
    /// 중심에서 반경까지 감쇠 곡선을 따라 깊이만큼 고도를 바꾼다.
    /// 곡괭이 크기는 아직 반영하지 않으므로 기본값만 쓴다.
    ///
    ///   가중치 1 ┤■■■■■╲
    ///            │      ╲___        ← 감쇠 시작(Falloff) 이후 smoothstep 으로 0 까지
    ///   가중치 0 ┼──────────────╴
    ///            0   Falloff×R   R
    /// </summary>
    public struct TerrainBrush
    {
        // ── 상수 ─────────────────────────────────────────────────────
        public const float DEFAULT_RADIUS = 0.5f;      // 기본 반경 (m)
        public const float DEFAULT_DEPTH = 0.2f;       // 기본 1회 깊이 (m)
        public const float DEFAULT_FALLOFF = 1.0f;     // 감쇠 시작 비율 (0=중심부터 감쇠, 1=경계까지 평평)

        // ── 멤버 ─────────────────────────────────────────────────────
        private readonly BrushMode _mode;       // 파기 / 올리기
        private readonly float _radius;         // 영향 반경 (m)
        private readonly float _depth;          // 중심에서의 변화량 (m, 항상 양수)
        private readonly float _falloff;        // 감쇠 시작 비율 (0~1)

        // ── 속성 ─────────────────────────────────────────────────────
        /// <summary>파기 / 올리기.</summary>
        public BrushMode Mode => _mode;

        /// <summary>영향 반경 (m).</summary>
        public float Radius => _radius;

        /// <summary>중심에서의 변화량 (m, 양수).</summary>
        public float Depth => _depth;

        /// <summary>감쇠 시작 비율 (0~1).</summary>
        public float Falloff => _falloff;

        // ── 생성자 ───────────────────────────────────────────────────
        /// <summary>
        /// 입력값을 보정해 저장한다: 반경은 0 이상, 깊이는 절댓값, 감쇠는 0~1.
        /// 파기/올리기 방향은 depth 부호가 아니라 mode 로 정한다.
        /// </summary>
        public TerrainBrush(BrushMode mode, float radius, float depth, float falloff)
        {
            _mode = mode;
            _radius = Math.Max(radius, 0f);
            _depth = Math.Abs(depth);
            _falloff = Math.Min(Math.Max(falloff, 0f), 1f);
        }

        // ── 공개 함수 ────────────────────────────────────────────────
        /// <summary>
        /// 중심으로부터의 수평 거리(m)에 대한 고도 변화량(부호 포함)을 반환한다.
        /// 파기는 음수, 올리기는 양수. 반경 밖이면 0.
        /// </summary>
        public float GetHeightChange(float distance)
        {
            float change = _depth * GetWeight(distance);
            return _mode == BrushMode.Dig ? -change : change;
        }

        // ── 비공개 함수 ──────────────────────────────────────────────
        /// <summary>
        /// 거리(m)에 대한 감쇠 가중치(0~1). 반경 밖이면 0.
        /// 감쇠 시작 비율까지는 1, 그 뒤로 반경에서 0 이 되도록 smoothstep 으로 줄어든다.
        /// </summary>
        private float GetWeight(float distance)
        {
            if (_radius <= 0f || distance >= _radius) return 0f;
            if (distance < 0f) distance = 0f;

            float t = distance / _radius;               // 0(중심) ~ 1(경계)
            if (t <= _falloff) return 1f;

            float u = (t - _falloff) / (1f - _falloff); // 감쇠 구간 0~1 (여기 오면 falloff < 1)
            return 1f - u * u * (3f - 2f * u);          // 1 - smoothstep(u)
        }

        // ── 정적 함수 ────────────────────────────────────────────────
        /// <summary>기본 반경·깊이·감쇠로 브러시를 만든다.</summary>
        public static TerrainBrush CreateDefault(BrushMode mode)
        {
            return new TerrainBrush(mode, DEFAULT_RADIUS, DEFAULT_DEPTH, DEFAULT_FALLOFF);
        }
    }
}