using System;

namespace Characters
{
    /// <summary>
    /// # 캐릭터 수치 (CharacterStats)
    /// 체력과 에너지. 값만 가지고 0 ~ 최대 사이로 자른다
    ///
    /// ---
    /// > 시간에 따른 변화(달리면 에너지 감소 등)는 여기서 하지 않는다. 게임 규칙 쪽이 이 값을 바꾼다
    /// TODO: 쓰임이 생기면 항목을 늘린다 (배고픔 등)
    /// </summary>
    public class CharacterStats
    {
        float _maxHealth;       // 체력 최대
        float _health;          // 체력 현재
        float _maxEnergy;       // 에너지 최대
        float _energy;          // 에너지 현재

        /// <summary>체력 최대. 0 이상. 줄이면 현재 체력도 따라 줄어든다.</summary>
        public float MaxHealth
        {
            get => _maxHealth;
            set { _maxHealth = Math.Max(0.0f, value); _health = Math.Min(_health, _maxHealth); }
        }

        /// <summary>체력 현재. 0 ~ `MaxHealth` 로 잘린다.</summary>
        public float Health
        {
            get => _health;
            set => _health = Math.Max(0.0f, Math.Min(value, _maxHealth));
        }

        /// <summary>에너지 최대. 0 이상. 줄이면 현재 에너지도 따라 줄어든다.</summary>
        public float MaxEnergy
        {
            get => _maxEnergy;
            set { _maxEnergy = Math.Max(0.0f, value); _energy = Math.Min(_energy, _maxEnergy); }
        }

        /// <summary>에너지 현재. 0 ~ `MaxEnergy` 로 잘린다.</summary>
        public float Energy
        {
            get => _energy;
            set => _energy = Math.Max(0.0f, Math.Min(value, _maxEnergy));
        }

        /// <summary>체력이 0 인가</summary>
        public bool IsDead => _health <= 0.0f;

        /// <summary>
        /// 생성자. 현재 값은 최대값으로 시작한다.
        /// </summary>
        public CharacterStats(float maxHealth, float maxEnergy)
        {
            _maxHealth = Math.Max(0.0f, maxHealth);
            _maxEnergy = Math.Max(0.0f, maxEnergy);
            _health = _maxHealth;
            _energy = _maxEnergy;
        }
    }
}