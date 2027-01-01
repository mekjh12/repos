using OpenGL;
using System;
using System.Collections.Generic;

namespace Structures
{
    /// <summary>
    /// # 부재 메시 만들기의 도구 (PieceMesher)
    /// 상자와 면으로 메시를 쌓는다. 면마다 재질 번호를 적는다. 사각형 하나 = 꼭짓점 4개 + 인덱스 6개.
    /// 부재의 모양은 상속한 클래스가 `Build` 에서 만든다 (한국 마을은 `KoreaPieceBuilder`). 바위는 자연이라 여기서 만든다
    ///
    /// ## 좌표
    /// - 가운데가 (0, 0), **윗면이 z = 0** 이고 아래로 내려간다. (`Piece.TopZ` 에 맞춘다)
    /// - x 는 가로(벽 방향, 도리 방향), y 는 세로(벽 두께, 지붕이 흘러내리는 방향)
    ///
    /// ## 꼭짓점 (float 18개)
    /// | 속성 | 값 |
    /// |---|---|
    /// | 위치 3 | 메시 좌표 (m) |
    /// | 색 3 | 텍스처에 곱하는 색. 텍스처가 없으면 그대로 쓴다 |
    /// | 법선 3 | 바깥쪽 |
    /// | 접선 3 | 텍스처의 가로 방향 |
    /// | 재질 3 | 재질 번호, 텍스처를 미는 거리 가로, 세로 (m) |
    /// | 돌쩌귀 3 | 문짝이 도는 축의 X, Y (m) 와 활짝 열린 각도 (라디안). 문짝이 아니면 0 |
    ///
    /// > 텍스처 좌표는 위치에서 구하므로 면마다 **텍스처의 위쪽** 만 정하면 된다. 나무는 위쪽이 결 방향이다
    /// ! 면의 감는 방향은 맞추지 않으므로 면 제거를 끄고 그린다
    /// </summary>
    public abstract partial class PieceMesher
    {
        public const int FLOATS_PER_VERTEX = 18;       // 꼭짓점 하나의 float 수 (위치 3, 색 3, 법선 3, 접선 3, 재질 3, 돌쩌귀 3)
        public const float NO_LAYER = -1.0f;           // 텍스처가 없는 면의 재질 번호
        public const float MIN_FOUNDATION = 0.01f;     // 이보다 얇은 기초는 그리지 않는다 (m). StructureCull.comp 와 같게
        private const float ROUND_FOUNDATION = 0.96f;  // 둥근 기초의 반지름 / 부재 너비의 절반
        public const int LOD_COUNT = 4;                // 종류마다 만드는 메시의 수
        public const string ROCK_MATERIAL = "rock";    // 바위 재질의 이름. 그림은 `Res\Structure` 가 아니라 테마의 `Ground` 에 있다
        private const int SWING_STEPS = 8;             // 문짝이 도는 자리를 잴 때 나누는 수
        internal const float LAYER_STONE_BASE = 2.0f;  // 장대석. 따로 정하지 않은 부재와 바위의 기초
        internal const float LAYER_FIELD_STONE = 13.0f; // 막돌. 살림의 기초
        internal const float LAYER_WOOD = 4.0f;        // 기둥, 보, 서까래
        protected const float LAYER_ROCK = 16.0f;      // 바위. 그림은 테마의 것을 쓴다. Structure.frag 와 같게

        /// <summary>상자에서 만들 면</summary>
        [Flags]
        protected enum Faces
        {
            Top = 1,            // +z
            Bottom = 2,         // -z
            Front = 4,          // -y
            Back = 8,           // +y
            Left = 16,          // -x
            Right = 32,         // +x
            Ends = Left | Right,
            Sides = Front | Back | Ends,
            All = Top | Bottom | Sides
        }

        protected static readonly Vertex3f WHITE = new Vertex3f(1.0f, 1.0f, 1.0f);         // 텍스처 색 그대로

        protected static readonly Vertex3f AXIS_X = new Vertex3f(1.0f, 0.0f, 0.0f);        // 가로
        protected static readonly Vertex3f AXIS_Y = new Vertex3f(0.0f, 1.0f, 0.0f);        // 세로
        protected static readonly Vertex3f AXIS_Z = new Vertex3f(0.0f, 0.0f, 1.0f);        // 높이

