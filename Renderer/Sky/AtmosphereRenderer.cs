using Common.Abstractions;
using OpenGL;
using System;
using ZetaExt;

namespace Renderer
{
    /// <summary>
    /// O'Neil 대기 산란 렌더러
    /// 기존 SkyRenderer와 동일한 반구형 스카이돔 메시를 재사용하며,
    /// 물리 기반 Rayleigh + Mie 산란을 GPU에서 실시간 계산합니다.
    ///
    /// ※ O'Neil 알고리즘은 내부적으로 InnerRadius = 1.0 기준의 정규화 단위를 사용합니다.
    ///   모든 미터 단위 값은 Render() 시점에 자동으로 정규화되어 셰이더에 전달됩니다.
    /// </summary>
    public class AtmosphereRenderer
    {
        // ── 셰이더 ──────────────────────────────────────────
        private readonly AtmosphereShader _shader;

        // ── 스카이돔 메시 ────────────────────────────────────
        private uint _vao;
        private int _vertexCount;
        private Matrix4x4f _modelMatrix;

        // ── 대기 파라미터 (실제 미터 단위) ───────────────────

        /// <summary>행성 표면 반지름 (미터)</summary>
        public const float InnerRadius = 6_356_000f;

        /// <summary>
        /// 대기 상단 반지름 (미터).
        /// O'Neil 권장: InnerRadius * 1.025 (약 159km)
        /// </summary>
        public const float OuterRadius = 6_356_000f * 1.025f;

        /// <summary>
        /// 밀도 스케일 하이트 비율.
        /// H0 = ScaleDepth * (OuterRadius - InnerRadius)
        /// </summary>
        public const float ScaleDepth = 0.25f;

        /// <summary>Rayleigh 산란 상수</summary>
        public float Kr { get; set; } = 0.0025f;

        /// <summary>Mie 산란 상수</summary>
        public float Km { get; set; } = 0.0010f;

        /// <summary>태양 밝기</summary>
        public float ESun { get; set; } = 20.0f;

        /// <summary>Mie 비대칭 계수 (-1 ~ 0, 음수일수록 태양 쪽으로 집중)</summary>
        public float G { get; set; } = -0.850f;

        /// <summary>HDR 노출 계수</summary>
        public float Exposure { get; set; } = 2.0f;

        /// <summary>적분 샘플 수 (5~10 권장)</summary>
        public int Samples { get; set; } = 5;

        /// <summary>
        /// 파장의 역수 (1/λ^4), RGB 채널별.
        /// 기본값: 가시광선 파장 (μm 단위)
        ///   R = 0.650μm, G = 0.570μm, B = 0.475μm
        /// </summary>
        public Vertex3f InvWavelength { get; set; } = new Vertex3f(
            (float)(1.0 / Math.Pow(0.650, 4)),   // R
            (float)(1.0 / Math.Pow(0.570, 4)),   // G
            (float)(1.0 / Math.Pow(0.475, 4))    // B
        );

        /// <summary>지표로부터 태양 방향 벡터 (정규화됨)</summary>
        public Vertex3f LightDir { get; set; } = new Vertex3f(0.0f, 1.0f, 0.0f);

        // ── 생성자 ──────────────────────────────────────────

        public AtmosphereRenderer(string projectPath)
        {
            _shader = new AtmosphereShader(projectPath);
            CreateSkyDomeMesh();
            _modelMatrix = Matrix4x4f.Identity;
        }

        // ── 공개 메서드 ──────────────────────────────────────

        public void Render(Camera camera)
        {
            // ── GL 상태 설정 ─────────────────────────────────────
            Gl.Disable(EnableCap.CullFace);
            Gl.DepthMask(false);
            Gl.DepthFunc(DepthFunction.Lequal);

            _shader.Bind();

            // ── MVP (스카이돔은 카메라 위치 추종, 회전/스케일 없음) ──
            _modelMatrix[3, 0] = camera.Position.x;
            _modelMatrix[3, 1] = camera.Position.y;
            _modelMatrix[3, 2] = camera.Position.z;
            _shader.LoadMVPMatrix(camera.VPMatrix * _modelMatrix);

            // ── O'Neil 정규화 (InnerRadius = 1.0 기준) ───────────
            float normScale = 1.0f / InnerRadius;
            float nInner = 1.0f;
            float nOuter = OuterRadius * normScale;          // ≈ 1.025

            // ── 카메라 고도 정규화 ────────────────────────────────
            float sceneAltitude = Math.Max(camera.Position.z, 1.0f); // 지하 방지
            float nCameraHeight = (InnerRadius + sceneAltitude) * normScale;
            Vertex3f nCameraPos = new Vertex3f(0f, 0f, nCameraHeight);

            // ── 유니폼 전달 ───────────────────────────────────────
            _shader.LoadCameraPos(nCameraPos);
            _shader.LoadCameraHeight(nCameraHeight);
            _shader.LoadLightDir(LightDir);
            _shader.LoadInvWavelength(InvWavelength);
            _shader.LoadRadii(nInner, nOuter);
            _shader.LoadScatteringConstants(Kr, Km, ESun);
            _shader.LoadScale(nInner, nOuter, ScaleDepth);
            _shader.LoadSamples(Samples);
            _shader.LoadMieParams(G);
            _shader.LoadExposure(Exposure);

            // ── Draw Call ────────────────────────────────────────
            Gl.BindVertexArray(_vao);
            Gl.DrawArrays(PrimitiveType.Triangles, 0, _vertexCount);
            Gl.BindVertexArray(0);

            // ── GL 상태 복원 ──────────────────────────────────────
            _shader.Unbind();
            Gl.DepthMask(true);
            Gl.DepthFunc(DepthFunction.Less);
            Gl.Enable(EnableCap.CullFace);
        }

