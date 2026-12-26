using Common;
using OpenGL;
using System;

namespace Terrain.Grass
{
    /// <summary>
    /// # 풀밭의 땅 (GrassGround)
    /// 어디가 풀밭인가와 풀밭의 색을 UBO 하나로 넘긴다. GLSL 은 `inc_grass_density.glsl` 의 `GrassGroundBlock`
    /// - 가까운 땅과 중거리 땅이 풀밭 색을 칠하고, 포기를 심는 셰이더(`plant_place.comp`)가 같은 밀도로 심는다
    /// - 같은 값을 읽어야 풀이 나는 곳과 풀밭 색이 어긋나지 않으므로 유니폼을 따로 두지 않는다
    ///
    /// ## std140 배치 (vec4 x 5)
    /// | 번호 | 내용 |
    /// |---|---|
    /// | 0 | 고도 레이어 0 ~ 3 의 밀도 |
    /// | 1 | x 레이어 4 의 밀도, y 가장 낮은 고도, z 경사 시프트, w 강변에서 빼는 정도 |
    /// | 2 | x 소로 위에 남는 비율, y 군락의 주파수, z 군락의 세기, w 길과 물의 경계를 흔드는 거리 |
    /// | 3 | rgb 풀밭의 색, a 칠하는 세기 |
    /// | 4 | x 칠을 빼기 시작하는 거리, y 칠이 없어지는 거리 |
    /// > 값이 바뀐 프레임에만 올린다
    /// </summary>
    public sealed class GrassGround : IDisposable
    {
        private const int FLOAT_COUNT = 20;             // UBO 의 float 수
        private const uint BYTE_COUNT = FLOAT_COUNT * sizeof(float);        // UBO 의 바이트 수

        private readonly float[] _data = new float[FLOAT_COUNT];    // 올릴 내용
        private uint _buffer;                           // UBO
        private bool _isDirty = true;                   // 올린 뒤에 값이 바뀌었는가

        /// <summary>고도 레이어 0 ~ 4 의 풀 밀도 (0 ~ 1)</summary>
        public float[] LayerWeights { get; set; } = { 1.0f, 1.0f, 1.0f, 0.5f, 0.0f };

        /// <summary>이 고도보다 낮으면 바다로 보고 풀이 나지 않는다 (m)</summary>
        public float MinZ { get; set; } = 1.5f;

        /// <summary>경사에서 풀이 줄어드는 자리를 옮긴다. 0 보다 크면 더 완만한 곳부터 줄어든다</summary>
        public float SlopeShift { get; set; } = 0.0f;

        /// <summary>길과 물의 경계를 흔드는 거리 (m)</summary>
        public float FeatureJitter { get; set; } = 0.8f;

        /// <summary>강변에서 풀을 빼는 정도 (0 ~ 1)</summary>
        public float BankClear { get; set; } = 1.0f;

        /// <summary>소로 위에 남는 풀의 비율 (0 ~ 1)</summary>
        public float PathKeep { get; set; } = 0.0f;

        /// <summary>군락 무늬의 주파수 (1/m)</summary>
        public float ClumpScale { get; set; } = 0.08f;

        /// <summary>군락 무늬의 세기 (0 = 고르다)</summary>
        public float ClumpStrength { get; set; } = 0.7f;

        /// <summary>풀밭의 색</summary>
        public Vertex3f Color { get; set; } = new Vertex3f(0.17f, 0.27f, 0.06f);

        /// <summary>풀밭의 색을 칠하는 세기 (0 = 칠하지 않는다)</summary>
        public float Strength { get; set; } = 1.0f;

        /// <summary>칠을 빼기 시작하는 거리 (m)</summary>
        public float FadeStart { get; set; } = 800.0f;

        /// <summary>칠이 없어지는 거리 (m)</summary>
        public float FadeEnd { get; set; } = 2000.0f;

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        public GrassGround()
        {
            _buffer = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.UniformBuffer, _buffer);
            Gl.BufferData(BufferTarget.UniformBuffer, BYTE_COUNT, _data, BufferUsage.DynamicDraw);
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
        }

        /// <summary>바뀐 값을 올리고 묶는다. 지형과 풀을 그리기 전에 프레임마다 부른다.</summary>
        public void Bind()
        {
            for (int i = 0; i < 5; i++) Set(i, LayerWeights != null && i < LayerWeights.Length ? LayerWeights[i] : 1.0f);
            Set(5, MinZ);
            Set(6, SlopeShift);
            Set(7, BankClear);
            Set(8, PathKeep);
            Set(9, ClumpScale);
            Set(10, ClumpStrength);
            Set(11, FeatureJitter);
            Set(12, Color.x);
            Set(13, Color.y);
            Set(14, Color.z);
            Set(15, Strength);
            Set(16, FadeStart);
            Set(17, Math.Max(FadeEnd, FadeStart + 1.0f));      // smoothstep 의 구간이 0 이 되지 않게

            if (_isDirty)
            {
                Gl.BindBuffer(BufferTarget.UniformBuffer, _buffer);
                Gl.BufferSubData(BufferTarget.UniformBuffer, IntPtr.Zero, BYTE_COUNT, _data);
                Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
                _isDirty = false;
            }
            Gl.BindBufferBase(BufferTarget.UniformBuffer, UboBindings.Grass, _buffer);
        }

        public void Dispose()
        {
            if (_buffer != 0) Gl.DeleteBuffers(_buffer);
            _buffer = 0;
        }

        private void Set(int index, float value)
        {
            if (_data[index] == value) return;

            _data[index] = value;
            _isDirty = true;
        }
    }
}