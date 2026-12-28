using Common.Abstractions;
using OpenGL;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Terrain.Farm;
using Terrain.Streamer;

namespace Structures
{
    /// <summary>
    /// # 절벽 (CliffRenderer)
    /// 캐릭터 둘레의 존에서 절벽을 찾아 메시로 만들고 그린다. 모양은 `CliffShape`, 메시는 `CliffMesher` 가 만든다
    ///
    /// ## 만들기
    /// - 가까운 것부터 한다. 땅은 메인 스레드에서 베끼고, 나머지는 우선순위가 낮은 스레드 하나가 한다
    /// - 거리에 맞는 LOD 만 만든다. 가까워지면 더 자세히 다시 만들고, 멀어져도 만들어 둔 것은 그대로 쓴다
    ///
    /// | 캐릭터에서 (존) | 만드는 LOD | 부딪히기 |
    /// |---|---|---|
    /// | 0 ~ 1 | 0, 1, 2 | O |
    /// | 2 | 1, 2 | |
    /// | 3 | 2 | |
    ///
    /// - 이웃 존의 땅과 구조물까지 다 올라온 뒤에 만든다. 올라오는 도중에 만들면 두 번 세 번 다시 만들게 된다
    /// - 존 둘레의 땅을 파거나 닦으면, 절벽 곁에 집을 지으면 그 존만 다시 만든다. 다 만들 때까지는 앞의 것을 그린다
    /// - 길에서 `WAY_GAP`, 집과 담장에서 `STRUCTURE_GAP`, 논밭에서 `FARM_GAP` 안으로는 기둥이 나오지 않는다
    /// - 같은 땅에서는 언제나 같은 절벽이 나온다. 만든 것은 존마다 파일로 남겨 두고 다음에는 읽기만 한다 (`CliffCache`)
    /// - 손으로 세운 절벽(`CragStore`)도 같은 메시에 함께 만든다. 놓거나 지우면 기다리지 않고 그 둘레의 존을 다시 만든다
    ///
    /// ## 그리기
    /// - 존을 64 m 타일로 나누어, 화면에 들어온 타일만 거리에 맞는 LOD 로, 가까운 것부터 그린다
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
        private const int SHAPE_RADIUS = 1;                             // 부딪히는 모양을 만드는 거리 (존)
        private const int SETTLED_RADIUS = RADIUS - 1;                  // 이웃까지 다 올라오기를 기다리는 거리 (존). 그 밖은 이웃이 올라오지 않는다
        private const int MAX_JOBS = 2;                                 // 맡겨 두는 존의 수
        private const int REST_FRAMES = 8;                              // 다시 살피기까지 쉬는 프레임 수
        private const int STEADY_SCANS = 8;                             // 땅이나 구조물이 바뀐 존은 이만큼 살피는 동안 그대로일 때 다시 만든다 (약 1초)
        private const int EDGE_STEP = 8;                                // 높이가 없는 자리를 거친 높이로 채울 때의 간격 (m)
        private const float DEFAULT_STEEPNESS = 1.428f;                 // 절벽으로 보기 시작하는 기울기 (55도)
        private const float PULL_RATE = 0.003f;                         // 땅에 이기도록 깊이를 당기는 정도 (100 m 에 0.3 m)
        private const float WAY_GAP = 3.0f;                             // 길에서 비워 두는 거리 (m)
        private const float STRUCTURE_GAP = 2.5f;                       // 집과 담장에서 비워 두는 거리 (m)
        private const float FARM_GAP = 2.0f;                            // 논밭에서 비워 두는 거리 (m)
        private const float SOFT_GAP = 6.0f;                            // 비워 둔 곳에서 온전한 기둥까지 이어지는 거리 (m)
        private static readonly float[] LOD_DISTANCES = { 110.0f, 300.0f };     // LOD 를 바꾸는 거리 (타일의 상자까지, m)

        /// <summary>존 하나의 절벽</summary>
        private sealed class Zone
        {
            public int X;                       // 존 X
            public int Y;                       // 존 Y
            public int Stamp;                   // 만들 때의 `GetStamp`
            public int CoverVersion;            // 만들 때의 둘레 구조물의 버전
            public int CragVersion;             // 만들 때의 손으로 세운 절벽의 버전
            public int Finest;                  // 만든 가장 자세한 LOD
            public bool HasCliff;               // 절벽이 있는가
            public CliffShape Shape;            // 모양. 절벽이 없거나 멀면 null
            public List<CliffMesher.Tile> Tiles;        // 타일
            public CliffMesher.Tile Box;        // 모든 타일을 감싸는 상자
            public float Distance;              // 눈에서 상자까지의 거리 (m). 그릴 때 채운다
            public uint Vao;                    // 0 이면 그릴 것이 없다
            public uint Vertices;               // 꼭짓점 버퍼
            public uint Indices;                // 인덱스 버퍼
            public int Bytes;                   // 두 버퍼의 크기 (바이트)
        }