        // ── 내부 메서드 ──────────────────────────────────────

        /// <summary>
        /// 반지름이 1인 단위 구(Unit Sphere) 메시를 생성해 GPU에 업로드한다.
        /// 버텍스는 -1 ~ +1 범위의 정규화된 방향벡터이며,
        /// 셰이더에서 rayDir = normalize(position) 으로 시선 방향을 추출한다.
        /// stacks=24, slices=48, 삼각형 수 = stacks * slices * 2
        /// </summary>
        private void CreateSkyDomeMesh()
        {
            int stacks = 24;
            int slices = 48;
            float radius = 1000.0f;

            int vertexCount = stacks * slices * 6;
            float[] vertices = new float[vertexCount * 3];
            float[] texCoords = new float[vertexCount * 2];

            int vi = 0, ti = 0;

            for (int stack = 0; stack < stacks; stack++)
            {
                float phi1 = MathF.Pi * (-0.5f + (float)stack / stacks);
                float phi2 = MathF.Pi * (-0.5f + (float)(stack + 1) / stacks);

                float z1 = radius * MathF.Sin(phi1), r1 = MathF.Cos(phi1);
                float z2 = radius * MathF.Sin(phi2), r2 = MathF.Cos(phi2);

                for (int slice = 0; slice < slices; slice++)
                {
                    float t1 = 2.0f * MathF.Pi * slice / slices;
                    float t2 = 2.0f * MathF.Pi * (slice + 1) / slices;

                    float x1 = radius * r1 * MathF.Cos(t1), y1 = radius * r1 * MathF.Sin(t1);
                    float x2 = radius * r1 * MathF.Cos(t2), y2 = radius * r1 * MathF.Sin(t2);
                    float x3 = radius * r2 * MathF.Cos(t2), y3 = radius * r2 * MathF.Sin(t2);
                    float x4 = radius * r2 * MathF.Cos(t1), y4 = radius * r2 * MathF.Sin(t1);

                    vertices[vi++] = x1; vertices[vi++] = y1; vertices[vi++] = z1;
                    vertices[vi++] = x2; vertices[vi++] = y2; vertices[vi++] = z1;
                    vertices[vi++] = x3; vertices[vi++] = y3; vertices[vi++] = z2;

                    vertices[vi++] = x1; vertices[vi++] = y1; vertices[vi++] = z1;
                    vertices[vi++] = x3; vertices[vi++] = y3; vertices[vi++] = z2;
                    vertices[vi++] = x4; vertices[vi++] = y4; vertices[vi++] = z2;

                    float u1 = (float)slice / slices;
                    float u2 = (float)(slice + 1) / slices;
                    float v1 = (float)stack / stacks;
                    float v2 = (float)(stack + 1) / stacks;

                    texCoords[ti++] = u1; texCoords[ti++] = v1;
                    texCoords[ti++] = u2; texCoords[ti++] = v1;
                    texCoords[ti++] = u2; texCoords[ti++] = v2;

                    texCoords[ti++] = u1; texCoords[ti++] = v1;
                    texCoords[ti++] = u2; texCoords[ti++] = v2;
                    texCoords[ti++] = u1; texCoords[ti++] = v2;
                }
            }

            _vertexCount = vertexCount;

            _vao = Gl.GenVertexArray();
            Gl.BindVertexArray(_vao);

            uint posVBO = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ArrayBuffer, posVBO);
            Gl.BufferData(BufferTarget.ArrayBuffer,
                (uint)(vertices.Length * sizeof(float)), vertices, BufferUsage.StaticDraw);
            Gl.VertexAttribPointer(0, 3, VertexAttribType.Float, false, 0, IntPtr.Zero);
            Gl.EnableVertexAttribArray(0);

            uint texVBO = Gl.GenBuffer();
            Gl.BindBuffer(BufferTarget.ArrayBuffer, texVBO);
            Gl.BufferData(BufferTarget.ArrayBuffer,
                (uint)(texCoords.Length * sizeof(float)), texCoords, BufferUsage.StaticDraw);
            Gl.VertexAttribPointer(1, 2, VertexAttribType.Float, false, 0, IntPtr.Zero);
            Gl.EnableVertexAttribArray(1);

            Gl.BindVertexArray(0);
        }
    }
}