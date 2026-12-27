using Common.Abstractions;
using OpenGL;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Terrain.Farm;
using Terrain.Streamer;

namespace Structures
{
    /// <summary>
    /// # 절벽 (CliffRenderer)
    /// 캐릭터 둘레의 존에서 절벽을 찾아 메시로 만들고 그린다. 모양은 `CliffShape`, 메시는 `CliffMesher` 가 만든다
    ///
    /// ## 만들기
    /// - 정밀한 높이가 올라온 존만, 가까운 것부터 한다. 땅은 메인 스레드에서 베끼고 나머지는 백그라운드에서 한다
    /// - 존 둘레의 땅을 파거나 닦으면, 또는 이웃 존이 새로 올라오면 다시 만든다. 다 만들 때까지는 앞의 것을 그린다
    /// - 길에서 `WAY_GAP`, 집과 담장에서 `STRUCTURE_GAP`, 논밭에서 `FARM_GAP` 안으로는 기둥이 나오지 않는다. 절벽 곁에 집을 지으면 그 존만 다시 만든다
    /// - 저장하지 않는다. 같은 땅에서는 언제나 같은 절벽이 나온다
    ///
    /// ## 그리기
    /// - 존을 64 m 타일로 나누어, 화면에 들어온 타일만 거리에 맞는 LOD 로 그린다
    /// - 정밀한 땅이 거친 땅으로 바뀌는 곳(약 900 m)에서 점점이 사라진다. 그 밖은 땅의 그림뿐이다
    ///
    /// ---
    /// > 원래의 땅은 그대로 있다. 절벽 메시가 그 앞을 덮는다
    /// > 재질은 구조물 렌더러의 것을 함께 쓴다 (`StructureRenderer.BindMaterials`)
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class CliffRenderer : IDisposable
    {
        private const int RADIUS = ZoneStreamer.RADIUS_NORMAL;          // 만드는 거리 (존)
        private const int MAX_TASKS = 2;                                // 함께 만드는 존의 수
        private const int REST_FRAMES = 8;                              // 만들 것이 없을 때 다시 살피기까지 쉬는 프레임 수
        private const float WAY_GAP = 3.0f;                             // 길에서 비워 두는 거리 (m)
        private const float STRUCTURE_GAP = 2.5f;                       // 집과 담장에서 비워 두는 거리 (m)
        private const float FARM_GAP = 2.0f;                            // 논밭에서 비워 두는 거리 (m)
        private const float SOFT_GAP = 6.0f;                            // 비워 둔 곳에서 온전한 기둥까지 이어지는 거리 (m)
        private static readonly float[] LOD_DISTANCES = { 110.0f, 300.0f };     // LOD 를 바꾸는 거리 (타일의 상자까지, m)

        /// <summary>존 하나의 절벽</summary>
        private sealed class Zone
        {
            public int Stamp;                   // 만들 때의 `GetStamp`
            public int CoverVersion;            // 만들 때의 둘레 구조물의 버전
            public CliffShape Shape;            // 모양. 절벽이 없으면 null
            public List<CliffMesher.Tile> Tiles = new List<CliffMesher.Tile>();     // 타일
            public uint Vao;                    // 0 이면 그릴 것이 없다
            public uint Vertices;               // 꼭짓점 버퍼
            public uint Indices;                // 인덱스 버퍼
        }

        /// <summary>백그라운드에서 만든 것</summary>
        private struct Baked
        {
            public int ZoneX;                   // 존 X
            public int ZoneY;                   // 존 Y
            public int Stamp;                   // 만들기 시작할 때의 `GetStamp`
            public int CoverVersion;            // 만들기 시작할 때의 둘레 구조물의 버전
            public CliffShape Shape;            // 모양
            public CliffMesher.Result Mesh;     // 메시. 만들다 실패했으면 null
        }

        private readonly TerrainStreamingManager2 _terrain;             // 지형
        private readonly StructureStore _store;                         // 구조물 저장소
        private readonly IGroundCover _cover;                           // 구조물의 버전
        private readonly FarmStore _farms;                              // 논밭
        private readonly StructureGround _ground;                       // 화면에 그려지는 땅
        private readonly StructureRenderer _materials;                  // 재질을 빌리는 렌더러
        private readonly CliffShader _shader;                           // G-버퍼 셰이더
        private readonly CliffShader _shadowShader;                     // 섀도맵 셰이더
        private readonly int _zoneSize;                                 // 존 한 변 (m)
        private readonly Dictionary<(int, int), Zone> _zones = new Dictionary<(int, int), Zone>();      // 만든 존
        private readonly HashSet<(int, int)> _baking = new HashSet<(int, int)>();                       // 만드는 중인 존
        private readonly ConcurrentQueue<Baked> _baked = new ConcurrentQueue<Baked>();                  // 다 만든 것
        private readonly List<(int, int)> _keys = new List<(int, int)>();                               // 치울 존 (재사용)
        private readonly List<Piece> _pieces = new List<Piece>();       // 둘레의 조각 (재사용)
        private readonly List<Building> _buildings = new List<Building>();      // 둘레의 건물 (재사용)
        private readonly float[] _planes = new float[24];               // 존 원점 기준 프러스텀 평면 여섯 (재사용)
        private int _rest;                                              // 남은 쉬는 프레임 수
        private bool _isDisposed;                                       // 끝냈는가

        /// <summary>절벽을 그리고 부딪히게 하는가</summary>
        public bool IsEnabled { get; set; } = true;

        /// <summary>돌기둥이 튀어나오는 정도 (배). 0 이면 만들지 않는다. 처음에 한 번만 정한다</summary>
        public float Strength { get; set; } = 1.0f;

        /// <summary>마지막으로 화면에 그린 삼각형의 수</summary>
        public int DrawnTriangles { get; private set; }

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요)
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        /// <param name="terrain">지형</param>
        /// <param name="ground">화면에 그려지는 땅</param>
        /// <param name="materials">구조물 렌더러. 바위의 재질을 빌린다</param>
        /// <param name="store">구조물 저장소. 집 둘레를 비우는 데 쓴다</param>
        /// <param name="cover">구조물이 바뀌었는지 묻는 곳</param>
        /// <param name="farms">논밭</param>
        public CliffRenderer(string projectPath, TerrainStreamingManager2 terrain, StructureGround ground, StructureRenderer materials,
            StructureStore store, IGroundCover cover, FarmStore farms)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _cover = cover ?? throw new ArgumentNullException(nameof(cover));
            _farms = farms ?? throw new ArgumentNullException(nameof(farms));
            _terrain = terrain ?? throw new ArgumentNullException(nameof(terrain));
            _ground = ground ?? throw new ArgumentNullException(nameof(ground));
            _materials = materials ?? throw new ArgumentNullException(nameof(materials));
            _zoneSize = store.ZoneSize;
            _shader = new CliffShader(projectPath, false);
            _shadowShader = new CliffShader(projectPath, true);
        }

        /// <summary>다 만든 존을 올리고, 멀어진 존을 치우고, 새로 만들 존을 맡긴다. 매 프레임 부른다.</summary>
        /// <param name="worldX">캐릭터의 월드 X</param>
        /// <param name="worldY">캐릭터의 월드 Y</param>
        public void Update(float worldX, float worldY)
        {
            if (Strength <= 0.0f) return;
            if (_baked.TryDequeue(out Baked baked)) Accept(baked);      // 올리는 일이 몰리지 않게 한 프레임에 하나만 한다
            if (_baking.Count >= MAX_TASKS || _rest-- > 0) return;

            _rest = 0;
            int centerX = (int)Math.Floor(worldX / _zoneSize), centerY = (int)Math.Floor(worldY / _zoneSize);
            RemoveFar(centerX, centerY);
            for (int radius = 0; radius <= RADIUS; radius++)
            {
                for (int dy = -radius; dy <= radius; dy++)
                {
                    for (int dx = -radius; dx <= radius; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius) continue;

                        int zoneX = centerX + dx, zoneY = centerY + dy;
                        if (!HasHeight(zoneX, zoneY) || _baking.Contains((zoneX, zoneY))) continue;
                        int stamp = GetStamp(zoneX, zoneY);
                        if (_zones.TryGetValue((zoneX, zoneY), out Zone zone) && zone.Stamp == stamp
                            && (zone.Shape == null || zone.CoverVersion == _cover.GetVersion(zoneX, zoneY))) continue;

                        Bake(zoneX, zoneY, stamp);
                        return;
                    }
                }
            }
            _rest = REST_FRAMES;
        }

        /// <summary>절벽을 G-버퍼에 그린다. 깊이 검사, 클립 범위 같은 GL 상태는 부르는 쪽이 정한다.</summary>
        /// <param name="viewProj">월드 기준의 투영 x 뷰 행렬. 가까운 지형과 같은 클립이어야 한다</param>
        /// <param name="eye">카메라 위치 (월드)</param>
        public void Render(Matrix4x4f viewProj, Vertex3f eye)
        {
            DrawnTriangles = 0;
            if (!IsEnabled || _zones.Count == 0) return;

            bool isCulled = Gl.IsEnabled(EnableCap.CullFace);
            Gl.Disable(EnableCap.CullFace);
            _materials.BindMaterials();
            _shader.Bind();
            _shader.LoadGround(_ground, eye);
            DrawnTriangles = Draw(_shader, viewProj, eye, float.MaxValue, 0);
            _shader.Unbind();
            if (isCulled) Gl.Enable(EnableCap.CullFace);
        }

        /// <summary>절벽을 섀도맵에 그린다. 캐스케이드마다 부른다. 면 제거를 끈 상태로 부른다.</summary>
        /// <param name="lightViewProj">월드 기준의 광원 투영 x 뷰 행렬</param>
        /// <param name="eye">카메라 위치 (월드)</param>
        /// <param name="distance">카메라에서 이 거리 (수평, m) 안의 타일만 그린다</param>
        /// <param name="lodBias">화면의 LOD 보다 몇 단계 낮은 메시를 쓰는가</param>
        public void RenderShadow(Matrix4x4f lightViewProj, Vertex3f eye, float distance, int lodBias)
        {
            if (!IsEnabled || _zones.Count == 0) return;

            _shadowShader.Bind();
            Draw(_shadowShader, lightViewProj, eye, distance, lodBias);
            _shadowShader.Unbind();
        }

        /// <summary>maxTopZ 이하에서 디딜 수 있는, 땅보다 높은 바위의 윗면. 없으면 null.</summary>
        public float? GetSupportHeight(float worldX, float worldY, float maxTopZ)
        {
            CliffShape shape = FindShape(worldX, worldY);
            return shape == null ? null : CliffCollision.GetSupportHeight(shape, worldX, worldY, maxTopZ);
        }

        /// <summary>세운 원기둥(캐릭터)을 절벽 밖으로 민다. 부딪히지 않았으면 false 이고 위치는 입력 그대로이다.</summary>
        /// <param name="footZ">발 높이 (월드)</param>
        /// <param name="height">키 (m)</param>
        /// <param name="radius">반지름 (m)</param>
        /// <param name="stepHeight">걸어서 올라서는 턱의 높이 (m)</param>
        public bool ResolveCircle(float worldX, float worldY, float footZ, float height, float radius, float stepHeight, out float resolvedX, out float resolvedY)
        {
            const int ITERATIONS = 3;       // 좁은 틈에서 양쪽에 닿을 때 되풀이하는 최대 횟수
            resolvedX = worldX;
            resolvedY = worldY;
            CliffShape shape = FindShape(worldX, worldY);
            if (shape == null) return false;

            bool isHit = false;
            for (int i = 0; i < ITERATIONS; i++)
            {
                if (!CliffCollision.PushOut(shape, ref resolvedX, ref resolvedY, footZ + stepHeight, footZ + height, radius)) break;
                isHit = true;
            }
            return isHit;
        }

        /// <summary>GL 자원을 해제한다. 만들던 것은 버린다.</summary>
        public void Dispose()
        {
            _isDisposed = true;
            foreach (Zone zone in _zones.Values) Release(zone);
            _zones.Clear();
            _shader.Dispose();
            _shadowShader.Dispose();
        }

        /// <summary>존 하나를 백그라운드에서 만들도록 맡긴다.</summary>
        private void Bake(int zoneX, int zoneY, int stamp)
        {
            int side = _zoneSize + 2 * CliffShape.MARGIN + 1, originX = zoneX * _zoneSize - CliffShape.MARGIN, originY = zoneY * _zoneSize - CliffShape.MARGIN;
            float[] heights = new float[side * side];
            _terrain.NearZoneStreamer.CopyHeights(originX, originY, side, heights);
            float fallback = _terrain.SampleHeight((zoneX + 0.5f) * _zoneSize, (zoneY + 0.5f) * _zoneSize) ?? 0.0f;
            for (int i = 0; i < heights.Length; i++)
                if (float.IsNaN(heights[i])) heights[i] = fallback = _terrain.SampleHeight(originX + i % side, originY + i / side) ?? fallback;     // 창의 바깥은 거친 높이로 채운다

            float strength = Strength;
            List<Footprint> areas = CollectAreas(zoneX, zoneY);
            List<FarmPlot> plots = CollectPlots(zoneX, zoneY);
            FeatureField ways = new FeatureField(_terrain.MidFeaturePack);
            int coverVersion = _cover.GetVersion(zoneX, zoneY);
            int zoneSize = _zoneSize;
            _baking.Add((zoneX, zoneY));
            Task.Run(() =>
            {
                Baked baked = new Baked { ZoneX = zoneX, ZoneY = zoneY, Stamp = stamp, CoverVersion = coverVersion };
                try
                {
                    bool isRead = false;
                    CliffShape shape = new CliffShape(heights, originX, originY, side, strength, (x, y) =>
                    {
                        // 절벽이 있는 존만 길의 그림을 읽는다
                        while (!isRead && !(isRead = ways.Prepare(originX + side * 0.5, originY + side * 0.5, side * 0.5f))) Thread.Sleep(2);
                        return GetKeep(x, y, ways, areas, plots);
                    });
                    baked.Mesh = CliffMesher.Build(shape, zoneX, zoneY, zoneSize);
                    baked.Shape = shape.HasCliff ? shape : null;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Cliff] 존 ({zoneX}, {zoneY}) 의 절벽을 만들지 못함: {ex.Message}");
                }
                if (!_isDisposed) _baked.Enqueue(baked);
            });
        }

        /// <summary>존 둘레의 집과, 땅에 닿은 조각의 자리. 바위는 뺀다</summary>
        private List<Footprint> CollectAreas(int zoneX, int zoneY)
        {
            List<Footprint> areas = new List<Footprint>();
            float reach = _zoneSize * 0.5f + CliffShape.MARGIN;
            double centerX = (zoneX + 0.5) * _zoneSize, centerY = (zoneY + 0.5) * _zoneSize;
            _store.CollectBuildingsNear(centerX, centerY, reach, reach, _buildings);
            for (int i = 0; i < _buildings.Count; i++) areas.Add(Footprint.Of(_buildings[i], _zoneSize));
            _store.CollectNear(centerX, centerY, reach, reach, _pieces);
            for (int i = 0; i < _pieces.Count; i++)
                if (_pieces[i].IsGrounded && !_pieces[i].Kind.IsRock) areas.Add(Footprint.Of(_pieces[i], _zoneSize));
            return areas;
        }

        /// <summary>존과 이웃 존에 닿는 배미</summary>
        private List<FarmPlot> CollectPlots(int zoneX, int zoneY)
        {
            HashSet<FarmPlot> plots = new HashSet<FarmPlot>();
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    ZoneFarm farm = _farms.Find(zoneX + dx, zoneY + dy);
                    if (farm != null) plots.UnionWith(farm.Plots);
                }
            }
            return new List<FarmPlot>(plots);
        }

        /// <summary>그 자리에 기둥이 나와도 되는 정도. 길, 집, 논밭에 가까우면 0 이다 (백그라운드에서 부른다)</summary>
        private static float GetKeep(float x, float y, FeatureField ways, List<Footprint> areas, List<FarmPlot> plots)
        {
            float free = VillageGround.GetWayDistance(ways.Sample(x, y)) - WAY_GAP;
            Footprint here = new Footprint(x, y, 0.0f, 0.0f, 0.0f);
            for (int i = 0; i < areas.Count && free > 0.0f; i++)
            {
                float reach = STRUCTURE_GAP + SOFT_GAP + areas[i].HalfX + areas[i].HalfY;
                if (Math.Abs(areas[i].X - x) > reach || Math.Abs(areas[i].Y - y) > reach) continue;
                if (here.IsOverlapping(areas[i], -STRUCTURE_GAP)) return 0.0f;
                if (here.IsOverlapping(areas[i], -STRUCTURE_GAP - SOFT_GAP * 0.5f)) free = Math.Min(free, SOFT_GAP * 0.4f);
            }
            for (int i = 0; i < plots.Count && free > 0.0f; i++)
                if (plots[i].IsNear(x, y, FARM_GAP)) return 0.0f;
            return Math.Max(0.0f, Math.Min(1.0f, free / SOFT_GAP));
        }

        /// <summary>다 만든 존을 GPU 에 올리고 앞의 것을 치운다.</summary>
        private void Accept(Baked baked)
        {
            (int, int) key = (baked.ZoneX, baked.ZoneY);
            _baking.Remove(key);
            _rest = 0;
            if (_zones.TryGetValue(key, out Zone old)) Release(old);

            Zone zone = new Zone { Stamp = baked.Stamp, CoverVersion = baked.CoverVersion, Shape = baked.Shape };
            _zones[key] = zone;
            if (baked.Mesh == null || baked.Mesh.Indices.Count == 0) return;

            const int STRIDE = CliffMesher.FLOATS_PER_VERTEX * sizeof(float);
            zone.Tiles = baked.Mesh.Tiles;
            zone.Vao = Gl.GenVertexArray();
            zone.Vertices = Gl.GenBuffer();
            zone.Indices = Gl.GenBuffer();
            Gl.BindVertexArray(zone.Vao);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, zone.Vertices);
            float[] vertices = baked.Mesh.Vertices.ToArray();
            StructureInstanceBuffer.SetData(BufferTarget.ArrayBuffer, vertices, vertices.Length * sizeof(float), BufferUsage.StaticDraw);
            for (uint i = 0; i < 3; i++)
            {
                Gl.VertexAttribPointer(i, 3, VertexAttribType.Float, false, STRIDE, (IntPtr)(i * 3 * sizeof(float)));
                Gl.EnableVertexAttribArray(i);
            }
            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, zone.Indices);
            uint[] indices = baked.Mesh.Indices.ToArray();
            StructureInstanceBuffer.SetData(BufferTarget.ElementArrayBuffer, indices, indices.Length * sizeof(uint), BufferUsage.StaticDraw);
            Gl.BindVertexArray(0);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);
            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, 0);
        }

        /// <summary>화면(또는 광원)에 들어온 타일을 그리고 삼각형의 수를 돌려준다.</summary>
        private int Draw(CliffShader shader, Matrix4x4f viewProj, Vertex3f eye, float distance, int lodBias)
        {
            int triangles = 0;
            foreach (KeyValuePair<(int, int), Zone> pair in _zones)
            {
                Zone zone = pair.Value;
                (int zoneX, int zoneY) = pair.Key;
                if (zone.Vao == 0 || !_ground.IsHighDrawn(zoneX, zoneY, _zoneSize)) continue;       // 거친 땅이 그려지는 존에서는 어긋난다

                float originX = zoneX * _zoneSize, originY = zoneY * _zoneSize;
                Vertex3f localEye = new Vertex3f(eye.x - originX, eye.y - originY, eye.z);
                Matrix4x4f zoneToWorld = Matrix4x4f.Identity;
                zoneToWorld.Translate(originX, originY, 0.0f);
                Matrix4x4f matrix = viewProj * zoneToWorld;
                FillPlanes(matrix);

                bool isBound = false;
                foreach (CliffMesher.Tile tile in zone.Tiles)
                {
                    float away = GetDistance(tile, localEye);
                    if (away > distance || !IsVisible(tile)) continue;

                    int lod = away > LOD_DISTANCES[1] ? 2 : away > LOD_DISTANCES[0] ? 1 : 0;
                    lod = Math.Min(CliffMesher.LOD_COUNT - 1, lod + lodBias);
                    if (tile.Count[lod] == 0) continue;
                    if (!isBound)
                    {
                        isBound = true;
                        shader.LoadZone(matrix, localEye.x, localEye.y, _ground.GetZoneBlend(zoneX, zoneY));
                        Gl.BindVertexArray(zone.Vao);
                    }
                    Gl.DrawElements(PrimitiveType.Triangles, tile.Count[lod], DrawElementsType.UnsignedInt, (IntPtr)(tile.First[lod] * sizeof(uint)));
                    triangles += tile.Count[lod] / 3;
                }
            }
            Gl.BindVertexArray(0);
            return triangles;
        }

        /// <summary>존을 다시 만들어야 하는지 알아보는 값: 둘레의 땅이 바뀐 것과, 이웃의 높이가 올라왔는가</summary>
        private int GetStamp(int zoneX, int zoneY)
        {
            int stamp = 17;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    stamp = unchecked(stamp * 31 + _terrain.GetZoneEditVersion(zoneX + dx, zoneY + dy) * 2 + (HasHeight(zoneX + dx, zoneY + dy) ? 1 : 0));
            return stamp;
        }

        private bool HasHeight(int zoneX, int zoneY)
        {
            return _terrain.SampleZoneHeight((zoneX + 0.5f) * _zoneSize, (zoneY + 0.5f) * _zoneSize).HasValue;
        }

        private CliffShape FindShape(float worldX, float worldY)
        {
            if (!IsEnabled) return null;
            return _zones.TryGetValue(((int)Math.Floor(worldX / _zoneSize), (int)Math.Floor(worldY / _zoneSize)), out Zone zone) ? zone.Shape : null;
        }

        private void RemoveFar(int centerX, int centerY)
        {
            _keys.Clear();
            foreach ((int x, int y) key in _zones.Keys)
                if (Math.Max(Math.Abs(key.x - centerX), Math.Abs(key.y - centerY)) > RADIUS + 1) _keys.Add(key);
            foreach ((int, int) key in _keys)
            {
                Release(_zones[key]);
                _zones.Remove(key);
            }
        }

        /// <summary>행렬에서 프러스텀 평면 여섯을 뽑는다. 크기는 맞추지 않는다 (부호만 본다)</summary>
        private void FillPlanes(Matrix4x4f matrix)
        {
            for (uint i = 0; i < 6; i++)
            {
                float sign = i % 2 == 0 ? 1.0f : -1.0f;
                for (uint column = 0; column < 4; column++) _planes[i * 4 + column] = matrix[column, 3] + sign * matrix[column, i / 2];
            }
        }

        private bool IsVisible(CliffMesher.Tile tile)
        {
            for (int i = 0; i < 24; i += 4)
            {
                float x = _planes[i] > 0.0f ? tile.MaxX : tile.MinX, y = _planes[i + 1] > 0.0f ? tile.MaxY : tile.MinY, z = _planes[i + 2] > 0.0f ? tile.MaxZ : tile.MinZ;
                if (_planes[i] * x + _planes[i + 1] * y + _planes[i + 2] * z + _planes[i + 3] < 0.0f) return false;
            }
            return true;
        }

        /// <summary>타일의 상자까지의 거리 (m)</summary>
        private static float GetDistance(CliffMesher.Tile tile, Vertex3f eye)
        {
            float dx = Math.Max(0.0f, Math.Max(tile.MinX - eye.x, eye.x - tile.MaxX));
            float dy = Math.Max(0.0f, Math.Max(tile.MinY - eye.y, eye.y - tile.MaxY));
            float dz = Math.Max(0.0f, Math.Max(tile.MinZ - eye.z, eye.z - tile.MaxZ));
            return (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        private static void Release(Zone zone)
        {
            if (zone.Vao != 0) Gl.DeleteVertexArrays(zone.Vao);
            if (zone.Vertices != 0) Gl.DeleteBuffers(zone.Vertices, zone.Indices);
            zone.Vao = zone.Vertices = zone.Indices = 0;
        }
    }
}
