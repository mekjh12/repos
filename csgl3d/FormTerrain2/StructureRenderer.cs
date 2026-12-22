using OpenGL;
using System;
using Terrain.Structures;
using ColorShader = Physics.Rendering.ColorShader;

namespace csgl3d
{
    /// <summary>
    /// # 구조물 렌더러 (StructureRenderer)
    /// 저장소의 조각을 단색 상자로 G-버퍼에 그린다. 조각 하나는 판과 기초, 상자 두 개이다
    ///
    /// > 존 원점 기준 좌표로 그린다. 월드 원점에서 멀어도 꼭짓점이 떨리지 않는다
    /// ! 깊이 검사, 클립 범위 같은 GL 상태는 부르는 쪽이 정한다
    /// TODO: 종류별 메시와 인스턴싱, 그림자
    /// </summary>
    public sealed class StructureRenderer : IDisposable
    {
        private const int CUBE_VERTEX_COUNT = 36;      // 상자 꼭짓점 수 (면 6개 x 삼각형 2개)

        private readonly ColorShader _shader = new ColorShader();   // G-버퍼 단색 셰이더 (물리 디버그와 같은 것)
        private readonly uint _vao;                                 // 상자 VAO
        private readonly uint _vbo;                                 // 상자 VBO (-1 ~ 1)

        /// <summary>카메라에서 이 거리(m)보다 먼 조각은 그리지 않는다. 기본 300.</summary>
        public float RenderDistance { get; set; } = 300.0f;

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        public StructureRenderer()
        {
            float[] vertices = CreateCubeVertices();

            _vao = Gl.GenVertexArray();
            _vbo = Gl.GenBuffer();
            Gl.BindVertexArray(_vao);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _vbo);
            Gl.BufferData(BufferTarget.ArrayBuffer, (uint)(vertices.Length * sizeof(float)), vertices, BufferUsage.StaticDraw);
            Gl.VertexAttribPointer(0, 3, VertexAttribType.Float, false, 0, IntPtr.Zero);
            Gl.EnableVertexAttribArray(0);
            Gl.BindVertexArray(0);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);
        }

        /// <summary>
        /// 카메라 둘레의 조각을 그린다.
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        /// <param name="viewProj">월드 좌표 기준의 투영 x 뷰 행렬</param>
        /// <param name="eye">카메라 위치 (월드)</param>
        public void Render(StructureStore store, Matrix4x4f viewProj, Vertex3f eye)
        {
            Gl.Disable(EnableCap.CullFace);
            _shader.Bind();
            Gl.BindVertexArray(_vao);

            foreach (StructureZone zone in store.Zones)
            {
                if (zone.Pieces.Count == 0) continue;   // 이웃 존 조각의 참조만 있는 존

                float originX = zone.ZoneX * store.ZoneSize;
                float originY = zone.ZoneY * store.ZoneSize;

                Matrix4x4f zoneToWorld = Matrix4x4f.Identity;
                zoneToWorld.Translate(originX, originY, 0.0f);
                _shader.LoadViewProj(viewProj * zoneToWorld);

                for (int i = 0; i < zone.Pieces.Count; i++)
                {
                    StructurePiece piece = zone.Pieces[i];

                    float dx = originX + piece.LocalX - eye.x;
                    float dy = originY + piece.LocalY - eye.y;
                    if (dx * dx + dy * dy > RenderDistance * RenderDistance) continue;

                    float slabBottom = piece.TopZ - piece.Kind.Thickness;
                    DrawBox(piece, slabBottom, piece.TopZ, piece.Kind.Color);
                    if (piece.BottomZ < slabBottom) DrawBox(piece, piece.BottomZ, slabBottom, piece.Kind.FoundationColor);
                }
            }

            Gl.BindVertexArray(0);
            _shader.Unbind();
        }

        /// <summary>
        /// GL 자원을 해제한다.
        /// </summary>
        public void Dispose()
        {
            Gl.DeleteVertexArrays(_vao);
            Gl.DeleteBuffers(_vbo);
            _shader.Dispose();
        }

        /// <summary>조각의 바닥 넓이로 bottomZ 부터 topZ 까지 상자 하나를 그린다.</summary>
        private void DrawBox(StructurePiece piece, float bottomZ, float topZ, Vertex3f color)
        {
            Matrix4x4f model = Matrix4x4f.Identity;
            model.Translate(piece.LocalX, piece.LocalY, (bottomZ + topZ) * 0.5f);
            model.RotateZ(piece.Yaw * 180.0f / (float)Math.PI);   // 각도(도) 단위
            model.Scale(piece.Kind.Width * 0.5f, piece.Kind.Depth * 0.5f, (topZ - bottomZ) * 0.5f);

            _shader.LoadModel(model);
            _shader.LoadColor(color);
            Gl.DrawArrays(PrimitiveType.Triangles, 0, CUBE_VERTEX_COUNT);
        }

        /// <summary>-1 ~ 1 상자의 삼각형 꼭짓점을 만든다. (면의 감는 방향은 맞추지 않으므로 면 제거를 끄고 그린다)</summary>
        private static float[] CreateCubeVertices()
        {
            int[,] quad = { { -1, -1 }, { 1, -1 }, { 1, 1 }, { -1, -1 }, { 1, 1 }, { -1, 1 } };
            float[] vertices = new float[CUBE_VERTEX_COUNT * 3];
            int n = 0;

            for (int axis = 0; axis < 3; axis++)
                for (int side = -1; side <= 1; side += 2)
                    for (int i = 0; i < 6; i++)
                    {
                        vertices[n + axis] = side;
                        vertices[n + (axis + 1) % 3] = quad[i, 0];
                        vertices[n + (axis + 2) % 3] = quad[i, 1];
                        n += 3;
                    }

            return vertices;
        }
    }
}