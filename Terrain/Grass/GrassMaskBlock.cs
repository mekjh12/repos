using OpenGL;
using System;

namespace Terrain.Grass
{
    /// <summary>
    /// 풀 밀도 파라미터 UBO (GLSL : inc_grass_density.glsl 의 GrassMaskBlock).
    /// <para>
    /// 풀잎 컴퓨트(grass_gen.comp), 풀잎 프래그먼트(grass.frag),
    /// near·mid 지형 프래그먼트(terrain_near.frag, terrain_mid.frag)가 같은 블록을 읽는다.
    /// 두 곳이 같은 밀도를 계산해야 풀잎과 풀밭 지면색이 어긋나지 않으므로 개별 유니폼 대신 UBO 하나로 넘긴다.
    /// </para>
    /// <para>
    /// std140 레이아웃 (vec4 × 6 = 96B)
    ///   [0] 레이어 0~3 밀도
    ///   [1] x 레이어4 밀도, y 최소 고도, z 경사 시프트, w 강변 제거 강도
    ///   [2] x 소로 위 비율, y 군락 주파수, z 군락 강도, w 피처 경계 지터
    ///   [3] rgb 풀밭 지면색, a 근거리 지면 칠 강도
    ///   [4] x 풀잎 최대 거리, y 높이 축소 시작 비율, z 원거리 지면 칠 강도, w 지면 칠 on/off
    ///   [5] x 지면 칠 페이드 시작 거리, y 페이드 끝 거리, zw 거리 기준 중심 xy (캐릭터)
    /// </para>
    /// <para>
    /// ※ binding 은 UBO 공간이다. terrain_mid.frag 의 SSBO binding 5 와는 별개라 충돌하지 않는다.
    /// </para>
    /// <para>
    /// ※ 업로드는 값이 바뀐 프레임에만 한다 (BufferSubData 는 GPU 가 읽는 중이면 CPU 를 세울 수 있다).
    /// </para>
    /// </summary>
    public class GrassMaskBlock : IDisposable
    {
        /// <summary>UBO 바인딩 번호. inc_grass_density.glsl 의 binding 과 같아야 한다.</summary>
        public const int BINDING = 5;

        private const int FLOATS = 24;
        private const uint BYTES = FLOATS * sizeof(float);

        private readonly float[] _data = new float[FLOATS];
        private uint _ubo;
        private bool _dirty = true;

        public GrassMaskBlock()
        {
            _ubo = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.UniformBuffer, _ubo);
            Gl.BufferData(BufferTarget.UniformBuffer, BYTES, _data, BufferUsage.DynamicDraw);
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
        }

        // ── 값 설정 (바뀐 경우에만 dirty) ────────────────────────────
        private void Put(int i, float v)
        {
            if (_data[i] != v) { _data[i] = v; _dirty = true; }
        }

        /// <summary>밀도 마스크.</summary>
        public void SetMask(float[] layerWeights, float minZ, float slopeShift, float bankClear,
                            float pathKeep, float clumpScale, float clumpStrength, float featureJitter)
        {
            for (int i = 0; i < 5; i++)
            {
                float w = layerWeights != null && i < layerWeights.Length ? layerWeights[i] : 1f;
                Put(i < 4 ? i : 4, w);              // 0~3 → [0], 4 → [1].x
            }
            Put(5, minZ);
            Put(6, slopeShift);
            Put(7, bankClear);

            Put(8, pathKeep);
            Put(9, clumpScale);
            Put(10, clumpStrength);
            Put(11, featureJitter);
        }

        /// <summary>풀밭 지면색.</summary>
        /// <param name="enabled">지면 칠 on/off</param>
        /// <param name="r">풀밭 지면색 R (선형)</param>
        /// <param name="g">풀밭 지면색 G</param>
        /// <param name="b">풀밭 지면색 B</param>
        /// <param name="nearStrength">풀잎이 있는 거리에서의 칠 강도 (풀잎 사이 빈틈 채움)</param>
        /// <param name="farStrength">풀잎이 사라진 뒤의 칠 강도</param>
        /// <param name="maxDistance">풀잎 최대 거리 (GrassRenderer.MaxDistance)</param>
        /// <param name="shrinkStart">높이 축소 시작 비율 (GrassRenderer.ShrinkStart)</param>
        /// <param name="fadeStart">이 거리(m)부터 지면 칠을 빼기 시작</param>
        /// <param name="fadeEnd">이 거리(m)에서 지면 칠이 완전히 빠짐</param>
        public void SetGround(bool enabled, float r, float g, float b,
                              float nearStrength, float farStrength,
                              float maxDistance, float shrinkStart,
                              float fadeStart, float fadeEnd)
        {
            Put(12, r);
            Put(13, g);
            Put(14, b);
            Put(15, nearStrength);

            Put(16, maxDistance);
            Put(17, shrinkStart);
            Put(18, farStrength);
            Put(19, enabled ? 1f : 0f);

            Put(20, fadeStart);
            Put(21, Math.Max(fadeEnd, fadeStart + 1f));   // smoothstep 구간이 0 이 되지 않게
        }

        /// <summary>풀 거리 기준 중심 (캐릭터 xy). 풀잎과 풀밭 지면색이 같은 거리를 쓰게 한다.</summary>
        public void SetCenter(float x, float y)
        {
            Put(22, x);
            Put(23, y);
        }

        /// <summary>바뀐 값이 있으면 업로드.</summary>
        public void Upload()
        {
            if (!_dirty) return;
            Gl.BindBuffer(BufferTarget.UniformBuffer, _ubo);
            Gl.BufferSubData(BufferTarget.UniformBuffer, IntPtr.Zero, BYTES, _data);
            Gl.BindBuffer(BufferTarget.UniformBuffer, 0);
            _dirty = false;
        }

        /// <summary>바인딩 포인트에 연결.</summary>
        public void Bind() => Gl.BindBufferBase(BufferTarget.UniformBuffer, BINDING, _ubo);

        public void Dispose()
        {
            if (_ubo != 0) Gl.DeleteBuffers(_ubo);
            _ubo = 0;
        }
    }
}