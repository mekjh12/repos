using Common;
using Common.Abstractions;
using OpenGL;
using Structures;
using System;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>
    /// # 성벽 그리기 (RampartRenderer)
    /// 성벽의 토막마다 메시를 만들어 그린다. 재질과 조명은 구조물과 같다
    ///
    /// - 메시는 처음 보일 때 만든다. 거리마다 LOD 가 다르고, 멀어진 자세한 메시는 버린다
    /// - 먼 지형은 거친 높이로 그려지므로 꼭짓점마다 그만큼 옮긴다 (`StructureGround`)
    /// - HiZ 에도 그린다. 성벽 너머에 가려진 것을 거를 수 있다
    ///
    /// ! 메인 스레드 전용이다. GL 컨텍스트가 필요하다
    /// </summary>
    public sealed class RampartRenderer : IHiZDepthRenderer, IDisposable
    {
        private const float RENDER_DISTANCE = 6000.0f;      // 이보다 먼 토막은 그리지 않는다 (m)
        private const float DEPTH_DISTANCE = 400.0f;        // HiZ 에 그리는 거리 (m)
        private const int BUILDS_PER_FRAME = 4;             // 그릴 것이 이미 있을 때, 한 프레임에 새로 만드는 메시의 최대 수
        private const int LIFT_RETRY = 90;                  // 거친 높이를 읽지 못한 메시를 다시 만들기까지의 프레임 수

        private static readonly float[] LOD_DISTANCES = { 90.0f, 320.0f };      // 다음 LOD 로 바꾸는 거리 (m)
        private static readonly float[] KEEP_DISTANCES = { 180.0f, 640.0f };    // 이보다 멀면 그 LOD 의 메시를 버린다 (m)

        /// <summary>LOD 하나의 메시</summary>
        private struct Mesh
        {
            public uint Vao;            // 0 이면 아직 만들지 않았다
            public uint Vertices;       // 꼭짓점 버퍼
            public uint Indices;        // 번호 버퍼
            public int Count;           // 번호의 수
            public bool HasLift;        // 거친 높이를 모두 읽었는가
            public int BuiltFrame;      // 만든 프레임
        }

        /// <summary>그리는 토막</summary>
        private sealed class Item
        {
            public RampartMesher.Chunk Chunk;                                       // 모양
            public readonly Mesh[] Meshes = new Mesh[RampartMesher.LOD_COUNT];      // LOD 마다의 메시
        }

        private readonly RampartField _field;                   // 놓인 성벽
        private readonly StructureGround _ground;               // 화면에 그려지는 땅
        private readonly StructureRenderer _materials;          // 재질 텍스처를 가진 렌더러
        private readonly int _zoneSize;                         // 존 한 변 (m)
        private readonly RampartShader _colorShader;            // G-버퍼 셰이더
        private readonly RampartShader _depthShader;            // HiZ 셰이더
        private readonly RampartShader _shadowShader;           // 섀도맵 셰이더
        private readonly RampartMesher _mesher = new RampartMesher();                                                       // 메시 만들기
        private readonly Dictionary<RampartShape, List<Item>> _items = new Dictionary<RampartShape, List<Item>>();          // 모양마다의 토막
        private readonly List<RampartMesher.Chunk> _chunks = new List<RampartMesher.Chunk>();                               // 나눈 토막 (재사용)
        private readonly float[] _planes = new float[24];       // 프러스텀 평면 여섯 (크기를 맞추지 않은 것)
        private int _version = -1;                              // 토막을 나눌 때의 `RampartField.Version`
        private int _frame;                                     // 화면에 그린 횟수
        private int _buildsLeft;                                // 이번 프레임에 더 만들 수 있는 수
        private bool _isLiftRead;                               // 지금 만드는 메시가 거친 높이를 모두 읽었는가
        private Camera _camera;                                 // HiZ 를 그릴 카메라
        private bool _isDisposed;                               // 해제했는가. HiZ 와 창이 저마다 부른다

        /// <summary>마지막으로 화면에 그린 삼각형의 수</summary>
        public int DrawnTriangles { get; private set; }

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        public RampartRenderer(string projectPath, RampartField field, StructureGround ground, StructureRenderer materials, int zoneSize)
        {
            _field = field ?? throw new ArgumentNullException(nameof(field));
            _ground = ground ?? throw new ArgumentNullException(nameof(ground));
            _materials = materials ?? throw new ArgumentNullException(nameof(materials));
            _zoneSize = zoneSize;
            _colorShader = new RampartShader(projectPath, RampartPass.Color);
            _depthShader = new RampartShader(projectPath, RampartPass.Depth);
            _shadowShader = new RampartShader(projectPath, RampartPass.Shadow);
        }

        /// <summary>성벽을 G-버퍼에 그린다. 깊이 검사 같은 GL 상태는 부르는 쪽이 정한다. 그렸으면 면 제거가 켜져 있다.</summary>
        /// <param name="viewProj">가까운 지형과 같은 클립의 투영 x 뷰 행렬 (월드)</param>
        /// <param name="farViewProj">먼 지형과 같은 클립의 행렬</param>
        /// <param name="clipDepth">viewProj 의 클립의 `Camera.ClipDepth`</param>
        /// <param name="farClipDepth">farViewProj 의 클립의 `Camera.ClipDepth`</param>
        /// <param name="eye">카메라 위치 (월드)</param>
        public void Render(Matrix4x4f viewProj, Matrix4x4f farViewProj, Vertex2f clipDepth, Vertex2f farClipDepth, Vertex3f eye)
        {
            DrawnTriangles = 0;
            _frame++;
            _buildsLeft = BUILDS_PER_FRAME;
            Sync();
            if (_items.Count == 0) return;

            Gl.Enable(EnableCap.CullFace);
            Gl.CullFace(CullFaceMode.Back);
            _materials.BindMaterials();
            _colorShader.Bind();
            _colorShader.LoadGround(_ground, eye);
            _colorShader.LoadParallax(_materials.Parallax);
            DrawnTriangles = Draw(_colorShader, viewProj, farViewProj, clipDepth, farClipDepth, eye, RENDER_DISTANCE, 0);
            _colorShader.Unbind();
            ReleaseFar(eye);
        }

        /// <summary>성벽을 섀도맵에 그린다. 캐스케이드마다, 면 제거를 끈 상태로 부른다.</summary>
        /// <param name="lightViewProj">월드 기준의 광원 투영 x 뷰 행렬</param>
        /// <param name="eye">카메라 위치 (월드)</param>
        /// <param name="distance">카메라에서 이 거리 (수평, m) 안의 토막만 그린다</param>
        /// <param name="lodBias">화면의 LOD 보다 몇 단계 낮은 메시를 쓰는가</param>
        public void RenderShadow(Matrix4x4f lightViewProj, Vertex3f eye, float distance, int lodBias)
        {
            Sync();
            if (_items.Count == 0) return;

            _shadowShader.Bind();
            _shadowShader.LoadGround(_ground, eye);
            Draw(_shadowShader, lightViewProj, lightViewProj, new Vertex2f(), new Vertex2f(), eye, distance, lodBias);
            _shadowShader.Unbind();
        }

        /// <summary>HiZ 를 그릴 카메라를 받는다.</summary>
        public void Update(Camera camera)
        {
            _camera = camera;
        }

        /// <summary>묶여 있는 HiZ 깊이 버퍼에 이어 그린다.</summary>
        public void Render(float duration)
        {
            if (_camera == null || _isDisposed) return;
            Sync();
            if (_items.Count == 0) return;

            Gl.Disable(EnableCap.CullFace);
            Matrix4x4f viewProj = _camera.VPMatrix;
            _depthShader.Bind();
            _depthShader.LoadGround(_ground, _camera.Position);
            Draw(_depthShader, viewProj, viewProj, new Vertex2f(), new Vertex2f(), _camera.Position, DEPTH_DISTANCE, 0);
            _depthShader.Unbind();
        }

        /// <summary>GL 자원을 해제한다.</summary>
        public void Dispose()
        {
            if (_isDisposed) return;
            _isDisposed = true;
            foreach (List<Item> items in _items.Values) foreach (Item item in items) Release(item);
            _items.Clear();
            _colorShader.Dispose();
            _depthShader.Dispose();
            _shadowShader.Dispose();
        }

        /// <summary>바뀐 성벽의 토막을 다시 나눈다.</summary>
        private void Sync()
        {
            if (_version == _field.Version) return;
            _version = _field.Version;

            HashSet<RampartShape> live = new HashSet<RampartShape>(_field.Shapes);
            List<RampartShape> gone = new List<RampartShape>();
            foreach (RampartShape shape in _items.Keys) if (!live.Contains(shape)) gone.Add(shape);
            foreach (RampartShape shape in gone)
            {
                foreach (Item item in _items[shape]) Release(item);
                _items.Remove(shape);
            }
            foreach (RampartShape shape in _field.Shapes)
            {
                if (_items.ContainsKey(shape)) continue;
                _chunks.Clear();
                RampartMesher.Split(shape, _chunks);
                _items[shape] = _chunks.ConvertAll(chunk => new Item { Chunk = chunk });
            }
        }

        /// <summary>보이는 토막을 모두 그리고 삼각형의 수를 돌려준다.</summary>
        private int Draw(RampartShader shader, Matrix4x4f viewProj, Matrix4x4f farViewProj, Vertex2f clipDepth, Vertex2f farClipDepth, Vertex3f eye, float distance, int lodBias)
        {
            int triangles = 0;
            foreach (List<Item> items in _items.Values)
            {
                foreach (Item item in items)
                {
                    RampartMesher.Chunk chunk = item.Chunk;
                    float dx = (float)(eye.x - chunk.X), dy = (float)(eye.y - chunk.Y), away = Math.Max(0.0f, (float)Math.Sqrt(dx * dx + dy * dy) - chunk.Radius);
                    if (away > distance) continue;

                    // 깊이를 비교할 수 있게, 그 자리의 지형을 그린 것과 같은 클립을 쓴다
                    int zoneX = (int)Math.Floor(chunk.X / _zoneSize), zoneY = (int)Math.Floor(chunk.Y / _zoneSize);
                    bool isNearGround = _ground.IsHighDrawn(zoneX, zoneY, _zoneSize);
                    Matrix4x4f matrix = StructureRenderer.GetZoneMatrix(isNearGround ? viewProj : farViewProj, isNearGround ? clipDepth : farClipDepth, (float)chunk.X, (float)chunk.Y);
                    if (!IsVisible(matrix, chunk, isNearGround)) continue;

                    int lod = Math.Min(RampartMesher.LOD_COUNT - 1, (away > LOD_DISTANCES[1] ? 2 : away > LOD_DISTANCES[0] ? 1 : 0) + lodBias);
                    lod = Prepare(item, lod);
                    Mesh mesh = item.Meshes[lod];
                    shader.LoadChunk(matrix, new Vertex3f(dx, dy, eye.z), _ground.GetZoneBlend(zoneX, zoneY));
                    Gl.BindVertexArray(mesh.Vao);
                    Gl.DrawElements(PrimitiveType.Triangles, mesh.Count, DrawElementsType.UnsignedShort, IntPtr.Zero);
                    triangles += mesh.Count / 3;
                }
            }
            Gl.BindVertexArray(0);
            return triangles;
        }

        /// <summary>그릴 메시를 준비하고 그 LOD 를 돌려준다. 만드는 일이 몰리면 이미 있는 다른 LOD 를 그린다</summary>
        private int Prepare(Item item, int lod)
        {
            Mesh mesh = item.Meshes[lod];
            bool isStale = mesh.Vao != 0 && !mesh.HasLift && _frame - mesh.BuiltFrame > LIFT_RETRY;
            if (mesh.Vao != 0 && !isStale) return lod;

            if (_buildsLeft <= 0)
            {
                if (mesh.Vao != 0) return lod;
                for (int i = 0; i < RampartMesher.LOD_COUNT; i++) if (item.Meshes[i].Vao != 0) return i;
            }
            _buildsLeft--;
            Release(ref item.Meshes[lod]);
            Build(item, lod);
            return lod;
        }

        private void Build(Item item, int lod)
        {
            const int STRIDE = RampartMesher.Vertex.SIZE;
            _isLiftRead = true;
            _mesher.Build(item.Chunk, lod, GetLift);
            Mesh mesh = new Mesh
            {
                Vao = Gl.GenVertexArray(),
                Vertices = Gl.GenBuffer(),
                Indices = Gl.GenBuffer(),
                Count = _mesher.IndexCount,
                HasLift = _isLiftRead,
                BuiltFrame = _frame
            };
            Gl.BindVertexArray(mesh.Vao);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, mesh.Vertices);
            StructureInstanceBuffer.SetData(BufferTarget.ArrayBuffer, _mesher.Vertices, _mesher.VertexCount * STRIDE, BufferUsage.StaticDraw);
            Gl.VertexAttribPointer(0, 3, VertexAttribType.Float, false, STRIDE, IntPtr.Zero);
            Gl.VertexAttribPointer(1, 3, VertexAttribType.Float, false, STRIDE, (IntPtr)12);
            Gl.VertexAttribPointer(2, 4, VertexAttribType.UnsignedByte, true, STRIDE, (IntPtr)24);
            Gl.VertexAttribPointer(3, 3, VertexAttribType.Byte, true, STRIDE, (IntPtr)28);
            Gl.VertexAttribPointer(4, 3, VertexAttribType.Byte, true, STRIDE, (IntPtr)32);
            for (uint i = 0; i < 5; i++) Gl.EnableVertexAttribArray(i);
            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, mesh.Indices);
            StructureInstanceBuffer.SetData(BufferTarget.ElementArrayBuffer, _mesher.Indices, _mesher.IndexCount * sizeof(ushort), BufferUsage.StaticDraw);
            Gl.BindVertexArray(0);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);
            item.Meshes[lod] = mesh;
        }

        /// <summary>그 자리의 땅에서 거친 땅까지의 높이. 거친 땅을 아직 읽을 수 없으면 0 이고, 나중에 다시 만든다</summary>
        private float GetLift(double worldX, double worldY, float ground)
        {
            float? low = _ground.GetLow((float)worldX, (float)worldY);
            if (!low.HasValue) _isLiftRead = false;
            return low.HasValue ? low.Value - ground : 0.0f;
        }

        /// <summary>멀어진 토막의 자세한 메시를 버린다.</summary>
        private void ReleaseFar(Vertex3f eye)
        {
            if (_frame % 60 != 0) return;
            foreach (List<Item> items in _items.Values)
            {
                foreach (Item item in items)
                {
                    float dx = (float)(eye.x - item.Chunk.X), dy = (float)(eye.y - item.Chunk.Y), away = (float)Math.Sqrt(dx * dx + dy * dy) - item.Chunk.Radius;
                    for (int i = 0; i < KEEP_DISTANCES.Length; i++) if (away > KEEP_DISTANCES[i]) Release(ref item.Meshes[i]);
                }
            }
        }

        /// <summary>토막을 감싼 상자가 화면에 걸치는가</summary>
        private bool IsVisible(Matrix4x4f matrix, RampartMesher.Chunk chunk, bool isNearGround)
        {
            const float FAR_LIFT = 80.0f;       // 거친 땅이 그려지는 곳에서 높이를 더 넉넉히 보는 폭 (m)
            float slack = isNearGround ? FAR_LIFT * 0.25f : FAR_LIFT, minZ = chunk.MinZ - slack, maxZ = chunk.MaxZ + slack;
            for (uint i = 0; i < 4; i++)        // 좌, 우, 하, 상
            {
                float sign = i % 2 == 0 ? 1.0f : -1.0f;
                float x = matrix[0, 3] + sign * matrix[0, i / 2], y = matrix[1, 3] + sign * matrix[1, i / 2], z = matrix[2, 3] + sign * matrix[2, i / 2], w = matrix[3, 3] + sign * matrix[3, i / 2];
                if (Math.Abs(x) * chunk.Radius + Math.Abs(y) * chunk.Radius + Math.Max(z * minZ, z * maxZ) + w < 0.0f) return false;
            }
            return true;
        }

        private static void Release(Item item)
        {
            for (int i = 0; i < item.Meshes.Length; i++) Release(ref item.Meshes[i]);
        }

        private static void Release(ref Mesh mesh)
        {
            if (mesh.Vao != 0)
            {
                Gl.DeleteVertexArrays(mesh.Vao);
                Gl.DeleteBuffers(mesh.Vertices, mesh.Indices);
            }
            mesh = new Mesh();
        }
    }
}
