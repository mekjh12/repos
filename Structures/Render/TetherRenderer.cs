using OpenGL;
using System;
using System.Runtime.InteropServices;

namespace Structures
{
    /// <summary>
    /// # 말뚝과 줄 그리기 (TetherRenderer)
    /// 가축을 매어 두는 말뚝과, 말뚝에서 고삐까지 늘어진 줄을 G-버퍼에 그린다
    ///
    /// ## 쓰는 법
    /// 1. `Begin` 으로 비우고 카메라 자리를 준다
    /// 2. `Add` 로 하나씩 더한다
    /// 3. `Render` 로 한 번에 그린다
    ///
    /// ---
    /// > 줄은 길이가 정해져 있어서, 말이 말뚝에 가까울수록 많이 늘어지고 땅에 닿으면 끌린다
    /// > 멀어지면 줄을 조금 굵게 그려 끊어져 보이지 않게 한다
    /// > 꼭짓점은 매 프레임 CPU 에서 만든다. 가까운 몇 개뿐이라 싸다
    /// ! G-버퍼가 바인딩된 상태에서, 구조물과 같은 클립으로 부른다
    /// </summary>
    public sealed class TetherRenderer : IDisposable
    {
        private const int MAX_VERTICES = 8192;              // 한 번에 그리는 꼭짓점의 최대 수
        private const int ROPE_SEGMENTS = 16;               // 줄 하나를 나누는 수
        private const int STAKE_SIDES = 7;                  // 말뚝 둘레의 면 수
        private const float ROPE_WIDTH = 0.022f;            // 줄의 굵기 (m)
        private const float ROPE_FAR_WIDTH = 0.0011f;       // 거리 1 m 마다의 가장 가는 굵기 (m). 1픽셀쯤이다
        private const float STAKE_RADIUS = 0.045f;          // 말뚝의 반지름 (m)
        private const float STAKE_HEIGHT = 0.62f;           // 말뚝이 땅 위로 나온 높이 (m)
        private const float STAKE_DEPTH = 0.25f;            // 말뚝이 땅에 묻힌 깊이 (m). 비탈에서 뜨지 않게 한다
        private const float KNOT_HEIGHT = 0.46f;            // 줄을 묶은 높이 (m)

        private static readonly Vertex3f ROPE_COLOR = new Vertex3f(0.56f, 0.46f, 0.30f);       // 줄의 색 (새끼줄)
        private static readonly Vertex3f STAKE_COLOR = new Vertex3f(0.36f, 0.27f, 0.19f);      // 말뚝 옆면의 색
        private static readonly Vertex3f STAKE_TOP_COLOR = new Vertex3f(0.55f, 0.43f, 0.30f);  // 말뚝 윗면의 색 (나뭇결)

        [StructLayout(LayoutKind.Sequential)]
        private struct Vertex
        {
            public Vertex3f Position;       // 카메라에서의 자리
            public Vertex3f Normal;         // 법선
            public Vertex3f Color;          // 색
        }

        private readonly TetherShader _shader;                              // 셰이더
        private readonly Vertex[] _vertices = new Vertex[MAX_VERTICES];     // 꼭짓점
        private int _count;                                                 // 꼭짓점 수
        private Vertex3f _eye;                                              // 카메라 자리 (월드)
        private uint _vao;                                                  // 꼭짓점 배열
        private uint _buffer;                                               // 꼭짓점 버퍼

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        public TetherRenderer(string projectPath)
        {
            _shader = new TetherShader(projectPath);
            CreateBuffer();
        }

        /// <summary>비우고 카메라 자리를 정한다.</summary>
        /// <param name="eye">카메라 자리 (월드)</param>
        public void Begin(Vertex3f eye)
        {
            _count = 0;
            _eye = eye;
        }

