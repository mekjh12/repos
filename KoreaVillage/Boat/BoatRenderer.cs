using OpenGL;
using Structures;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace KoreaVillage
{
    /// <summary>
    /// # 배 그리기 (BoatRenderer)
    /// 배를 G-버퍼와 섀도맵에 그린다. 모양은 GPU 에 한 번 올리고 배마다 행렬만 바꾼다
    ///
    /// > 셰이더는 말뚝과 줄의 것(`TetherShader`)을 함께 쓴다
    /// ! G-버퍼가 바인딩된 상태에서, 구조물과 같은 클립으로 부른다
    /// </summary>
    public sealed class BoatRenderer : IDisposable
    {
        private const float DRAW_DISTANCE = 350.0f;     // 이보다 먼 배는 그리지 않는다 (m)
        private const float SHADOW_DISTANCE = 90.0f;    // 이보다 먼 배는 그림자를 그리지 않는다 (m)

        private readonly TetherShader _shader;      // 셰이더
        private uint _vao;                          // 꼭짓점 배열
        private uint _buffer;                       // 꼭짓점 버퍼. 한 번 올리고 바꾸지 않는다
        private int _count;                         // 몸통의 꼭짓점 수
        private int _oarCount;                      // 노의 꼭짓점 수. 몸통 뒤에 이어 담는다

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        public BoatRenderer(string projectPath)
        {
            _shader = new TetherShader(projectPath);
            CreateBuffer();
        }

        /// <summary>G-버퍼에 그린다.</summary>
        /// <param name="viewProj">카메라의 자리를 뺀 뷰-투영 행렬</param>
        /// <param name="eye">그 카메라의 자리 (월드)</param>
        /// <param name="boats">모든 배</param>
        /// <param name="materials">재질 그림을 가진 구조물 렌더러</param>
        public void Render(Matrix4x4f viewProj, Vertex3f eye, IReadOnlyList<Boat> boats, StructureRenderer materials)
        {
            if (boats.Count == 0) return;

            materials.BindMaterials();
            Draw(viewProj, eye, eye, boats, DRAW_DISTANCE);
        }

        /// <summary>섀도맵에 그린다. 컬러 버퍼가 없어 깊이만 기록된다.</summary>
        /// <param name="lightViewProj">빛의 뷰-투영 행렬 (월드)</param>
        /// <param name="eye">카메라 자리 (월드). 먼 배를 거른다</param>
        /// <param name="boats">모든 배</param>
        public void RenderShadow(Matrix4x4f lightViewProj, Vertex3f eye, IReadOnlyList<Boat> boats)
        {
            if (boats.Count == 0) return;

            Draw(lightViewProj, new Vertex3f(), eye, boats, SHADOW_DISTANCE);
        }

        /// <summary>GL 자원을 해제한다.</summary>
        public void Dispose()
        {
            _shader.Dispose();
            if (_vao != 0) Gl.DeleteVertexArrays(_vao);
            if (_buffer != 0) Gl.DeleteBuffers(_buffer);
            _vao = _buffer = 0;
        }

        /// <param name="origin">행렬의 원점 (월드). G-버퍼는 카메라, 섀도맵은 월드의 원점</param>
        private void Draw(Matrix4x4f viewProj, Vertex3f origin, Vertex3f eye, IReadOnlyList<Boat> boats, float distance)
        {
            Gl.Disable(EnableCap.CullFace);     // 끄고 끝낸다
            _shader.Bind();
            _shader.LoadViewProj(viewProj);
            Gl.BindVertexArray(_vao);
            for (int i = 0; i < boats.Count; i++)
            {
                Boat boat = boats[i];
                double dx = boat.X - eye.x, dy = boat.Y - eye.y;
                if (dx * dx + dy * dy > distance * distance) continue;

                Matrix4x4f model = boat.GetModel(origin);
                _shader.LoadModel(model);
                Gl.DrawArrays(PrimitiveType.Triangles, 0, _count);
                _shader.LoadModel(model * boat.Oar.GetModel());
                Gl.DrawArrays(PrimitiveType.Triangles, _count, _oarCount);
            }
            Gl.BindVertexArray(0);
            _shader.Unbind();
        }

        private void CreateBuffer()
        {
            List<TetherVertex> vertices = BoatMesh.Create();
            _count = vertices.Count;
            vertices.AddRange(BoatMesh.CreateOar());
            _oarCount = vertices.Count - _count;
            int stride = Marshal.SizeOf<TetherVertex>();
            _vao = Gl.GenVertexArray();
            _buffer = Gl.GenBuffer();

            Gl.BindVertexArray(_vao);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _buffer);
            Gl.BufferData(BufferTarget.ArrayBuffer, (uint)(vertices.Count * stride), IntPtr.Zero, BufferUsage.StaticDraw);
            StructureInstanceBuffer.SetSubData(BufferTarget.ArrayBuffer, vertices.ToArray(), vertices.Count * stride, 0);
            AddAttribute(TetherShader.POSITION_LOCATION, stride, 0);
            AddAttribute(TetherShader.NORMAL_LOCATION, stride, 12);
            AddAttribute(TetherShader.COLOR_LOCATION, stride, 24);
            AddAttribute(TetherShader.TEXTURE_LOCATION, stride, 36);
            Gl.BindVertexArray(0);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);
        }

        private static void AddAttribute(int location, int stride, int offset)
        {
            Gl.EnableVertexAttribArray((uint)location);
            Gl.VertexAttribPointer((uint)location, 3, VertexAttribType.Float, false, stride, (IntPtr)offset);
        }
    }
}
