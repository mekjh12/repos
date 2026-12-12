using OpenGL;
using System.Collections.Generic;
using ZetaExt;

namespace Physics
{
    /// <summary>
    /// # 탄도 (Ballistic)
    /// 총알·대포알·불덩이·레이저 같은 입자를 만들고 갱신한다
    ///
    /// ## 속성 한눈에 보기
    /// - `Particles` : 현재 날아가고 있는 입자 목록 (읽기 전용)
    ///
    /// ---
    /// > 수명이 다한 입자는 `Update` 에서 제거한다
    /// </summary>
    public class Ballistic
    {
        /// <summary>
        /// 슛팅 종류
        /// </summary>
        public enum ShotType
        {
            UNUSED = 0,
            PISTOL,
            ARTILLERY,
            LASER,
            FIREBALL,
        };

        readonly List<Particle> _particles = new List<Particle>();

        /// <summary>현재 날아가고 있는 입자 목록</summary>
        public IReadOnlyList<Particle> Particles => _particles;

        public void AddParticle(ShotType shotType, Vertex3f position, Vertex3f direction)
        {
            Particle particle = CreateParticle(shotType, position, direction);
            _particles.Add(particle);
        }

        private Particle CreateParticle(ShotType shotType, Vertex3f position, Vertex3f direction)
        {
            Particle particle = new Particle();
            particle.ClearAccumulator();
            particle.Position = position;

            switch (shotType)
            {
                case ShotType.PISTOL:
                    particle.Mass = 2.0f;
                    particle.Velocity = direction * 35.0f; // 35m/s
                    particle.Acceleration = -Vertex3f.UnitZ;
                    particle.LinearDamping = 0.99f;
                    particle.Life = 10.0f;
                    break;
                case ShotType.ARTILLERY:
                    particle.Mass = 200.0f;
                    particle.Velocity = direction * 50.0f;
                    particle.Acceleration = -Vertex3f.UnitZ * 20.0f;
                    particle.LinearDamping = 0.99f;
                    particle.Life = 10.0f;
                    break;
                case ShotType.FIREBALL:
                    particle.Mass = 1.0f;
                    particle.Velocity = direction * 10.0f;
                    particle.Acceleration = Vertex3f.UnitZ * 0.6f;
                    particle.LinearDamping = 0.9f;
                    particle.Life = 10.0f;
                    break;
                case ShotType.LASER:
                    particle.Mass = 0.1f;
                    particle.Velocity = direction * 100.0f;
                    particle.Acceleration = Vertex3f.Zero;
                    particle.LinearDamping = 0.99f;
                    particle.Life = 10.0f;
                    break;
                default:
                    particle.Life = 0.0f;
                    break;
            }

            return particle;
        }

        public void Update(float duration)
        {
            foreach (Particle particle in _particles)
            {
                particle.Integrate(duration);
                particle.Life -= duration;
            }

            // 수명이 다한 입자는 제거한다.
            _particles.RemoveAll(p => p.Life < 0.0f);
        }
    }
}