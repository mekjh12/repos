using System.Collections.Generic;
using System.Linq;

namespace Physics
{
    /// <summary>
    /// # 입자 힘 등록소 (ParticleForceRegistry)
    /// 입자와 힘 발생기의 짝을 등록해 두고 매 스텝 힘을 준다
    ///
    /// ## 사용 순서
    /// 1. `AddParticle` 로 입자 등록
    /// 2. `AddForce` 로 힘 발생기 연결 (입자를 먼저 등록해야 한다)
    /// 3. 매 스텝 `UpdateForces` -> `Update`
    ///
    /// ## 속성 한눈에 보기
    /// - `ParticleForceCount` : 마지막 갱신에서 적용한 힘의 수
    /// - `ParticleCount` : 등록된 입자 수
    /// - `Particles` : 등록된 입자의 열거
    ///
    /// ---
    /// ! 슬롯이 가득 차면 가장 오래된 입자부터 밀려난다 (순환 슬롯)
    /// TODO: `PhysicsBody` 기준 힘 발생기로 합치면 이 클래스는 필요 없어진다
    /// </summary>
    public class ParticleForceRegistry
    {
        const int MAX_PARTICLE_COUNT = 1024;
        const int MAX_PARTICLE_FORCE_COUNT = 1024 * 3;
        int _nextParticle = 0;
        int _nextParticleForce = 0;
        Particle[] _particles;
        ParticleForceRegistration[] _particleForceRegistrations;
        int _particleForceCount = 0;
        int _particleCount = 0;

        /// <summary>마지막 갱신에서 적용한 힘의 수</summary>
        public int ParticleForceCount => _particleForceCount;

        /// <summary>등록된 입자 수</summary>
        public int ParticleCount => _particleCount;

        /// <summary>등록된 입자의 열거</summary>
        public IEnumerable<Particle> Particles => _particles.Where(p => p != null);

        /// <summary>
        /// 생성자
        /// </summary>
        public ParticleForceRegistry()
        {
            _particles = new Particle[MAX_PARTICLE_COUNT];
            _particleForceRegistrations = new ParticleForceRegistration[MAX_PARTICLE_FORCE_COUNT];
        }

        /// <summary>
        /// 입자를 추가한다.
        /// </summary>
        /// <param name="particle"></param>
        public void AddParticle(Particle particle)
        {
            particle.IsRegistered = true;

            // 입자를 지정할 위치가 비워있지 않으면 이전에 위치한 입자를 제거한다.
            if (_particles[_nextParticle] != null)
            {
                RemoveParticle(_nextParticle);
            }

            // 입자를 새로운 위치에 지정한다.
            _particles[_nextParticle] = particle;
            _particleCount++;
            _nextParticle = (_nextParticle + 1) % MAX_PARTICLE_COUNT;
        }

        /// <summary>
        /// 입자에 힘을 준다.
        /// </summary>
        /// <param name="particle"></param>
        /// <param name="fg"></param>
        public void AddForce(Particle particle, IParticleForceGenerator fg)
        {
            // 입자가 등록되어 있는지 검사한다.
            if (!particle.IsRegistered)
            {
                throw new System.Exception("입자에 힘을 주기 위해서는 입자를 먼저 등록해야 합니다.");
            }

            // 입자와 힘의 순서쌍을 만들어 등록한다.
            ParticleForceRegistration particleForceRegistration = new ParticleForceRegistration();
            particleForceRegistration.Particle = particle;
            particleForceRegistration.ForceGenerator = fg;
            _particleForceRegistrations[_nextParticleForce] = particleForceRegistration;
            particle.AddForceRegistration(_nextParticleForce); // 삭제를 위한 힘등록기를 입자가 가지고 있는다.

            _nextParticleForce = (_nextParticleForce + 1) % MAX_PARTICLE_FORCE_COUNT;
        }

        /// <summary>
        /// 입자를 제거한다.
        /// </summary>
        /// <param name="index"></param>
        protected void RemoveParticle(int index)
        {
            Particle particle = _particles[index];

            // 힘등록기에서 입자에 해당하는 힘을 모두 제거한다.
            foreach (int forceRegistration in _particles[index].Forces)
            {
                _particleForceRegistrations[forceRegistration] = null;
            }

            // 입자를 제거한다.
            _particles[index] = null;
        }

        public void Clear()
        {
            for (int i = 0; i < _particles.Length; i++)
            {
                _particles[i] = null;
            }

            for (int i = 0; i < _particleForceRegistrations.Length; i++)
            {
                _particleForceRegistrations[i] = null;
            }

            _particleCount = 0;
            _nextParticleForce = 0;
        }

        /// <summary>
        /// 힘을 업데이트한다.
        /// </summary>
        /// <param name="duration"></param>
        public void UpdateForces(float duration)
        {
            _particleForceCount = 0;

            // 입자에 힘을 준다.
            foreach (ParticleForceRegistration item in _particleForceRegistrations)
            {
                if (item == null) continue;
                Particle particle = item.Particle;
                IParticleForceGenerator fg = item.ForceGenerator;
                fg.UpdateForce(particle, duration);
                _particleForceCount++;
            }
        }

        /// <summary>
        /// 업데이트를 실행한다.
        /// </summary>
        /// <param name="duration"></param>
        public void Update(float duration)
        {
            _particleCount = 0;

            for (int i = 0; i < _particles.Length; i++)
            {
                Particle particle = _particles[i];
                if (particle == null) continue;
                particle.Integrate(duration);
                particle.Life -= duration;
                _particleCount++;

                // 입자의 수명이 다하면 제거한다.
                if (particle.Life < 0)
                {
                    RemoveParticle(i);
                }
            }
        }
    }
}