        /// <summary>말뚝 하나를 더한다.</summary>
        /// <param name="stake">말뚝의 자리 (월드, 땅 높이)</param>
        public void AddStake(Vertex3f stake)
        {
            if (_count + STAKE_SIDES * 9 > MAX_VERTICES) return;

            Vertex3f bottom = stake - _eye + new Vertex3f(0.0f, 0.0f, -STAKE_DEPTH);
            Vertex3f top = stake - _eye + new Vertex3f(0.0f, 0.0f, STAKE_HEIGHT);
            for (int i = 0; i < STAKE_SIDES; i++)
            {
                Vertex3f a = GetSide(i), b = GetSide(i + 1);
                Vertex3f a0 = bottom + a * STAKE_RADIUS, b0 = bottom + b * STAKE_RADIUS;
                Vertex3f a1 = top + a * (STAKE_RADIUS * 0.85f), b1 = top + b * (STAKE_RADIUS * 0.85f);
                AddTriangle(a0, b0, b1, a, b, b, STAKE_COLOR);
                AddTriangle(a0, b1, a1, a, b, a, STAKE_COLOR);
                AddTriangle(top, a1, b1, Vertex3f.UnitZ, Vertex3f.UnitZ, Vertex3f.UnitZ, STAKE_TOP_COLOR);
            }
        }

        /// <summary>말뚝에서 고삐까지 늘어진 줄을 더한다.</summary>
        /// <param name="stake">말뚝의 자리 (월드, 땅 높이)</param>
        /// <param name="halter">고삐의 자리 (월드)</param>
        /// <param name="groundZ">가축이 선 땅의 높이 (월드)</param>
        /// <param name="length">줄의 길이 (m)</param>
        public void AddRope(Vertex3f stake, Vertex3f halter, float groundZ, float length)
        {
            if (_count + ROPE_SEGMENTS * 6 > MAX_VERTICES) return;

            Vertex3f from = stake + new Vertex3f(0.0f, 0.0f, KNOT_HEIGHT);
            float sag = GetSag(from, halter, length);
            Vertex3f previous = GetRopePoint(from, halter, stake.z, groundZ, sag, 0.0f);
            Vertex3f previousSide = GetRopeSide(previous, halter - from);
            for (int i = 1; i <= ROPE_SEGMENTS; i++)
            {
                Vertex3f point = GetRopePoint(from, halter, stake.z, groundZ, sag, i / (float)ROPE_SEGMENTS);
                Vertex3f side = GetRopeSide(point, point - previous);
                if (i == 1) previousSide = side;
                AddRopeQuad(previous, point, previousSide, side);
                previous = point;
                previousSide = side;
            }
        }

        /// <summary>더한 것을 한 번에 그린다. 없으면 아무것도 하지 않는다.</summary>
        /// <param name="viewProj">카메라의 자리를 뺀 뷰-투영 행렬</param>
        public void Render(Matrix4x4f viewProj)
        {
            if (_count == 0) return;

            int stride = Marshal.SizeOf<Vertex>();
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _buffer);
            Gl.BufferData(BufferTarget.ArrayBuffer, (uint)(MAX_VERTICES * stride), IntPtr.Zero, BufferUsage.StreamDraw);   // 앞 프레임이 아직 읽는 버퍼를 기다리지 않게 새로 받는다
            StructureInstanceBuffer.SetSubData(BufferTarget.ArrayBuffer, _vertices, _count * stride, 0);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);