        /// <summary>맡길 일</summary>
        private sealed class Job
        {
            public int ZoneX;                   // 존 X
            public int ZoneY;                   // 존 Y
            public int Stamp;                   // 맡길 때의 `GetStamp`
            public int CoverVersion;            // 맡길 때의 둘레 구조물의 버전
            public int CragVersion;             // 맡길 때의 손으로 세운 절벽의 버전
            public int Finest;                  // 만들 가장 자세한 LOD
            public bool IsSettled;              // 이웃의 땅과 구조물까지 올라온 존인가
            public List<Crag> Crags;            // 닿는 손으로 세운 절벽
            public float[] Heights;             // 존과 그 둘레의 땅
            public List<Footprint> Areas;       // 비워 둘 집과 조각
            public List<FarmPlot> Plots;        // 비워 둘 배미
            public FeatureField Ways;           // 길의 그림
        }

        /// <summary>다 만든 것</summary>
        private struct Baked
        {
            public Job Job;                     // 맡긴 일
            public bool HasCliff;               // 절벽이 있는가
            public bool IsLoaded;               // 만들지 않고 파일에서 읽었는가
            public CliffShape Shape;            // 모양. 가까운 존만
            public CliffMesher.Result Mesh;     // 메시. 만들다 실패했으면 null. 올린 뒤 `_results` 로 돌려준다
        }

        /// <summary>그릴 타일</summary>
        private struct Item
        {
            public CliffMesher.Tile Tile;       // 타일
            public float Distance;              // 눈에서 타일의 상자까지의 거리 (m)
        }

        private readonly TerrainStreamingManager2 _terrain;             // 지형
        private readonly StructureStore _store;                         // 구조물 저장소
        private readonly StructureStreamer _streamer;                   // 구조물을 다 읽었는지 묻는 곳
        private readonly IGroundCover _cover;                           // 구조물의 버전
        private readonly FarmStore _farms;                              // 논밭
        private readonly CragStore _crags;                              // 손으로 세운 절벽
        private readonly string _cacheFolder;                           // 만든 절벽을 남기는 폴더
        private readonly string _tileFolder;                            // 지형의 타일 폴더. 지형이 바뀌었는지 볼 때만 쓴다
        private readonly StructureGround _ground;                       // 화면에 그려지는 땅
        private readonly StructureRenderer _materials;                  // 재질을 빌리는 렌더러
        private readonly CliffShader _shader;                           // G-버퍼 셰이더
        private readonly CliffShader _shadowShader;                     // 섀도맵 셰이더
        private readonly int _zoneSize;                                 // 존 한 변 (m)
        private readonly int _side;                                     // 존 하나를 만들 때 읽는 땅의 한 변 (m)
        private readonly Dictionary<(int, int), Zone> _zones = new Dictionary<(int, int), Zone>();      // 만든 존
        private readonly Dictionary<(int, int), (int state, int scans)> _seen = new Dictionary<(int, int), (int state, int scans)>();   // 만들어야 할 존의 상태와, 그대로인 동안 살핀 횟수
        private readonly HashSet<(int, int)> _baking = new HashSet<(int, int)>();                       // 만드는 중인 존
        private readonly BlockingCollection<Job> _jobs = new BlockingCollection<Job>();                 // 맡긴 일
        private readonly ConcurrentQueue<Baked> _baked = new ConcurrentQueue<Baked>();                  // 다 만든 것
        private readonly ConcurrentBag<CliffMesher.Result> _results = new ConcurrentBag<CliffMesher.Result>();      // 다시 쓸 결과의 배열
        private readonly List<(int, int)> _keys = new List<(int, int)>();                               // 치울 존 (재사용)
        private readonly List<Piece> _pieces = new List<Piece>();       // 둘레의 조각 (재사용)
        private readonly List<Building> _buildings = new List<Building>();      // 둘레의 건물 (재사용)
        private readonly List<Zone> _visibleZones = new List<Zone>();   // 화면에 들어온 존 (재사용)
        private readonly List<Item> _visibleTiles = new List<Item>();   // 화면에 들어온 타일 (재사용)
        private readonly float[] _planes = new float[24];               // 월드 기준 프러스텀 평면 여섯 (재사용)
        private readonly float[] _edges;                                // 성기게 읽은 거친 높이 (재사용)
        private readonly Stopwatch _watch = new Stopwatch();            // 둘레의 존을 모두 만드는 데 걸린 시간
        private int _bakedCount;                                        // 그동안 새로 만든 존의 수
        private int _loadedCount;                                       // 그동안 파일에서 읽은 존의 수
        private CliffCache _cache;                                      // 남겨 둔 절벽 (만드는 스레드만 쓴다)
        private int _rest;                                              // 남은 쉬는 프레임 수
        private volatile bool _isDisposed;                              // 끝냈는가

