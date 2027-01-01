using OpenGL;
using System;
using System.Collections.Generic;
using Structures;

namespace Landscape
{
    /// <summary>
    /// # 물결과 물방울 (RiverSplashes)
    /// 물에 들어간 캐릭터가 일으키는 둥근 물결과 튀는 물방울을 움직이고 그린다 (`RiverSplash.vert`, `RiverSplash.frag`)
    ///
    /// | 언제 | 무엇이 |
    /// |---|---|
    /// | 걸을 때 | 한 걸음(`STEP`)마다 물결 하나. 얕고 빠를수록 물방울이 튄다 |
    /// | 서 있을 때 | 천천히 퍼지는 옅은 물결 |
    /// | 떨어질 때 | 떨어진 빠르기만큼 큰 물결과 많은 물방울 |
    ///
    /// - 물결은 강의 흐름을 따라 떠내려가며 퍼지고 옅어진다
    /// - 몸의 뒤로 갈라지는 거품은 `RiverWakes` 가 그린다
    /// > 개수에 상한이 있다. 넘치면 가장 오래된 것을 지운다
    /// </summary>
    internal sealed class RiverSplashes : IDisposable
    {
        private const int FLOATS = 8;                       // 하나의 float 수: 자리 3, 크기, 종류, 세기, 퍼진 반지름 또는 늘어난 정도, 물결의 폭
        private const int MAX_RINGS = 64;                   // 물결의 최대 수
        private const int MAX_DROPS = 260;                  // 물방울의 최대 수
        private const float MIN_DEPTH = 0.03f;              // 이보다 얕으면 물결이 생기지 않는다 (m)
        private const float STEP = 0.55f;                   // 물결이 하나 생기는 걸음 (m)
        private const float REST = 1.1f;                    // 서 있을 때 물결이 생기는 간격 (초)
        private const float SPREAD_SPEED = 0.75f;           // 물결이 퍼지는 빠르기 (m/s)
        private const float RING_LIFE = 1.9f;               // 물결이 사라지는 시간 (초)
        private const float SPLASH_FALL = 1.5f;             // 이보다 빨리 떨어져 물에 닿으면 물보라가 인다 (m/s)
        private const float GRAVITY = 9.8f;                 // 물방울이 떨어지는 가속도 (m/s²)

        /// <summary>퍼지는 물결 하나</summary>
        private struct Ring
        {
            public Vertex3f Place;      // 가운데와 수면의 높이 (월드)
            public Vertex2f Flow;       // 강의 흐름 (m/s)
            public float Age;           // 생긴 뒤 지난 시간 (초)
            public float Start;         // 처음 반지름 (m)
            public float Strength;      // 세기 (0 ~ 1)
        }

        /// <summary>튀는 물방울 하나</summary>
        private struct Drop
        {
            public Vertex3f Place;      // 자리 (월드)
            public Vertex3f Velocity;   // 속도 (m/s)
            public float Level;         // 떨어질 수면의 높이 (m)
            public float Size;          // 반지름 (m)
        }

        /// <summary>물에 들어온 캐릭터 하나</summary>
        private sealed class Wader
        {
            public float Walked;        // 마지막 물결 뒤에 걸은 거리 (m)
            public float Rested;        // 마지막 물결 뒤에 지난 시간 (초)
            public float Travel;        // 물을 가른 거리 (m)
            public float FallSpeed;     // 물에 닿기 직전의 떨어지는 빠르기 (m/s)
            public bool IsWet;          // 지난 프레임에 물속에 있었는가
        }

        private readonly RiverSplashShader _shader;         // 물결과 물방울 셰이더
        private readonly uint _vao;                         // 꼭짓점 배열
        private readonly uint _buffer;                      // 물결과 물방울의 버퍼
        private readonly List<Ring> _rings = new List<Ring>();          // 물결. 오래된 것이 앞이다
        private readonly List<Drop> _drops = new List<Drop>();          // 물방울. 오래된 것이 앞이다
        private readonly List<float> _instances = new List<float>();    // 올릴 것 (재사용)
        private readonly Dictionary<int, Wader> _waders = new Dictionary<int, Wader>();     // 캐릭터의 번호 -> 상태
        private readonly Random _random = new Random(7);    // 물방울의 난수

