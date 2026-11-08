using OpenGL;
using System;

namespace Foliage
{
    /// <summary>
    /// GPU Instanced 나무 렌더러.
    /// - TreeMeshBuilder2 의 VAO/VBO를 그대로 사용 (메쉬는 공유, 한 번만 GPU 업로드)
    /// - 인스턴스마다 iModelMatrix(mat4) + iWindOffset(vec2) 를 별도 VBO에 올림
    /// - glDrawElementsInstanced 로 드로우콜 1회
    ///
    /// 사용:
    ///   var renderer = new TreeInstanceRenderer(treeMesh);
    ///   renderer.PlaceGrid(columns: 10, rows: 10, spacing: 5f);   // 100그루 격자
    ///   renderer.Upload();
    ///
    ///   // RenderFrame
    ///   _treeShader2.Bind();
    ///   _treeShader2.UploadVP(camera.VPMatrix);     // MVP가 아닌 VP(View*Proj)
    ///   _treeShader2.UploadTime(seconds);
    ///   _treeShader2.UploadWind(1f, 0f, 0.5f);
    ///   _treeShader2.UploadSunDir(_sunLight.Direction);
    ///   _treeShader2.UploadTreeHeight(TreeMeshBuilder2.TREE_HEIGHT);
    ///   renderer.Draw(_treeShader2);
    ///   _treeShader2.Unbind();
    /// </summary>
    public class TreeInstanceRenderer : IDisposable
    {
        // ── 참조 ────────────────────────────────────────────────────
        private readonly TreeMeshBuilder2 _mesh;

        // ── 인스턴스 VBO (loc 7~11) ──────────────────────────────────
        // layout(location=7~10) : iModelMatrix  mat4  (vec4 × 4)
        // layout(location=11)   : iWindOffset   vec2  (x=시간위상, y=세기스케일)
        private uint _instanceVbo;

        // ── 인스턴스 데이터 (CPU) ────────────────────────────────────
        // 한 인스턴스 = 4×4(모델행렬) + 2(바람) = 18 floats
        private const int INST_FLOATS = 18;
        private float[] _instanceData;
        public int InstanceCount { get; private set; }

        private readonly Random _rng;

        public TreeInstanceRenderer(TreeMeshBuilder2 mesh, int seed = 1234)
        {
            _mesh = mesh;
            _rng = new Random(seed);
        }