        /// <summary>절벽을 그리고 부딪히게 하는가</summary>
        public bool IsEnabled { get; set; } = true;

        /// <summary>돌기둥이 튀어나오는 정도 (배). 0 이면 만들지 않는다. 처음에 한 번만 정한다</summary>
        public float Strength { get; set; } = 1.0f;

        /// <summary>절벽으로 보기 시작하는 기울기 (1 m 에 오르는 높이). 클수록 가파른 곳에만 생긴다. 처음에 한 번만 정한다</summary>
        public float Steepness { get; set; } = DEFAULT_STEEPNESS;

        /// <summary>손으로 세운 절벽. 놓거나 지우면 저절로 다시 만든다</summary>
        public CragStore Crags => _crags;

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
        /// <param name="streamer">구조물 스트리머. 다 읽은 존만 만든다</param>
        /// <param name="cover">구조물이 바뀌었는지 묻는 곳</param>
        /// <param name="farms">논밭</param>
        /// <param name="crags">손으로 세운 절벽</param>
        /// <param name="tileFolder">지형의 타일 폴더. 지형이 바뀌었는지 볼 때만 쓴다</param>
        /// <param name="cacheFolder">만든 절벽을 남기는 폴더</param>
        public CliffRenderer(string projectPath, TerrainStreamingManager2 terrain, StructureGround ground, StructureRenderer materials,
            StructureStore store, StructureStreamer streamer, IGroundCover cover, FarmStore farms,
            CragStore crags, string tileFolder, string cacheFolder)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _streamer = streamer ?? throw new ArgumentNullException(nameof(streamer));
            _cover = cover ?? throw new ArgumentNullException(nameof(cover));
            _farms = farms ?? throw new ArgumentNullException(nameof(farms));
            _crags = crags ?? throw new ArgumentNullException(nameof(crags));
            _tileFolder = tileFolder ?? throw new ArgumentNullException(nameof(tileFolder));
            _cacheFolder = cacheFolder ?? throw new ArgumentNullException(nameof(cacheFolder));
            _terrain = terrain ?? throw new ArgumentNullException(nameof(terrain));
            _ground = ground ?? throw new ArgumentNullException(nameof(ground));
            _materials = materials ?? throw new ArgumentNullException(nameof(materials));
            _zoneSize = store.ZoneSize;
            _side = _zoneSize + 2 * CliffShape.MARGIN + 1;
            _shader = new CliffShader(projectPath, false);
            _shadowShader = new CliffShader(projectPath, true);
            _edges = new float[(_side / EDGE_STEP + 2) * (_side / EDGE_STEP + 2)];
            new Thread(Work) { IsBackground = true, Name = nameof(CliffRenderer), Priority = ThreadPriority.BelowNormal }.Start();
        }

        /// <summary>다 만든 존을 올리고, 멀어진 존을 치우고, 새로 만들 존을 맡긴다. 매 프레임 부른다.</summary>
        /// <param name="worldX">캐릭터의 월드 X</param>
        /// <param name="worldY">캐릭터의 월드 Y</param>
        public void Update(float worldX, float worldY)
        {
            if (Strength <= 0.0f) return;
            if (_baked.TryDequeue(out Baked baked)) Accept(baked);      // 올리는 일이 몰리지 않게 한 프레임에 하나만 한다
            if (_rest-- > 0) return;

            _rest = REST_FRAMES;
            int centerX = (int)Math.Floor(worldX / _zoneSize), centerY = (int)Math.Floor(worldY / _zoneSize);
            RemoveFar(centerX, centerY);
            bool isWaiting = false;
            for (int radius = 0; radius <= RADIUS; radius++)
            {
                for (int dy = -radius; dy <= radius; dy++)
                {
                    for (int dx = -radius; dx <= radius; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius) continue;

                        (int x, int y) key = (centerX + dx, centerY + dy);
                        if (_baking.Contains(key)) continue;
                        if (!IsReady(key.x, key.y, radius <= SETTLED_RADIUS))
                        {
                            isWaiting |= HasGround(key.x, key.y);
                            continue;
                        }
                        int stamp = GetStamp(key.x, key.y), cover = _cover.GetVersion(key.x, key.y), crags = GetCragVersion(key.x, key.y);
                        if (!IsOutdated(key, radius, stamp, cover, crags)) continue;

                        // 집을 짓거나 땅을 파는 동안 몇 번씩 다시 만들지 않게, 한동안 그대로일 때 만든다. 처음 만드는 존은 바로 만든다
                        isWaiting = true;
                        int state = unchecked((stamp * 31 + cover) * 31 + crags);
                        int scans = _seen.TryGetValue(key, out (int state, int scans) last) && last.state == state ? last.scans + 1 : 1;
                        _seen[key] = (state, scans);
                        bool isChanged = _zones.TryGetValue(key, out Zone zone) && zone.Finest <= GetFinest(radius) && zone.CragVersion == crags;     // 손으로 세운 절벽은 기다리지 않는다
                        if ((isChanged && scans < STEADY_SCANS) || _baking.Count >= MAX_JOBS) continue;
                        _seen.Remove(key);
                        Request(key.x, key.y, stamp, cover, crags, radius);
                    }
                }
            }
            if (!isWaiting && _baking.Count == 0) Report();
        }

        /// <summary>그 존의 절벽이 아직 지금의 것이 아닌가. 손으로 세운 절벽이 나올 때까지 자리를 보여 주는 데 쓴다</summary>
        public bool IsPending(float worldX, float worldY)
        {
            int zoneX = (int)Math.Floor(worldX / _zoneSize), zoneY = (int)Math.Floor(worldY / _zoneSize);
            return Strength > 0.0f && !(_zones.TryGetValue((zoneX, zoneY), out Zone zone) && zone.CragVersion == GetCragVersion(zoneX, zoneY));
        }

        /// <summary>절벽을 G-버퍼에 그린다. 깊이 검사, 클립 범위 같은 GL 상태는 부르는 쪽이 정한다.</summary>
        /// <param name="viewProj">월드 기준의 투영 x 뷰 행렬. 가까운 지형과 같은 클립이어야 한다</param>
        /// <param name="clipDepth">그 클립의 `Camera.ClipDepth`</param>
        /// <param name="eye">카메라 위치 (월드)</param>
        public void Render(Matrix4x4f viewProj, Vertex2f clipDepth, Vertex3f eye)
        {
            DrawnTriangles = 0;
            if (!IsEnabled || _zones.Count == 0) return;

            // 뒷면은 언제나 앞면이나 땅에 가려진다. 그리지 않으면 픽셀 셰이더를 그만큼 아낀다
            bool isCulled = Gl.IsEnabled(EnableCap.CullFace);
            Gl.Enable(EnableCap.CullFace);
            Gl.CullFace(CullFaceMode.Back);
            _materials.BindMaterials();
            _shader.Bind();
            _shader.LoadGround(_ground, eye);
            _shader.LoadDepth(clipDepth, PULL_RATE);
            DrawnTriangles = Draw(_shader, viewProj, eye, float.MaxValue, 0);
            _shader.Unbind();
            if (!isCulled) Gl.Disable(EnableCap.CullFace);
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

        /// <summary>그 자리가 절벽의 바위 속이거나 겉면에서 margin 안쪽인가. 땅속은 보지 않는다</summary>
        /// <param name="margin">겉면에서 떨어져 있을 거리 (m)</param>
        public bool IsInside(float worldX, float worldY, float worldZ, float margin)
        {
            CliffShape shape = FindShape(worldX, worldY);
            return shape != null && shape.IsNearCliff(worldX, worldY) && shape.GetDepth(worldX, worldY, worldZ) > -margin;
        }

        /// <summary>GL 자원을 해제한다. 만들던 것은 버린다.</summary>
        public void Dispose()
        {
            _isDisposed = true;
            _jobs.CompleteAdding();
            foreach (Zone zone in _zones.Values) Release(zone);
            _zones.Clear();
            _shader.Dispose();
            _shadowShader.Dispose();
        }

        /// <summary>존 하나를 만들도록 맡긴다.</summary>
        private void Request(int zoneX, int zoneY, int stamp, int coverVersion, int cragVersion, int radius)
        {
            List<Crag> crags = new List<Crag>();
            _crags.Collect(zoneX * _zoneSize - CliffShape.MARGIN, zoneY * _zoneSize - CliffShape.MARGIN, _side, crags);
            float[] heights = CliffShape.Rent(_side * _side);
            _terrain.NearZoneStreamer.CopyHeights(zoneX * _zoneSize - CliffShape.MARGIN, zoneY * _zoneSize - CliffShape.MARGIN, _side, heights);
            FillEdges(zoneX, zoneY, heights);
            if (!_watch.IsRunning)
            {
                _watch.Restart();
                _bakedCount = _loadedCount = 0;
            }
            _baking.Add((zoneX, zoneY));
            _jobs.Add(new Job
            {
                ZoneX = zoneX,
                ZoneY = zoneY,
                Stamp = stamp,
                CoverVersion = coverVersion,
                CragVersion = cragVersion,
                Finest = GetFinest(radius),
                IsSettled = radius <= SETTLED_RADIUS,
                Crags = crags,
                Heights = heights,
                Areas = CollectAreas(zoneX, zoneY),
                Plots = CollectPlots(zoneX, zoneY),
                Ways = new FeatureField(_terrain.MidFeaturePack)
            });
        }

        /// <summary>정밀한 높이가 없는 자리를 거친 높이로 채운다. 한 점씩 묻는 것은 느리므로 성기게 읽어 잇는다</summary>
        private void FillEdges(int zoneX, int zoneY, float[] heights)
        {
            int side = _side, count = side / EDGE_STEP + 2, originX = zoneX * _zoneSize - CliffShape.MARGIN, originY = zoneY * _zoneSize - CliffShape.MARGIN;
            bool isRead = false;
            for (int i = 0; i < side * side; i++)
            {
                if (!float.IsNaN(heights[i])) continue;
                if (!isRead)
                {
                    isRead = true;
                    float last = _terrain.SampleHeight((zoneX + 0.5f) * _zoneSize, (zoneY + 0.5f) * _zoneSize) ?? 0.0f;
                    for (int k = 0; k < count * count; k++) _edges[k] = last = _terrain.SampleHeight(originX + k % count * EDGE_STEP, originY + k / count * EDGE_STEP) ?? last;
                }
                int x = i % side, y = i / side, at = y / EDGE_STEP * count + x / EDGE_STEP;
                float u = x % EDGE_STEP / (float)EDGE_STEP, v = y % EDGE_STEP / (float)EDGE_STEP;
                heights[i] = (_edges[at] * (1.0f - u) + _edges[at + 1] * u) * (1.0f - v) + (_edges[at + count] * (1.0f - u) + _edges[at + count + 1] * u) * v;
            }
        }

        /// <summary>맡긴 일을 차례로 한다. (만드는 스레드)</summary>
        private void Work()
        {
            CliffMesher.Workspace work = new CliffMesher.Workspace();
            long signature = RiverMapMaker.GetSignature(Path.Combine(_tileFolder, "near_elev.pack"), Path.Combine(_tileFolder, "mid_feature.pack"));
            _cache = new CliffCache(_cacheFolder, CliffCache.Mix(CliffCache.Mix(signature, (double)Strength), (double)Steepness));
            foreach (Job job in _jobs.GetConsumingEnumerable())
            {
                if (_isDisposed) return;
                Baked baked = new Baked { Job = job };
                try
                {
                    Bake(job, work, ref baked);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Cliff] 존 ({job.ZoneX}, {job.ZoneY}) 의 절벽을 만들지 못함: {ex.Message}");
                }
                _baked.Enqueue(baked);
            }
        }

        /// <summary>존 하나를 파일에서 읽거나, 없으면 만들어 남긴다. (만드는 스레드)</summary>
        private void Bake(Job job, CliffMesher.Workspace work, ref Baked baked)
        {
            int originX = job.ZoneX * _zoneSize - CliffShape.MARGIN, originY = job.ZoneY * _zoneSize - CliffShape.MARGIN;
            if (!_results.TryTake(out CliffMesher.Result mesh)) mesh = new CliffMesher.Result();
            baked.Mesh = mesh;
            long own = GetOwnHash(job), all = job.IsSettled ? GetAllHash(job, own) : 0;
            baked.IsLoaded = _cache.TryLoad(job.ZoneX, job.ZoneY, own, all, job.Finest, mesh, out baked.HasCliff);
            if (baked.IsLoaded && !(baked.HasCliff && job.Finest == 0))     // 가까운 존은 부딪히는 모양도 있어야 하므로 땅은 살핀다
            {
                CliffShape.Return(job.Heights);
                return;
            }

            bool isRead = false;
            CliffShape shape = new CliffShape(job.Heights, originX, originY, _side, Strength, Steepness, job.Crags, (x, y) =>
            {
                // 절벽이 있는 존만 길의 그림을 읽는다
                while (!isRead && !_isDisposed && !(isRead = job.Ways.Prepare(originX + _side * 0.5, originY + _side * 0.5, _side * 0.5f))) Thread.Sleep(2);
                return GetKeep(x, y, job.Ways, job.Areas, job.Plots);
            });
            if (!baked.IsLoaded)
            {
                CliffMesher.Build(shape, job.ZoneX, job.ZoneY, _zoneSize, job.Finest, work, mesh);
                baked.HasCliff = shape.HasCliff;
                if (!_isDisposed) _cache.Save(job.ZoneX, job.ZoneY, own, all, job.Finest, baked.HasCliff, mesh);     // 끝내는 중이면 길의 그림을 다 읽지 못했을 수 있다
            }
            if (shape.HasCliff && job.Finest == 0) baked.Shape = shape;
            else shape.Release();
        }

        /// <summary>존 안의 땅과 손으로 세운 절벽의 표시. 이웃이 올라왔는지에 따라 달라지지 않는다 (만드는 스레드)</summary>
        private long GetOwnHash(Job job)
        {
            long crags = 0;
            foreach (Crag crag in job.Crags) crags += CragStore.GetHash(crag);
            return CliffCache.Mix(CliffCache.Mix(17, unchecked((int)crags)), job.Heights, _side, CliffShape.MARGIN, _zoneSize);      // 맞닿은 줄은 이웃의 것이라 뺀다
        }

        /// <summary>이웃까지의 땅, 비워 둘 집과 논밭까지의 표시. 0 이 되지 않는다 (만드는 스레드)</summary>
        private long GetAllHash(Job job, long own)
        {
            // 집과 논밭은 읽은 차례가 다를 수 있으므로 하나씩 구해 더한다
            long areas = 0, plots = 0;
            foreach (Footprint area in job.Areas)
                areas = unchecked(areas + CliffCache.Mix(CliffCache.Mix(CliffCache.Mix(CliffCache.Mix(CliffCache.Mix(17, area.X), area.Y), area.HalfX), area.HalfY), area.Yaw));
            foreach (FarmPlot plot in job.Plots)
            {
                long hash = CliffCache.Mix(CliffCache.Mix(17, plot.X), plot.Y);
                foreach (short point in plot.Points) hash = CliffCache.Mix(hash, (int)point);
                plots = unchecked(plots + hash);
            }
            return unchecked((CliffCache.Mix(own, job.Heights, _side, 0, _side) * 31 + areas) * 31 + plots) | 1;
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
            Job job = baked.Job;
            (int, int) key = (job.ZoneX, job.ZoneY);
            _baking.Remove(key);
            if (baked.IsLoaded) _loadedCount++;
            else _bakedCount++;
            if (_zones.TryGetValue(key, out Zone old)) Release(old);

            Zone zone = new Zone
            {
                X = job.ZoneX,
                Y = job.ZoneY,
                Stamp = job.Stamp,
                CoverVersion = job.CoverVersion,
                CragVersion = job.CragVersion,
                Finest = job.Finest,
                HasCliff = baked.HasCliff,
                Shape = baked.Shape
            };
            _zones[key] = zone;
            if (baked.Mesh == null) return;
            if (baked.Mesh.IndexCount > 0) Upload(zone, baked.Mesh);
            _results.Add(baked.Mesh);
        }

        private static void Upload(Zone zone, CliffMesher.Result mesh)
        {
            const int STRIDE = CliffMesher.Vertex.SIZE;
            zone.Tiles = mesh.Tiles;
            zone.Box = new CliffMesher.Tile();
            foreach (CliffMesher.Tile tile in mesh.Tiles) zone.Box.Include(tile);
            zone.Bytes = mesh.VertexCount * STRIDE + mesh.IndexCount * sizeof(ushort);
            zone.Vao = Gl.GenVertexArray();
            zone.Vertices = Gl.GenBuffer();
            zone.Indices = Gl.GenBuffer();
            Gl.BindVertexArray(zone.Vao);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, zone.Vertices);
            StructureInstanceBuffer.SetData(BufferTarget.ArrayBuffer, mesh.Vertices, mesh.VertexCount * STRIDE, BufferUsage.StaticDraw);
            Gl.VertexAttribPointer(0, 3, VertexAttribType.Float, false, STRIDE, IntPtr.Zero);
            Gl.VertexAttribPointer(1, 3, VertexAttribType.Byte, true, STRIDE, (IntPtr)12);
            Gl.VertexAttribPointer(2, 3, VertexAttribType.UnsignedByte, true, STRIDE, (IntPtr)16);
            for (uint i = 0; i < 3; i++) Gl.EnableVertexAttribArray(i);
            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, zone.Indices);
            StructureInstanceBuffer.SetData(BufferTarget.ElementArrayBuffer, mesh.Indices, mesh.IndexCount * sizeof(ushort), BufferUsage.StaticDraw);
            Gl.BindVertexArray(0);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);
            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, 0);
        }

        /// <summary>화면(또는 광원)에 들어온 타일을 가까운 것부터 그리고 삼각형의 수를 돌려준다. 앞의 것이 뒤의 것을 가려 픽셀 셰이더가 덜 돈다</summary>
        private int Draw(CliffShader shader, Matrix4x4f viewProj, Vertex3f eye, float distance, int lodBias)
        {
            FillPlanes(viewProj);
            _visibleZones.Clear();
            foreach (Zone zone in _zones.Values)
            {
                if (zone.Vao == 0 || !_ground.IsHighDrawn(zone.X, zone.Y, _zoneSize)) continue;     // 거친 땅이 그려지는 존에서는 어긋난다
                zone.Distance = GetDistance(zone.Box, ToLocal(zone, eye));
                if (zone.Distance <= distance && IsVisible(zone, zone.Box)) _visibleZones.Add(zone);
            }
            _visibleZones.Sort((a, b) => a.Distance.CompareTo(b.Distance));

            int triangles = 0;
            foreach (Zone zone in _visibleZones)
            {
                Vertex3f localEye = ToLocal(zone, eye);
                _visibleTiles.Clear();
                foreach (CliffMesher.Tile tile in zone.Tiles)
                {
                    float away = GetDistance(tile, localEye);
                    if (away <= distance && IsVisible(zone, tile)) _visibleTiles.Add(new Item { Tile = tile, Distance = away });
                }
                if (_visibleTiles.Count == 0) continue;
                _visibleTiles.Sort((a, b) => a.Distance.CompareTo(b.Distance));

                Matrix4x4f zoneToWorld = Matrix4x4f.Identity;
                zoneToWorld.Translate(zone.X * _zoneSize, zone.Y * _zoneSize, 0.0f);
                shader.LoadZone(viewProj * zoneToWorld, localEye, _ground.GetZoneBlend(zone.X, zone.Y));
                Gl.BindVertexArray(zone.Vao);
                foreach (Item item in _visibleTiles)
                {
                    CliffMesher.Tile tile = item.Tile;
                    int lod = Math.Min(CliffMesher.LOD_COUNT - 1, (item.Distance > LOD_DISTANCES[1] ? 2 : item.Distance > LOD_DISTANCES[0] ? 1 : 0) + lodBias);
                    while (lod < CliffMesher.LOD_COUNT - 1 && tile.Count[lod] == 0) lod++;      // 아직 만들지 않은 LOD 이면 더 거친 것을 그린다
                    if (tile.Count[lod] == 0) continue;
                    Gl.DrawElementsBaseVertex(PrimitiveType.Triangles, tile.Count[lod], DrawElementsType.UnsignedShort, (IntPtr)(tile.First[lod] * sizeof(ushort)), tile.FirstVertex[lod]);
                    triangles += tile.Count[lod] / 3;
                }
            }
            Gl.BindVertexArray(0);
            return triangles;
        }

        private Vertex3f ToLocal(Zone zone, Vertex3f point) => new Vertex3f(point.x - zone.X * _zoneSize, point.y - zone.Y * _zoneSize, point.z);

        /// <summary>그 존을 만들어야 하는가: 아직 없거나, 더 자세해야 하거나, 땅이나 둘레의 구조물이 바뀌었다</summary>
        private bool IsOutdated((int, int) key, int radius, int stamp, int coverVersion, int cragVersion)
        {
            if (!_zones.TryGetValue(key, out Zone zone) || zone.Stamp != stamp || zone.CragVersion != cragVersion) return true;
            if (radius <= SETTLED_RADIUS && zone.Finest > GetFinest(SETTLED_RADIUS)) return true;      // 이웃의 정밀한 땅을 모르고 만든 것이다
            if (!zone.HasCliff) return false;
            if (zone.Finest > GetFinest(radius) || (radius <= SHAPE_RADIUS && zone.Shape == null)) return true;
            return radius <= SETTLED_RADIUS && zone.CoverVersion != coverVersion;      // 그 밖은 이웃을 읽고 내리는 것만으로도 버전이 바뀐다
        }

        /// <summary>그 존을 만들 자료가 다 올라왔는가</summary>
        /// <param name="isSettled">이웃 여덟 존까지 보는가</param>
        private bool IsReady(int zoneX, int zoneY, bool isSettled)
        {
            if (!HasHeight(zoneX, zoneY) || !_streamer.IsLoaded(zoneX, zoneY)) return false;
            if (!isSettled) return true;
            for (int y = zoneY - 1; y <= zoneY + 1; y++)
                for (int x = zoneX - 1; x <= zoneX + 1; x++)
                    if (!(HasHeight(x, y) && _streamer.IsLoaded(x, y)) && HasGround(x, y)) return false;
            return true;
        }

        /// <summary>지형의 안쪽인가</summary>
        private bool HasGround(int zoneX, int zoneY) => _terrain.SampleHeight((zoneX + 0.5f) * _zoneSize, (zoneY + 0.5f) * _zoneSize).HasValue;

        /// <summary>둘레의 존을 모두 만들었으면 걸린 시간을 콘솔에 적는다.</summary>
        private void Report()
        {
            if (!_watch.IsRunning) return;
            _watch.Stop();
            int count = 0;
            long bytes = 0;
            foreach (Zone zone in _zones.Values)
            {
                if (zone.HasCliff) count++;
                bytes += zone.Bytes;
            }
            Console.WriteLine($"[Cliff] {_bakedCount}존을 만들고 {_loadedCount}존을 읽음, {_watch.Elapsed.TotalSeconds:F1}초. 지금 절벽이 있는 존 {count}개, 메시 {bytes / 1048576.0f:F1} MB");
        }

        /// <summary>존과 이웃 여덟 존의 땅을 파거나 닦을 때마다 달라지는 값</summary>
        private int GetStamp(int zoneX, int zoneY)
        {
            int stamp = 17;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    stamp = unchecked(stamp * 31 + _terrain.GetZoneEditVersion(zoneX + dx, zoneY + dy));
            return stamp;
        }

        /// <summary>존과 그 둘레에 닿는 손으로 세운 절벽을 놓거나 지우면 달라지는 값</summary>
        private int GetCragVersion(int zoneX, int zoneY)
        {
            return _crags.GetVersion(zoneX * _zoneSize - CliffShape.MARGIN, zoneY * _zoneSize - CliffShape.MARGIN, _side);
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

        /// <summary>멀어진 존을 치우고, 부딪힐 일이 없는 존의 모양을 내려놓는다.</summary>
        private void RemoveFar(int centerX, int centerY)
        {
            _keys.Clear();
            foreach (KeyValuePair<(int x, int y), Zone> pair in _zones)
            {
                int away = Math.Max(Math.Abs(pair.Key.x - centerX), Math.Abs(pair.Key.y - centerY));
                if (away > RADIUS + 1) _keys.Add(pair.Key);
                if (away <= SHAPE_RADIUS + 1) continue;
                pair.Value.Shape?.Release();
                pair.Value.Shape = null;
            }
            foreach ((int, int) key in _keys)
            {
                Release(_zones[key]);
                _zones.Remove(key);
                _seen.Remove(key);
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

        /// <summary>존 원점 기준의 상자가 프러스텀에 걸치는가</summary>
        private bool IsVisible(Zone zone, CliffMesher.Tile tile)
        {
            float originX = zone.X * _zoneSize, originY = zone.Y * _zoneSize;
            for (int i = 0; i < 24; i += 4)
            {
                float x = _planes[i] > 0.0f ? tile.MaxX : tile.MinX, y = _planes[i + 1] > 0.0f ? tile.MaxY : tile.MinY, z = _planes[i + 2] > 0.0f ? tile.MaxZ : tile.MinZ;
                if (_planes[i] * x + _planes[i + 1] * y + _planes[i + 2] * z + _planes[i] * originX + _planes[i + 1] * originY + _planes[i + 3] < 0.0f) return false;
            }
            return true;
        }

        /// <summary>그 거리의 존에 만들 가장 자세한 LOD. `LOD_DISTANCES` 보다 넉넉하다</summary>
        /// <param name="radius">캐릭터의 존에서 떨어진 존의 수</param>
        private static int GetFinest(int radius) => Math.Min(CliffMesher.LOD_COUNT - 1, Math.Max(0, radius - SHAPE_RADIUS));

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
            zone.Shape?.Release();
            zone.Shape = null;
        }
    }
}