            bool isCulled = Gl.IsEnabled(EnableCap.CullFace);
            Gl.Disable(EnableCap.CullFace);         // 줄은 납작한 띠라서 양쪽에서 보여야 한다
            _shader.Bind();
            _shader.LoadViewProj(viewProj);
            Gl.BindVertexArray(_vao);
            Gl.DrawArrays(PrimitiveType.Triangles, 0, _count);
            Gl.BindVertexArray(0);
            _shader.Unbind();
            if (isCulled) Gl.Enable(EnableCap.CullFace);
        }

        /// <summary>GL 자원을 해제한다.</summary>
        public void Dispose()
        {
            _shader.Dispose();
            if (_vao != 0) Gl.DeleteVertexArrays(_vao);
            if (_buffer != 0) Gl.DeleteBuffers(_buffer);
            _vao = 0;
            _buffer = 0;
        }

        private void AddRopeQuad(Vertex3f from, Vertex3f to, Vertex3f fromSide, Vertex3f toSide)
        {
            // 띠의 법선은 카메라 쪽으로 두되 위로 조금 눕혀, 둥근 줄의 윗면이 밝아 보이게 한다
            Vertex3f normal = new Vertex3f(-from.x + _eye.x, -from.y + _eye.y, -from.z + _eye.z).Normalized;
            normal = (normal * 0.6f + new Vertex3f(0.0f, 0.0f, 0.7f)).Normalized;
            Vertex3f a = from - _eye, b = to - _eye;
            AddTriangle(a - fromSide, a + fromSide, b + toSide, normal, normal, normal, ROPE_COLOR);
            AddTriangle(a - fromSide, b + toSide, b - toSide, normal, normal, normal, ROPE_COLOR);
        }

        /// <summary>줄의 한 점에서 띠의 반폭 벡터. 카메라를 바라보게 편다.</summary>
        private Vertex3f GetRopeSide(Vertex3f point, Vertex3f direction)
        {
            const float MIN_LENGTH = 1.0e-5f;       // 이보다 짧으면 방향이 없다고 본다
            Vertex3f view = point - _eye;
            Vertex3f side = new Vertex3f(direction.y * view.z - direction.z * view.y, direction.z * view.x - direction.x * view.z, direction.x * view.y - direction.y * view.x);
            float length = GetLength(side);
            if (length < MIN_LENGTH) return new Vertex3f(ROPE_WIDTH * 0.5f, 0.0f, 0.0f);

            return side * (Math.Max(ROPE_WIDTH, GetLength(view) * ROPE_FAR_WIDTH) * 0.5f / length);
        }

        private void AddTriangle(Vertex3f a, Vertex3f b, Vertex3f c, Vertex3f normalA, Vertex3f normalB, Vertex3f normalC, Vertex3f color)
        {
            _vertices[_count++] = new Vertex { Position = a, Normal = normalA, Color = color };
            _vertices[_count++] = new Vertex { Position = b, Normal = normalB, Color = color };
            _vertices[_count++] = new Vertex { Position = c, Normal = normalC, Color = color };
        }

        private void CreateBuffer()
        {
            int stride = Marshal.SizeOf<Vertex>();
            _vao = Gl.GenVertexArray();
            _buffer = Gl.GenBuffer();

            Gl.BindVertexArray(_vao);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, _buffer);
            Gl.BufferData(BufferTarget.ArrayBuffer, (uint)(MAX_VERTICES * stride), IntPtr.Zero, BufferUsage.StreamDraw);
            AddAttribute(TetherShader.POSITION_LOCATION, stride, 0);
            AddAttribute(TetherShader.NORMAL_LOCATION, stride, 12);
            AddAttribute(TetherShader.COLOR_LOCATION, stride, 24);
            Gl.BindVertexArray(0);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);
        }

        private static void AddAttribute(int location, int stride, int offset)
        {
            Gl.EnableVertexAttribArray((uint)location);
            Gl.VertexAttribPointer((uint)location, 3, VertexAttribType.Float, false, stride, (IntPtr)offset);
        }

        /// <summary>줄의 가운데가 처지는 깊이 (m). 줄의 길이와 두 끝의 거리로 정한다 (얕은 포물선의 길이 식).</summary>
        private static float GetSag(Vertex3f from, Vertex3f to, float length)
        {
            float distance = GetLength(to - from);
            float slack = Math.Max(0.0f, length - distance);
            return (float)Math.Sqrt(slack * Math.Max(distance, 0.3f) * 3.0f / 8.0f);
        }

        /// <summary>늘어진 줄의 한 점. 땅 밑으로는 내려가지 않고 땅 위에 끌린다.</summary>
        private static Vertex3f GetRopePoint(Vertex3f from, Vertex3f to, float fromGround, float toGround, float sag, float t)
        {
            Vertex3f point = from + (to - from) * t;
            float ground = fromGround + (toGround - fromGround) * t;
            point.z = Math.Max(point.z - sag * 4.0f * t * (1.0f - t), Math.Min(point.z, ground + ROPE_WIDTH));
            return point;
        }

        private static Vertex3f GetSide(int index)
        {
            double angle = index * Math.PI * 2.0 / STAKE_SIDES;
            return new Vertex3f((float)Math.Cos(angle), (float)Math.Sin(angle), 0.0f);
        }

        private static float GetLength(Vertex3f v)
        {
            return (float)Math.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z);
        }
    }
}