        protected readonly List<float> _vertices = new List<float>(131072);  // 만드는 중인 꼭짓점
        protected readonly List<uint> _indices = new List<uint>(16384);       // 만드는 중인 인덱스 (삼각형 목록)
        protected int _lod;                                                  // 만드는 중인 LOD
        protected int _openEnds;                                             // 만드는 중인 지붕의 열린 끝 (`PieceModel`)
        protected Vertex3f _hinge;                                           // 만드는 중인 문짝의 돌쩌귀 자리 X, Y 와 활짝 열린 각도 (라디안). 문짝이 아니면 0
        protected int _woodCount;                                            // 이 종류에서 지금까지 만든 나무 수. 나무마다 다른 결을 쓰게 한다

        /// <summary>재질 이름. 순서가 재질 번호이다 (`Res\Structure\{이름}_color.png`)</summary>
        public abstract string[] Materials { get; }

        /// <summary>시차로 파이는 깊이 (재질 이름 -> 실제 깊이에 곱하는 값). 없는 재질은 시차가 없다</summary>
        public abstract IReadOnlyDictionary<string, float> ParallaxMaterials { get; }

        /// <summary>지금까지 만든 꼭짓점 수</summary>
        public int VertexCount => _vertices.Count / FLOATS_PER_VERTEX;

        /// <summary>지금까지 만든 인덱스 수</summary>
        public int IndexCount => _indices.Count;

        /// <summary>
        /// 종류 하나의 메시를 뒤에 덧붙인다.
        /// </summary>
        /// <param name="kind">종류</param>
        /// <param name="lod">자세한 정도 (0 ~ `LOD_COUNT` - 1). 0 이 가장 자세하다</param>
        /// <param name="openEnds">기와지붕과 초가지붕에서 박공으로 막지 않을 끝 (`PieceModel`). 나머지 종류는 쓰지 않는다</param>
        internal void Append(PieceKind kind, int lod, int openEnds = PieceModel.CLOSED)
        {
            if (lod < 0 || lod >= LOD_COUNT) throw new ArgumentOutOfRangeException(nameof(lod));

            _lod = lod;
            _woodCount = 0;
            _openEnds = openEnds;
            if (kind.IsRock) BuildRock(kind);
            else Build(kind);
        }

        /// <summary>
        /// 바위가 아닌 종류의 메시를 덧붙인다. LOD(`_lod`)와 열린 끝(`_openEnds`)은 `Append` 가 정해 둔다.
        /// </summary>
        /// <param name="kind">종류</param>
        protected abstract void Build(PieceKind kind);

        /// <summary>
        /// -1 ~ 1 크기의 상자를 뒤에 덧붙인다. (기초, 미리보기 모서리)
        /// </summary>
        public void AppendUnitCube()
        {
            AddBox(-1.0f, 1.0f, -1.0f, 1.0f, -1.0f, 1.0f, WHITE, NO_LAYER);
        }

        /// <summary>
        /// 둥근 살림(짚가리, 우물, 돌탑)의 기초로 늘여 쓰는 -1 ~ 1 높이의 원기둥을 더한다. 밑면은 땅속이라 만들지 않는다.
        /// </summary>
        public void AppendUnitCylinder()
        {
            const int SIDES = 20;
            for (int k = 0; k < SIDES; k++)
            {
                double angle0 = Math.PI * 2.0 * k / SIDES, angle1 = Math.PI * 2.0 * (k + 1) / SIDES;
                float x0 = (float)Math.Cos(angle0), y0 = (float)Math.Sin(angle0), x1 = (float)Math.Cos(angle1), y1 = (float)Math.Sin(angle1);
                Vertex3f shift0 = P(NO_LAYER, (float)angle0, 0.0f), shift1 = P(NO_LAYER, (float)angle1, 0.0f);      // 그림이 둘레를 따라 돌게 가로로 민다
                Vertex3f low0 = P(x0 * ROUND_FOUNDATION, y0 * ROUND_FOUNDATION, -1.0f), low1 = P(x1 * ROUND_FOUNDATION, y1 * ROUND_FOUNDATION, -1.0f);
                Vertex3f high0 = P(low0.x, low0.y, 1.0f), high1 = P(low1.x, low1.y, 1.0f);

                uint first = (uint)VertexCount;
                AddVertex(low0, WHITE, P(x0, y0, 0.0f), P(-y0, x0, 0.0f), shift0);
                AddVertex(low1, WHITE, P(x1, y1, 0.0f), P(-y1, x1, 0.0f), shift1);
                AddVertex(high1, WHITE, P(x1, y1, 0.0f), P(-y1, x1, 0.0f), shift1);
                AddVertex(high0, WHITE, P(x0, y0, 0.0f), P(-y0, x0, 0.0f), shift0);
                AddVertex(P(0.0f, 0.0f, 1.0f), WHITE, AXIS_Z, AXIS_X, P(NO_LAYER, 0.0f, 0.0f));
                AddVertex(high0, WHITE, AXIS_Z, AXIS_X, P(NO_LAYER, 0.0f, 0.0f));
                AddVertex(high1, WHITE, AXIS_Z, AXIS_X, P(NO_LAYER, 0.0f, 0.0f));
                _indices.AddRange(new[] { first, first + 1, first + 2, first, first + 2, first + 3, first + 4, first + 5, first + 6 });
            }
        }