        /// <summary>그릴 물결과 물방울의 수</summary>
        public int Count => _rings.Count + _drops.Count;

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        public RiverSplashes(string projectPath)
        {
            const int STRIDE = FLOATS * sizeof(float);
            _shader = new RiverSplashShader(projectPath);
            _vao = Gl.GenVertexArray();
            _buffer = Gl.GenBuffer();
            Gl.BindVertexArray(_vao);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _buffer);
            for (uint i = 0; i < 2; i++)
            {
                Gl.VertexAttribPointer(i, 4, VertexAttribType.Float, false, STRIDE, (IntPtr)(i * 4 * sizeof(float)));
                Gl.EnableVertexAttribArray(i);
                Gl.VertexAttribDivisor(i, 1);
            }
            Gl.BindVertexArray(0);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);
        }

        /// <summary>캐릭터 하나가 물에 닿은 것을 알린다. 강 둘레에 있는 동안 매 프레임 부른다. 물속에 있으면 true.</summary>
        /// <param name="id">캐릭터의 번호</param>
        /// <param name="foot">발의 자리 (월드)</param>
        /// <param name="velocity">속도 (m/s)</param>
        /// <param name="radius">몸의 반지름 (m)</param>
        /// <param name="level">수면의 높이 (m)</param>
        /// <param name="flow">강의 흐름 (m/s)</param>
        /// <param name="duration">지난 시간 (초)</param>
        /// <param name="stream">몸에서 본 물의 흐름 (m/s). 물살을 그릴 때 쓴다</param>
        /// <param name="travel">지금까지 물을 가른 거리 (m). `RiverWakes` 의 무늬가 이어지는 거리마다 처음으로 돌아간다</param>
        public bool Touch(int id, Vertex3f foot, Vertex3f velocity, float radius, float level, Vertex2f flow, float duration, out Vertex2f stream, out float travel)
        {
            const float TRAVEL_RANGE = 32.0f;       // 무늬가 이어지는 거리 (m). RiverWake.frag 의 0.6 과 1.5 를 곱해 PATTERN_SIZE 로 나누면 모두 정수이다
            const float FOAM_DEPTH = 0.4f;          // 이보다 얕으면 몸의 물살이 옅다 (m)
            const float FOAM = 0.55f;               // 바위에 견준 몸의 물살의 세기

            if (!_waders.TryGetValue(id, out Wader wader)) _waders.Add(id, wader = new Wader());
            float depth = level - foot.z, speed = (float)Math.Sqrt(velocity.x * velocity.x + velocity.y * velocity.y);
            if (depth < MIN_DEPTH)
            {
                stream = new Vertex2f();
                travel = 0.0f;
                wader.IsWet = false;
                wader.FallSpeed = -velocity.z;
                return false;
            }

            Vertex3f place = new Vertex3f(foot.x, foot.y, level);
            float fall = Math.Max(wader.FallSpeed, -velocity.z);
            wader.FallSpeed = 0.0f;
            if (!wader.IsWet && fall > SPLASH_FALL) Splash(place, flow, radius, fall);
            wader.IsWet = true;

            wader.Walked += speed * duration;
            wader.Rested += duration;
            if (wader.Walked >= STEP)
            {
                float force = Math.Min(1.0f, speed / 2.5f);
                AddRing(place, flow, radius * 0.7f, 0.35f + 0.50f * force);
                if (depth < 0.7f && speed > 1.2f) AddDrops(place, velocity * 0.7f, radius, 3 + (int)(7.0f * force), 0.6f + 1.3f * force);
                wader.Walked %= STEP;
                wader.Rested = 0.0f;
            }
            else if (wader.Rested >= REST)
            {
                AddRing(place, flow, radius, 0.28f);
                wader.Rested = 0.0f;
            }

            float share = FOAM * Math.Min(1.0f, depth / FOAM_DEPTH);
            stream = new Vertex2f((flow.x - velocity.x) * share, (flow.y - velocity.y) * share);
            wader.Travel = (wader.Travel + (float)Math.Sqrt(stream.x * stream.x + stream.y * stream.y) * duration) % TRAVEL_RANGE;
            travel = wader.Travel;
            return true;
        }

        /// <summary>강에서 멀어진 캐릭터를 잊는다.</summary>
        public void Forget(int id) => _waders.Remove(id);

        /// <summary>물결을 퍼뜨리고 물방울을 떨어뜨린다. 매 프레임 부른다.</summary>
        /// <param name="duration">지난 시간 (초)</param>
        public void Advance(float duration)
        {
            for (int i = _drops.Count - 1; i >= 0; i--)
            {
                Drop drop = _drops[i];
                drop.Velocity = new Vertex3f(drop.Velocity.x, drop.Velocity.y, drop.Velocity.z - GRAVITY * duration);
                drop.Place = drop.Place + drop.Velocity * duration;
                if (drop.Place.z > drop.Level || drop.Velocity.z > 0.0f) _drops[i] = drop;
                else _drops.RemoveAt(i);
            }
            for (int i = _rings.Count - 1; i >= 0; i--)
            {
                Ring ring = _rings[i];
                ring.Age += duration;
                ring.Place = new Vertex3f(ring.Place.x + ring.Flow.x * duration, ring.Place.y + ring.Flow.y * duration, ring.Place.z);
                if (ring.Age < RING_LIFE) _rings[i] = ring;
                else _rings.RemoveAt(i);
            }
        }

        /// <summary>물결과 물방울을 그린다. 수면 위에 알파로 덮으므로 수면 뒤에 부른다.</summary>
        /// <param name="depth">G-버퍼의 선형 깊이 텍스처</param>
        /// <param name="airLut">공기의 색 표 (`SkyLutShader.AirTexture`)</param>
        /// <param name="width">화면 너비 (픽셀)</param>
        /// <param name="height">화면 높이 (픽셀)</param>
        public void Render(uint depth, uint airLut, int width, int height)
        {
            if (Count == 0) return;

            FillInstances();
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _buffer);
            StructureInstanceBuffer.SetData(BufferTarget.ArrayBuffer, _instances.ToArray(), _instances.Count * sizeof(float), BufferUsage.StreamDraw);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);

            _shader.Bind();
            _shader.LoadFrame(depth, airLut, width, height);
            Gl.BindVertexArray(_vao);
            Gl.DrawArraysInstanced(PrimitiveType.TriangleStrip, 0, 4, _instances.Count / FLOATS);
            _shader.Unbind();
        }

        /// <summary>GL 자원을 해제한다.</summary>
        public void Dispose()
        {
            _shader.Dispose();
            Gl.DeleteVertexArrays(_vao);
            Gl.DeleteBuffers(_buffer);
        }

        /// <summary>셰이더에 넘길 값을 늘어놓는다. 물결이 앞, 물방울이 뒤이다.</summary>
        private void FillInstances()
        {
            _instances.Clear();
            for (int i = 0; i < _rings.Count; i++)
            {
                Ring ring = _rings[i];
                float t = ring.Age / RING_LIFE, reach = ring.Start + SPREAD_SPEED * ring.Age, width = 0.16f + 0.10f * t;       // 퍼질수록 물결의 폭이 넓어진다
                Add(ring.Place, reach + width * 2.2f, 0.0f, ring.Strength * Math.Min(1.0f, ring.Age * 8.0f) * (1.0f - t) * (1.0f - t), reach, width);
            }
            for (int i = 0; i < _drops.Count; i++)
            {
                Drop drop = _drops[i];
                Add(drop.Place, drop.Size, 1.0f, 0.85f, 1.0f + Math.Min(1.8f, Math.Abs(drop.Velocity.z) * 0.45f), 0.0f);        // 빠를수록 위아래로 길다
            }
        }

        private void Add(Vertex3f place, float size, float kind, float strength, float shape, float width)
        {
            _instances.Add(place.x);
            _instances.Add(place.y);
            _instances.Add(place.z);
            _instances.Add(size);
            _instances.Add(kind);
            _instances.Add(strength);
            _instances.Add(shape);
            _instances.Add(width);
        }

        /// <summary>물에 떨어질 때의 물보라</summary>
        /// <param name="fall">떨어진 빠르기 (m/s)</param>
        private void Splash(Vertex3f place, Vertex2f flow, float radius, float fall)
        {
            float force = Math.Min(1.0f, (fall - SPLASH_FALL) / 6.0f);
            AddRing(place, flow, radius, 0.7f + 0.3f * force);
            AddRing(place, flow, radius * 2.2f, 0.5f + 0.5f * force);
            AddDrops(place, new Vertex3f(), radius * 1.3f, 24 + (int)(90.0f * force), 1.5f + 2.3f * force);
        }

        private void AddRing(Vertex3f place, Vertex2f flow, float start, float strength)
        {
            if (_rings.Count >= MAX_RINGS) _rings.RemoveAt(0);
            _rings.Add(new Ring { Place = place, Flow = flow, Start = start, Strength = strength });
        }

        /// <summary>몸의 둘레에서 물방울을 튀긴다.</summary>
        /// <param name="carry">몸이 끌고 가는 속도 (m/s)</param>
        /// <param name="lift">위로 튀는 빠르기 (m/s)</param>
        private void AddDrops(Vertex3f place, Vertex3f carry, float radius, int count, float lift)
        {
            for (int i = 0; i < count; i++)
            {
                double angle = _random.NextDouble() * Math.PI * 2.0;
                float c = (float)Math.Cos(angle), s = (float)Math.Sin(angle), power = 0.3f + 0.9f * (float)_random.NextDouble();
                if (_drops.Count >= MAX_DROPS) _drops.RemoveAt(0);
                _drops.Add(new Drop
                {
                    Place = new Vertex3f(place.x + c * radius, place.y + s * radius, place.z + 0.01f),
                    Velocity = new Vertex3f(carry.x + c * lift * power * 0.45f, carry.y + s * lift * power * 0.45f, lift * power),
                    Level = place.z,
                    Size = 0.012f + 0.030f * (float)(_random.NextDouble() * _random.NextDouble())
                });
            }
        }
    }
}
