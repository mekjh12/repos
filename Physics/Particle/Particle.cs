using OpenGL;
using System;
using System.Collections.Generic;
using ZetaExt;

namespace Physics
{
    public class Particle
    {
        static int GUID = 0;

        protected Vertex3f _position = Vertex3f.Zero;
        protected Vertex3f _velocity = Vertex3f.Zero;
        protected Vertex3f _acceleration = Vertex3f.Zero;
        protected Vertex3f _forceAccum = Vertex3f.Zero;
        protected Vertex3f _color = Vertex3f.Zero;
        protected float _inverseMass = 1.0f;
        protected float _damping = 0.99f;
        protected float _life = float.MaxValue;
        protected List<int> _forceRegistrations = new List<int>();
        int _guid;
        bool _isRegisty = false;
        float _halfSize = 0.1f;

        public int Guid => _guid;
        public List<int> Forces => _forceRegistrations;

        public float HalfSize { get => _halfSize; set => _halfSize = value; }
        public bool IsRegisty { get => _isRegisty; set => _isRegisty = value; }
        public float Life { get => _life; set => _life = value; }
        public Vertex3f Color { get => _color; set => _color = value; }
        public Vertex3f Position { get => _position; set => _position = value; }
        public Vertex3f Velocity { get => _velocity; set => _velocity = value; }
        public Vertex3f Acceleration { get => _acceleration; set => _acceleration = value; }
        public float Damping { get => _damping; set => _damping = value; }
        public float InverseMass { get => _inverseMass; set => _inverseMass = value; }

        /// <summary>
        /// 질량. 무한 질량은 역질량 0으로 표현한다.
        /// </summary>
        public float Mass
        {
            get => _inverseMass <= 0.0f ? float.MaxValue : 1.0f / _inverseMass;
            set => _inverseMass = (value <= 0.0f || value == float.MaxValue) ? 0.0f : 1.0f / value;
        }

        public bool HasFiniteMass => _inverseMass > 0.0f;

        public Particle()
        {
            _guid = ++GUID;
            _color = Rand.NextColor3f;
        }

        public void Integrate(float duration)
        {
            if (_inverseMass <= 0.0f) return;
            Assert.Notify(duration > 0.0f);

            _position += _velocity * duration;

            Vertex3f resultingAcc = _acceleration + _forceAccum * _inverseMass;
            _velocity += resultingAcc * duration;
            _velocity *= Math.Pow(_damping, duration);

            ClearAccumulator();
        }

        public void ClearAccumulator() => _forceAccum = Vertex3f.Zero;

        public void AddForce(Vertex3f force) => _forceAccum += force;

        public void AddForceRegistration(int index) => _forceRegistrations.Add(index);
    }
}