        // ── 격자 배치 ────────────────────────────────────────────────
        /// <summary>columns × rows 격자, 중앙이 원점 근처. 각 나무는 살짝 랜덤 오프셋.</summary>
        public void PlaceGrid(int columns, int rows, float spacing)
        {
            InstanceCount = columns * rows;
            _instanceData = new float[InstanceCount * INST_FLOATS];

            float startX = -(columns - 1) * spacing * 0.5f;
            float startY = -(rows - 1) * spacing * 0.5f;

            int idx = 0;
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < columns; c++)
                {
                    float x = startX + c * spacing + RandOffset(spacing * 0.3f);
                    float y = startY + r * spacing + RandOffset(spacing * 0.3f);
                    float yaw = (float)(_rng.NextDouble() * Math.PI * 2.0);   // Y축 회전
                    float scale = (float)(_rng.NextDouble() * 0.3f + 0.85f);  // 0.85~1.15

                    WriteInstance(_instanceData, ref idx, x, y, yaw, scale);
                }
            }
        }

        // ── 랜덤 산포 ────────────────────────────────────────────────
        /// <summary>반경 radius 안에 랜덤 배치.</summary>
        public void PlaceRandom(int count, float radius)
        {
            InstanceCount = count;
            _instanceData = new float[InstanceCount * INST_FLOATS];

            int idx = 0;
            for (int i = 0; i < count; i++)
            {
                // 원 안의 균등 분포 (거부 샘플링)
                float x, y;
                do
                {
                    x = RandOffset(radius);
                    y = RandOffset(radius);
                } while (x * x + y * y > radius * radius);

                float yaw = (float)(_rng.NextDouble() * Math.PI * 2.0);
                float scale = (float)(_rng.NextDouble() * 0.3f + 0.85f);

                WriteInstance(_instanceData, ref idx, x, y, yaw, scale);
            }
        }

        // ── GPU 업로드 ───────────────────────────────────────────────
        /// <summary>PlaceGrid / PlaceRandom 후 반드시 호출.</summary>
        public void Upload()
        {
            if (_instanceData == null)
                throw new InvalidOperationException("Place... 를 먼저 호출하세요.");

            // 기존 메쉬 VAO에 인스턴스 VBO 추가
            Gl.BindVertexArray(_mesh.Vao);

            _instanceVbo = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _instanceVbo);
            Gl.BufferData(BufferTarget.ArrayBuffer,
                (uint)(_instanceData.Length * sizeof(float)),
                _instanceData, BufferUsage.StaticDraw);

            int stride = INST_FLOATS * sizeof(float);

            // iModelMatrix : loc 7, 8, 9, 10 (각 vec4 한 행)
            for (uint col = 0; col < 4; col++)
            {
                uint loc = 7 + col;
                Gl.EnableVertexAttribArray(loc);
                Gl.VertexAttribPointer(loc, 4, VertexAttribType.Float, false,
                    stride, (IntPtr)(col * 4 * sizeof(float)));
                Gl.VertexAttribDivisor(loc, 1);   // 인스턴스마다 갱신
            }

            // iWindOffset : loc 11
            Gl.EnableVertexAttribArray(11);
            Gl.VertexAttribPointer(11, 2, VertexAttribType.Float, false,
                stride, (IntPtr)(16 * sizeof(float)));
            Gl.VertexAttribDivisor(11, 1);

            Gl.BindVertexArray(0);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);
        }

        // ── 드로우 ───────────────────────────────────────────────────
        public void Draw()
        {
            Gl.BindVertexArray(_mesh.Vao);
            Gl.DrawElementsInstanced(
                PrimitiveType.Triangles,
                _mesh.IndexCount,
                DrawElementsType.UnsignedInt,
                IntPtr.Zero,
                InstanceCount);
            Gl.BindVertexArray(0);
        }

        // ── 헬퍼 ─────────────────────────────────────────────────────
        private void WriteInstance(float[] buf, ref int idx, float x, float y, float yaw, float scale)
        {
            // Model Matrix = Scale * RotationZ(yaw) * Translation(x, y, 0)
            float c = (float)Math.Cos(yaw);
            float s = (float)Math.Sin(yaw);

            // Column-major (OpenGL 기본)
            // 열0
            buf[idx++] = c * scale;
            buf[idx++] = s * scale;
            buf[idx++] = 0f;
            buf[idx++] = 0f;
            // 열1
            buf[idx++] = -s * scale;
            buf[idx++] = c * scale;
            buf[idx++] = 0f;
            buf[idx++] = 0f;
            // 열2
            buf[idx++] = 0f;
            buf[idx++] = 0f;
            buf[idx++] = scale;
            buf[idx++] = 0f;
            // 열3 (translation)
            buf[idx++] = x;
            buf[idx++] = y;
            buf[idx++] = 0f;
            buf[idx++] = 1f;

            // iWindOffset : 시간 위상, 세기 스케일
            buf[idx++] = (float)(_rng.NextDouble() * Math.PI * 2.0);   // 시간 위상
            buf[idx++] = (float)(_rng.NextDouble() * 0.4f + 0.8f);     // 세기 0.8~1.2
        }

        private float RandOffset(float range)
            => (float)(_rng.NextDouble() * range * 2.0 - range);

        // ── Dispose ──────────────────────────────────────────────────
        public void Dispose()
        {
            if (_instanceVbo != 0)
            {
                Gl.DeleteBuffers(_instanceVbo);
                _instanceVbo = 0;
            }
        }
    }
}