using OpenGL;
using ZetaExt;

namespace Physics
{
    /// <summary>
    /// # 불꽃 (Firework)
    /// 심지가 타는 동안 날다가 수명이 다하면 규칙에 따라 새 불꽃으로 터지는 입자
    ///
    /// ## 동작
    /// 1. `FireWorkRule.Create` 가 규칙에 맞춰 위치·속도·수명·감쇠를 정한다
    /// 2. `Update` 가 적분하고 `Life` 를 줄인다
    /// 3. `Life` 가 0보다 작아지면 `true` 를 돌려준다 -> 호출한 쪽이 페이로드를 만든다
    ///
    /// ## 속성 한눈에 보기
    /// > `Particle` 과 `PhysicsBody` 의 속성(`Position`, `Velocity`, `Life`, `LinearDamping` 등)은 그대로 쓴다
    ///
    /// - `Type` : 불꽃의 종류 번호. 0이면 쓰지 않는 불꽃
    /// </summary>
    public class Firework : Particle
    {
        /// <summary>
        /// ## 불꽃 규칙 (FireWorkRule)
        /// 불꽃 종류마다 심지의 지속 시간, 속도 범위, 터질 때 만들 입자를 정한다
        /// </summary>
        public struct FireWorkRule
        {
            /// <summary>
            /// ## 페이로드 (PayLoad)
            /// 심지가 다 타서 화약이 폭발하면 발생할 새로운 불꽃
            /// </summary>
            public struct PayLoad
            {
                /// <summary>
                /// 생성할 새로운 입자의 종류
                /// </summary>
                public uint Type;

                /// <summary>
                /// 페이로드의 입자의 개수
                /// </summary>
                public uint Count;

                /// <summary>
                /// 종류와 개수를 지정한다.
                /// </summary>
                /// <param name="type">생성할 입자의 종류</param>
                /// <param name="count">생성할 입자의 개수</param>
                public void Set(uint type, uint count)
                {
                    Type = type;
                    Count = count;
                }
            }

            /// <summary>
            /// 규칙이 적용되는 불꽃의 종류
            /// </summary>
            public uint Type;

            /// <summary>
            /// 심지의 최소 지속시간
            /// </summary>
            public float MinAge;

            /// <summary>
            /// 심지의 최대 지속시간
            /// </summary>
            public float MaxAge;

            /// <summary>
            /// 불꽃 입자의 최소 상대 속도
            /// </summary>
            public Vertex3f MinVelocity;

            /// <summary>
            /// 불꽃 입자의 최대 상대 속도
            /// </summary>
            public Vertex3f MaxVelocity;

            /// <summary>
            /// 불꽃의 댐핑 계수 (불꽃의 `LinearDamping` 으로 들어간다)
            /// </summary>
            public float Damping;

            /// <summary>
            /// 불꽃 종류에 대한 페이로드의 개수
            /// </summary>
            public int PayloadCount => Payloads == null ? 0 : Payloads.Length;

            /// <summary>
            /// 페이로드의 집합
            /// </summary>
            public PayLoad[] Payloads;

            public void Init(uint payloadCount)
            {
                Payloads = new PayLoad[payloadCount];
            }

            public void SetParameters(uint type, float minAge, float maxAge, Vertex3f minVelocity, Vertex3f maxVelocity, float damping)
            {
                Type = type;
                MinAge = minAge;
                MaxAge = maxAge;
                MinVelocity = minVelocity;
                MaxVelocity = maxVelocity;
                Damping = damping;
            }

            public void Create(Firework firework, Vertex3f start, Firework parent = null)
            {
                firework.Type = Type;
                firework.Life = Rand.Next(MinAge, MaxAge);
                Vertex3f vel = Vertex3f.Zero;
                if (parent != null)
                {
                    // The position and velocity are based on the parent.
                    firework.Position = parent.Position;
                    vel += parent.Velocity;
                }
                else
                {
                    firework.Position = start;
                }

                vel += Rand.NextVector3(MinVelocity, MaxVelocity);
                firework.Velocity = vel;

                firework.Mass = 1.0f;
                firework.LinearDamping = Damping;
                firework.Acceleration = new Vertex3f(0, 0, -1);
                firework.ClearAccumulator();
            }
        }

        uint _type;

        /// <summary>불꽃의 종류 번호. 0이면 쓰지 않는 불꽃</summary>
        public uint Type
        {
            get => _type;
            set => _type = value;
        }

        /// <summary>
        /// 적분하고 수명을 줄인다. 수명이 다했으면 true
        /// </summary>
        public bool Update(float duration)
        {
            Integrate(duration);
            Life -= duration;
            return (Life < 0.0f);
        }
    }
}