        /// <summary>
        /// 만든 꼭짓점을 배열로 돌려준다.
        /// </summary>
        public float[] ToVertexArray()
        {
            return _vertices.ToArray();
        }

        /// <summary>
        /// 만든 인덱스를 배열로 돌려준다.
        /// </summary>
        public uint[] ToIndexArray()
        {
            return _indices.ToArray();
        }

        /// <summary>
        /// first 번째부터의 꼭짓점이 가운데 축에서 가장 멀리 떨어진 거리 (수평, m). 처마처럼 튀어나온 것과 문짝이 도는 자리까지 잰다.
        /// </summary>
        public float GetRadius(int first)
        {
            float max = 0.0f;
            for (int i = first * FLOATS_PER_VERTEX; i < _vertices.Count; i += FLOATS_PER_VERTEX)
            {
                for (int step = 0; step <= GetSwingSteps(i); step++)
                {
                    GetSwungPosition(i, step, out float x, out float y);
                    max = Math.Max(max, x * x + y * y);
                }
            }
            return (float)Math.Sqrt(max);
        }

        /// <summary>first 번째부터의 꼭짓점을 감싸는 상자 (메시 좌표). 문짝이 도는 자리까지 감싼다. 꼭짓점이 없으면 원점의 점이다.</summary>
        internal void GetBounds(int first, out Vertex3f min, out Vertex3f max)
        {
            min = new Vertex3f(0.0f, 0.0f, 0.0f);
            max = min;
            for (int i = first * FLOATS_PER_VERTEX; i < _vertices.Count; i += FLOATS_PER_VERTEX)
            {
                for (int step = 0; step <= GetSwingSteps(i); step++)
                {
                    bool isFirst = i == first * FLOATS_PER_VERTEX && step == 0;
                    float z = _vertices[i + 2];
                    GetSwungPosition(i, step, out float x, out float y);
                    min = isFirst ? new Vertex3f(x, y, z) : new Vertex3f(Math.Min(min.x, x), Math.Min(min.y, y), Math.Min(min.z, z));
                    max = isFirst ? new Vertex3f(x, y, z) : new Vertex3f(Math.Max(max.x, x), Math.Max(max.y, y), Math.Max(max.z, z));
                }
            }
        }

        /// <summary>
        /// 멀리서 깊이의 눈금이 모자랄 때 이 종류의 면을 앞(+)이나 뒤(-)로 보는 정도. (`StructureInstanced.vert` 의 `GetDepthOrder`)
        /// - 벽의 뼈대와 기둥은 회벽보다 앞, 지붕의 겉면은 그 속의 도리와 서까래보다 앞이다
        /// </summary>
        /// <param name="kind">종류</param>
        /// <param name="isWood">나무 면인가. 아니면 그 밖의 면</param>
        public static float GetDepthOrder(PieceKind kind, bool isWood)
        {
            switch (kind.Role)
            {
                case PieceRole.Roof: return isWood ? -1.0f : 1.0f;
                case PieceRole.Wall:
                case PieceRole.Post: return isWood ? 1.0f : 0.0f;
                default: return 0.0f;
            }
        }

        /// <summary>꼭짓점 번호 셋으로 삼각형을 더한다.</summary>
        protected void AddTriangle(uint a, uint b, uint c)
        {
            _indices.Add(a);
            _indices.Add(b);
            _indices.Add(c);
        }

        /// <summary>긴 쪽으로 결이 가는 나무 상자. 만들 때마다 그림의 다른 자리를 쓴다.</summary>
        protected void AddWood(float x0, float x1, float y0, float y1, float z0, float z1, Vertex3f color, Faces faces = Faces.All)
        {
            float x = x1 - x0, y = y1 - y0, z = z1 - z0;
            Vertex3f grain = x >= y && x >= z ? AXIS_X : (y >= z ? AXIS_Y : AXIS_Z);
            float shift = 0.61f * _woodCount++;
            AddBox(x0, x1, y0, y1, z0, z1, color, LAYER_WOOD, faces, grain, shift);
        }

        /// <summary>축에 나란한 상자</summary>
        /// <param name="faces">만들 면. 다른 재질을 입히거나 보이지 않는 면을 뺀다</param>
        /// <param name="grain">텍스처의 위쪽을 맞출 축. 주지 않으면 옆면은 +z, 윗면은 +y 이다</param>
        /// <param name="shift">텍스처를 가로로 미는 거리 (m)</param>
        protected void AddBox(float x0, float x1, float y0, float y1, float z0, float z1, Vertex3f color, float layer,
            Faces faces = Faces.All, Vertex3f grain = default(Vertex3f), float shift = 0.0f)
        {
            if ((faces & Faces.Top) != 0) AddBoxFace(P(x0, y0, z1), P(x1, y0, z1), P(x1, y1, z1), P(x0, y1, z1), color, layer, P(0, 0, 1), P(0, 1, 0), grain, shift);
            if ((faces & Faces.Bottom) != 0) AddBoxFace(P(x0, y0, z0), P(x1, y0, z0), P(x1, y1, z0), P(x0, y1, z0), color, layer, P(0, 0, -1), P(0, -1, 0), grain, shift);
            if ((faces & Faces.Front) != 0) AddBoxFace(P(x0, y0, z0), P(x1, y0, z0), P(x1, y0, z1), P(x0, y0, z1), color, layer, P(0, -1, 0), P(0, 0, 1), grain, shift);
            if ((faces & Faces.Back) != 0) AddBoxFace(P(x0, y1, z0), P(x1, y1, z0), P(x1, y1, z1), P(x0, y1, z1), color, layer, P(0, 1, 0), P(0, 0, 1), grain, shift);
            if ((faces & Faces.Left) != 0) AddBoxFace(P(x0, y0, z0), P(x0, y1, z0), P(x0, y1, z1), P(x0, y0, z1), color, layer, P(-1, 0, 0), P(0, 0, 1), grain, shift);
            if ((faces & Faces.Right) != 0) AddBoxFace(P(x1, y0, z0), P(x1, y1, z0), P(x1, y1, z1), P(x1, y0, z1), color, layer, P(1, 0, 0), P(0, 0, 1), grain, shift);
        }

        /// <summary>상자의 한 면. 결 방향이 면에 누워 있으면 텍스처의 위쪽을 결에 맞추고, 아니면(마구리) up 을 쓴다.</summary>
        private void AddBoxFace(Vertex3f a, Vertex3f b, Vertex3f c, Vertex3f d, Vertex3f color, float layer, Vertex3f normal, Vertex3f up, Vertex3f grain, float shift)
        {
            if (Length(grain) > 0.5f && Math.Abs(Dot(grain, normal)) < 0.5f) up = grain;
            AddFace(a, b, c, d, color, normal, Cross(up, normal), layer, shift, 0.0f);
        }

        /// <summary>벽 방향으로 선, 두께 없는 면 한 장. 앞뒤에서 모두 보인다</summary>
        protected void AddPanel(float x0, float x1, float y, float z0, float z1, Vertex3f color, float layer)
        {
            AddFace(P(x0, y, z0), P(x1, y, z0), P(x1, y, z1), P(x0, y, z1), color, P(0, -1, 0), AXIS_X, layer, 0.0f, 0.0f);
        }

        /// <summary>z = 0 에 놓인 윗면</summary>
        protected void AddTop(float halfX, float halfY, Vertex3f color, float layer)
        {
            AddFace(P(-halfX, -halfY, 0), P(halfX, -halfY, 0), P(halfX, halfY, 0), P(-halfX, halfY, 0), color, AXIS_Z, AXIS_X, layer, 0.0f, 0.0f);
        }

        /// <summary>기울어진 사각형 면</summary>
        /// <param name="outward">대강의 바깥쪽. 법선의 부호를 정한다</param>
        /// <param name="up">대강의 텍스처 위쪽. 면에 눕혀서 쓴다</param>
        /// <param name="centerU">a 와 b 의 가운데에 올 텍스처 가로 자리 (m). 없으면 위치에서 구한 그대로</param>
        /// <param name="startV">a 에 올 텍스처 세로 자리 (m, 아래로 +). 없으면 위치에서 구한 그대로</param>
        protected void AddSheet(Vertex3f a, Vertex3f b, Vertex3f c, Vertex3f d, Vertex3f color, float layer,
            Vertex3f outward, Vertex3f up, float? centerU = null, float? startV = null)
        {
            Vertex3f normal = Normalize(Cross(Sub(c, a), Sub(d, b)));
            if (Dot(normal, outward) < 0.0f) normal = Scale(normal, -1.0f);
            up = Normalize(Sub(up, Scale(normal, Dot(up, normal))));
            Vertex3f tangent = Cross(up, normal);

            float shiftU = centerU.HasValue ? centerU.Value - (Dot(a, tangent) + Dot(b, tangent)) * 0.5f : 0.0f;
            float shiftV = startV.HasValue ? startV.Value + Dot(a, up) : 0.0f;
            AddFace(a, b, c, d, color, normal, tangent, layer, shiftU, shiftV);
        }

        /// <summary>사각형 면</summary>
        /// <param name="normal">바깥쪽 법선 (길이 1)</param>
        /// <param name="tangent">텍스처의 가로 방향. 밖에서 볼 때 오른쪽 (길이 1)</param>
        /// <param name="layer">재질 번호 (없으면 `NO_LAYER`)</param>
        /// <param name="shiftU">텍스처를 가로로 미는 거리 (m)</param>
        /// <param name="shiftV">텍스처를 세로로 미는 거리 (m)</param>
        protected void AddFace(Vertex3f a, Vertex3f b, Vertex3f c, Vertex3f d, Vertex3f color, Vertex3f normal, Vertex3f tangent, float layer, float shiftU, float shiftV)
        {
            Vertex3f material = P(layer, shiftU, shiftV);
            uint first = (uint)VertexCount;
            AddVertex(a, color, normal, tangent, material);
            AddVertex(b, color, normal, tangent, material);
            AddVertex(c, color, normal, tangent, material);
            AddVertex(d, color, normal, tangent, material);

            _indices.Add(first);
            _indices.Add(first + 1);
            _indices.Add(first + 2);
            _indices.Add(first);
            _indices.Add(first + 2);
            _indices.Add(first + 3);
        }

        protected void AddVertex(Vertex3f p, Vertex3f color, Vertex3f normal, Vertex3f tangent, Vertex3f material)
        {
            AddVector(p);
            AddVector(color);
            AddVector(normal);
            AddVector(tangent);
            AddVector(material);
            AddVector(_hinge);
        }

        private void AddVector(Vertex3f v)
        {
            _vertices.Add(v.x);
            _vertices.Add(v.y);
            _vertices.Add(v.z);
        }

        /// <summary>꼭짓점이 지나는 자리를 몇 번으로 나눠 볼 것인가. 문짝이 아니면 0 (제자리만 본다)</summary>
        /// <param name="i">꼭짓점이 `_vertices` 에서 시작하는 자리</param>
        private int GetSwingSteps(int i)
        {
            return _vertices[i + FLOATS_PER_VERTEX - 1] != 0.0f ? SWING_STEPS : 0;
        }

        /// <summary>문을 step / `SWING_STEPS` 만큼 열었을 때 꼭짓점의 자리</summary>
        private void GetSwungPosition(int i, int step, out float x, out float y)
        {
            int hinge = i + FLOATS_PER_VERTEX - 3;
            double angle = _vertices[hinge + 2] * step / SWING_STEPS;
            float cos = (float)Math.Cos(angle), sin = (float)Math.Sin(angle);
            float dx = _vertices[i] - _vertices[hinge], dy = _vertices[i + 1] - _vertices[hinge + 1];
            x = _vertices[hinge] + dx * cos - dy * sin;
            y = _vertices[hinge + 1] + dx * sin + dy * cos;
        }

        /// <summary>텍스처에 곱하는 색을 밝거나 어둡게 한다. 1 을 넘어도 된다.</summary>
        protected static Vertex3f Shade(Vertex3f color, float amount) => Scale(color, amount);

        protected static Vertex3f P(float x, float y, float z) => new Vertex3f(x, y, z);

        protected static Vertex3f Add(Vertex3f a, Vertex3f b) => new Vertex3f(a.x + b.x, a.y + b.y, a.z + b.z);

        protected static Vertex3f Sub(Vertex3f a, Vertex3f b) => new Vertex3f(a.x - b.x, a.y - b.y, a.z - b.z);

        protected static Vertex3f Scale(Vertex3f a, float s) => new Vertex3f(a.x * s, a.y * s, a.z * s);

        protected static float Dot(Vertex3f a, Vertex3f b) => a.x * b.x + a.y * b.y + a.z * b.z;

        protected static Vertex3f Cross(Vertex3f a, Vertex3f b)
            => new Vertex3f(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);

        protected static float Length(Vertex3f a) => (float)Math.Sqrt(Dot(a, a));

        protected static Vertex3f Normalize(Vertex3f a) => Scale(a, 1.0f / Length(a));
    }
}
