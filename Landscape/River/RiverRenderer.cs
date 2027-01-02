using Common;
using OpenGL;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Terrain.Streamer;
using ZetaExt;
using Structures;

namespace Landscape
{
    /// <summary>
    /// # 강의 수면 (RiverRenderer)
    /// 둘레의 존에 강의 수면을 놓고, 디퍼드가 끝난 화면 위에 그린다. 그 밖의 먼 강은 땅 셰이더가 표시한 픽셀을 칠한다
    ///
    /// ## 강의 지도
    /// 처음 켤 때 백그라운드에서 만들어 `Cache/River` 에 남기고(`RiverMapMaker`), 다음부터는 그 파일을 읽는다
    /// 지형을 다시 구우면 저절로 다시 만든다. 다 만들 때까지는 물이 보이지 않는다
    /// 지도가 생기면 `RiverBed` 에 넘긴다. 강바닥과 강가의 땅이 수면에 맞춰진다
    ///
    /// ## 비친 풍경 (`IsReflected`)
    /// 산, 나무, 집, 구름을 절반 해상도로 먼저 구해 둔다 (`RenderReflection`, `inc_water_trace.glsl`). 끄면 하늘만 비치고 비용도 없다
    ///
    /// ## 그리기
    /// 1. 화면에 들어온 존이 있으면 지금까지 그린 화면을 텍스처로 베낀다. 물 밑의 바닥을 여기서 읽는다
    /// 2. 먼 물을 지평선 아래에 한 번 그린다 (`FarWater.frag`). 물이라고 표시한 픽셀만 칠한다
    /// 3. 존마다 수면을 그린다. 가려졌는지는 셰이더가 G-버퍼의 깊이로 본다. 여울의 거품과 물가의 젖은 모래도 여기서 칠한다
    /// 4. 바위와 기둥 둘레의 물살을 그린다 (`RiverWakes`)
    ///
    /// 화면이 모두 하늘이면 위의 일을 하나도 하지 않는다 (`Look`)
    ///
    /// ---
    /// > 수면은 정밀한 땅이 있는 곳(약 900 m)까지만 놓는다. 그 가장자리에서 수면이 사라지는 만큼 밑에 그린 먼 물이 드러난다
    /// ! 디퍼드가 올린 UBO 를 읽는다. 디퍼드 뒤, 연기 앞에 그린다
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class RiverRenderer : IDisposable
    {
        private const int RADIUS = ZoneStreamer.RADIUS_NORMAL;      // 수면을 놓는 거리 (존)
        private const int FLOATS_PER_VERTEX = 7;                    // 자리 3, 흐름 2, 물가까지의 거리 1, 여울의 세기 1
        private const float DRY_SHORE = 7.0f;                       // 물가의 바깥으로 이보다 먼 칸은 그리지 않는다 (m). River.frag 의 SHORE_FADE 보다 커야 한다
        private const float DRIFT_SPEED = 0.012f;                   // 바람의 빠르기 가운데 잔물결이 밀리는 정도
        private const int BLOCKS = 8;                               // 존의 한 변을 나눈 수. 하늘을 볼 때 이 칸마다 수면이 화면에 드는지 본다
        private const float HORIZON_MARGIN = 0.05f;                 // 먼 물을 그리는 가장 높은 시선 (앞으로 1 갈 때 오르는 높이). FarWater.vert 의 값과 같게
        private const float TIME_RANGE = 4200.0f;                   // 시계가 처음으로 돌아가는 간격 (초). River.frag 의 두 주기(3, 2.1)로 나누어떨어진다

        /// <summary>존 하나의 수면</summary>
        private struct Surface
        {
            public uint Vao;            // 꼭짓점 배열
            public uint Vertices;       // 꼭짓점 버퍼
            public uint Indices;        // 인덱스 버퍼
            public int Count;           // 인덱스 수. 0 이면 그릴 것이 없다
            public float MinZ;          // 가장 낮은 수면 (m)
            public float MaxZ;          // 가장 높은 수면 (m)
            public float[] Tops;        // 칸(`BLOCKS`)마다 가장 높은 수면 (m). 물이 없으면 -∞
        }

        private readonly StructureGround _ground;                   // 화면에 그려지는 땅
        private readonly RiverBed _bed;                             // 수면에 맞춰 땅을 다듬는 것
        private readonly RiverShader _shader;                       // 수면 셰이더
        private readonly FarWaterShader _farShader;                 // 먼 물 셰이더
        private readonly WaterReflectShader _reflectShader;         // 가까운 수면에 비친 풍경 찾기
        private readonly WaterReflectShader _farReflectShader;      // 먼 물에 비친 풍경 찾기
        private readonly RiverReflection _reflection;               // 비친 풍경의 텍스처
        private readonly RiverWakes _wakes;                         // 바위 둘레의 물살
        private readonly RiverSplashes _splashes;                   // 물에 들어간 캐릭터의 물결과 물방울
        private readonly uint _farVao;                              // 먼 물을 그릴 빈 VAO
        private readonly int _zoneSize;                             // 존 한 변 (m)
        private readonly Dictionary<(int, int), Surface> _surfaces = new Dictionary<(int, int), Surface>();     // 올린 존
        private readonly List<(int, int)> _keys = new List<(int, int)>();       // 치울 존, 그릴 존 (재사용)
        private readonly Vertex3f[] _rays = new Vertex3f[4];        // 화면의 네 귀퉁이로 나가는 시선 (월드, 앞으로 1 m 가는 만큼)
        private bool _isFarSeen;                                    // 먼 물이 보일 수 있는가. 화면이 모두 지평선 위이면 아니다
        private float _rise;                                        // 화면에서 가장 낮은 시선의 기울기 (옆으로 1 m 갈 때 오르는 높이). 음수 = 내려다보는 시선이 있다
        private Task<RiverMap> _loading;                            // 지도를 읽거나 만드는 일 (null = 끝남)
        private RiverMap _map;                                      // 강의 지도 (null = 아직 없음)
        private readonly uint _ripple;                              // 잔물결과 거품의 무늬 텍스처
        private uint _scene;                                        // 물을 그리기 전의 화면을 베낀 텍스처
        private int _sceneWidth;                                    // 베낀 텍스처의 너비 (픽셀)
        private int _sceneHeight;                                   // 베낀 텍스처의 높이 (픽셀)
        private bool _isSceneCopied;                                // 이번 프레임에 화면을 이미 베꼈는가
        private bool _isReflectionReady;                            // 이번 프레임에 비친 풍경을 구했는가
        private bool _isDescribed;                                  // 여울을 콘솔에 알렸는가
        private bool _isLaid;                                       // 둘레의 존에 수면을 다 놓았는가
        private int _laidX;                                         // 다 놓았을 때 캐릭터의 존 X
        private int _laidY;                                         // 다 놓았을 때 캐릭터의 존 Y
        private float _time;                                        // 시계 (초)
        private Vertex2f _drift;                                    // 바람이 잔물결을 민 정도 (0 ~ 1)

        /// <summary>물을 그리지 않을 배의 속. 매 프레임 `Render` 앞에 넣는다. 그리고 나면 비운다</summary>
        public RiverHulls Hulls { get; } = new RiverHulls();

        /// <summary>수면을 그리는가</summary>
        public bool IsEnabled { get; set; } = true;

        /// <summary>산, 나무, 집, 구름을 강에 비추는가. 끄면 하늘만 비친다</summary>
        public bool IsReflected { get; set; } = true;

        /// <summary>풀과 나무가 함께 읽는 바람. 잔물결을 민다</summary>
        public Wind Wind { get; set; }

        /// <summary>강의 지도. 아직 만드는 중이거나 만들지 못했으면 null</summary>
        public RiverMap Map => _map;

        /// <summary>지도를 만드는 중인가</summary>
        public bool IsLoading => _loading != null;

        /// <summary>마지막으로 그린 존의 수</summary>
        public int DrawnCount { get; private set; }

        /// <summary>
        /// 생성자 (GL 컨텍스트 필요). 강의 지도를 읽거나 만들기 시작한다
        /// </summary>
        /// <param name="projectPath">프로젝트 폴더 (`StrRes.PROJECT_PATH`)</param>
        /// <param name="terrain">지형. 고도와 물의 자리를 읽는다</param>
        /// <param name="ground">화면에 그려지는 땅</param>
        /// <param name="bed">수면에 맞춰 땅을 다듬는 것. 지도가 생기면 넘긴다</param>
        /// <param name="structures">구조물 저장소. 물에 박힌 바위와 기둥을 찾는다</param>
        /// <param name="tileFolder">지형의 타일 폴더. 지형이 바뀌었는지 볼 때만 쓴다</param>
        /// <param name="cachePath">강의 지도를 남길 파일. 같은 이름의 `.png` 도 남긴다</param>
        /// <param name="zoneSize">존 한 변의 길이 (m)</param>
        public RiverRenderer(string projectPath, TerrainStreamingManager2 terrain, StructureGround ground, RiverBed bed, StructureStore structures, string tileFolder, string cachePath, int zoneSize)
        {
            if (terrain == null) throw new ArgumentNullException(nameof(terrain));

            _ground = ground ?? throw new ArgumentNullException(nameof(ground));
            _bed = bed ?? throw new ArgumentNullException(nameof(bed));
            _zoneSize = zoneSize;
            _shader = new RiverShader(projectPath);
            _farShader = new FarWaterShader(projectPath);
            _reflectShader = new WaterReflectShader(projectPath, false);
            _farReflectShader = new WaterReflectShader(projectPath, true);
            _reflection = new RiverReflection();
            _wakes = new RiverWakes(projectPath, structures);
            _splashes = new RiverSplashes(projectPath);
            _farVao = Gl.GenVertexArray();
            _ripple = UploadRipple(RiverRipple.Make());

            TilePackReader elevation = terrain.NearElevationPack, feature = terrain.MidFeaturePack;
            if (elevation == null || feature == null)
            {
                Console.WriteLine("[River] near_elev.pack 이나 mid_feature.pack 이 없어 강을 그리지 않는다");
                return;
            }
            // 남긴 파일은 바로 읽는다. 첫 존을 읽기 전에 있어야 다듬은 땅이 처음부터 올라온다
            long signature = RiverMapMaker.GetSignature(Path.Combine(tileFolder, "near_elev.pack"), Path.Combine(tileFolder, "mid_feature.pack"));
            _map = RiverMap.Load(cachePath, signature);
            _bed.Map = _map;
            if (_map == null) _loading = Task.Run(() => Make(elevation, feature, signature, cachePath));
        }

        /// <summary>다 만든 지도를 받고, 둘레의 존에 수면을 놓는다. 매 프레임 부른다.</summary>
        /// <param name="worldX">캐릭터의 월드 X</param>
        /// <param name="worldY">캐릭터의 월드 Y</param>
        public void Update(float worldX, float worldY)
        {
            if (_loading != null)
            {
                if (!_loading.IsCompleted) return;
                if (_loading.IsFaulted) Console.WriteLine($"[River] 강의 지도를 만들지 못함: {_loading.Exception.InnerException}");
                else _bed.Map = _map = _loading.Result;
                _loading = null;
            }
            if (_map == null) return;

            if (!_isDescribed)
            {
                _isDescribed = true;
                RiverMap map = _map;
                Task.Run(() => Console.WriteLine($"[River] {RiverRapids.Describe(map, worldX, worldY)}"));
            }
            int centerX = (int)Math.Floor(worldX / _zoneSize), centerY = (int)Math.Floor(worldY / _zoneSize);
            _wakes.Update(_map, centerX, centerY);
            if (_isLaid && centerX == _laidX && centerY == _laidY) return;      // 이 존에서 할 일은 끝났다

            _isLaid = false;
            RemoveFar(centerX, centerY);
            for (int radius = 0; radius <= RADIUS; radius++)
            {
                for (int dy = -radius; dy <= radius; dy++)
                {
                    for (int dx = -radius; dx <= radius; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius || _surfaces.ContainsKey((centerX + dx, centerY + dy))) continue;

                        RiverMap.Zone zone = _map.Find(centerX + dx, centerY + dy);
                        _surfaces.Add((centerX + dx, centerY + dy), zone == null ? new Surface() : Upload(zone));
                        if (zone != null) return;       // 한 프레임에 하나만 올린다
                    }
                }
            }
            _isLaid = true;
            _laidX = centerX;
            _laidY = centerY;
        }

        /// <summary>그 자리의 수면의 높이 (m). 물이 없거나 강을 껐으면 null.</summary>
        /// <param name="worldX">월드 X</param>
        /// <param name="worldY">월드 Y</param>
        public float? GetLevel(float worldX, float worldY)
        {
            const float EDGE = 1.0f;        // 물가의 바깥으로 이만큼까지 본다 (m). 그 밖의 낮은 땅은 물이 아니다
            if (!IsEnabled || _map == null) return null;
            return _map.TrySample(worldX, worldY, _zoneSize, out float level, out _, out float shore) && shore < EDGE ? level : (float?)null;
        }

        /// <summary>캐릭터의 발의 자리를 알린다. 물속이면 물결과 물방울, 물살이 생긴다. 보이는 캐릭터마다 매 프레임, 그리기 전에 부른다.</summary>
        /// <param name="id">캐릭터의 번호</param>
        /// <param name="foot">발의 자리 (월드)</param>
        /// <param name="velocity">속도 (m/s)</param>
        /// <param name="radius">몸의 반지름 (m)</param>
        /// <param name="duration">지난 시간 (초)</param>
        public void Touch(int id, Vertex3f foot, Vertex3f velocity, float radius, float duration)
        {
            float? level = GetLevel(foot.x, foot.y);
            if (!level.HasValue)
            {
                _splashes.Forget(id);
                return;
            }
            _map.TrySample(foot.x, foot.y, _zoneSize, out _, out Vertex2f flow, out _);
            if (_splashes.Touch(id, foot, velocity, radius, level.Value, flow, duration, out Vertex2f stream, out float travel))
                _wakes.AddMoving(new Vertex3f(foot.x, foot.y, level.Value), radius, stream, travel);
        }

        /// <summary>물에 떠 있는 배의 물살을 이번 프레임에 넣는다. 매 프레임, 그리기 전에 부른다.</summary>
        /// <param name="x">물을 가르는 앞머리 X (월드)</param>
        /// <param name="y">물을 가르는 앞머리 Y</param>
        /// <param name="radius">물살의 반지름 (m)</param>
        /// <param name="stream">배에서 본 물의 흐름 (m/s)</param>
        /// <param name="travel">지금까지 물을 가른 거리 (m)</param>
        public void TouchHull(float x, float y, float radius, Vertex2f stream, float travel)
        {
            float? level = GetLevel(x, y);
            if (level.HasValue) _wakes.AddMoving(new Vertex3f(x, y, level.Value), radius, stream, travel);
        }

        /// <summary>
        /// 수면에 비친 풍경을 절반 해상도로 구해 둔다. 디퍼드 뒤, `Render` 앞에 부른다.
        /// 비침을 껐거나 얼마 전의 화면에 물이 없었으면 아무것도 하지 않는다. 끝나면 `target` 과 전체 화면의 뷰포트를 다시 붙인다
        /// </summary>
        /// <param name="target">디퍼드로 그린 화면의 프레임버퍼</param>
        /// <param name="viewProj">월드 기준의 투영 x 뷰 행렬</param>
        /// <param name="eye">카메라 자리 (월드)</param>
        /// <param name="normal">G-버퍼의 법선 텍스처</param>
        /// <param name="depth">G-버퍼의 선형 깊이 텍스처</param>
        /// <param name="skyLut">하늘 LUT (`SkyLutShader.LutTexture`)</param>
        /// <param name="cloud">이번 프레임의 구름</param>
        /// <param name="width">화면 너비 (픽셀)</param>
        /// <param name="height">화면 높이 (픽셀)</param>
        public void RenderReflection(uint target, Matrix4x4f viewProj, Vertex3f eye, uint normal, uint depth, uint skyLut, in CloudView cloud, int width, int height)
        {
            _isReflectionReady = false;
            _isSceneCopied = false;
            _reflection.Poll();
            if (!IsEnabled || !IsReflected)
            {
                _reflection.Release();
                return;
            }
            if (!_reflection.IsWaterSeen || width <= 0 || height <= 0) return;
            if (!Look(viewProj, eye)) return;

            CopyScene(width, height);
            if (_reflection.Begin(width, height))
            {
                Gl.Disable(EnableCap.DepthTest);
                Gl.Disable(EnableCap.CullFace);
                Gl.Disable(EnableCap.Blend);

                if (_isFarSeen)
                {
                    _farReflectShader.Bind();
                    _farReflectShader.LoadFrame(normal, depth, _scene, skyLut, cloud, width, height);
                    Gl.BindVertexArray(_farVao);
                    Gl.DrawArrays(PrimitiveType.TriangleStrip, 0, 4);
                    _farReflectShader.Unbind();
                }
                if (_keys.Count > 0)
                {
                    _reflectShader.Bind();
                    _reflectShader.LoadFrame(normal, depth, _scene, skyLut, cloud, width, height);
                    foreach ((int x, int y) key in _keys)
                    {
                        Surface surface = _surfaces[key];
                        _reflectShader.LoadZone(eye.x - key.x * (float)_zoneSize, eye.y - key.y * (float)_zoneSize);
                        Gl.BindVertexArray(surface.Vao);
                        Gl.DrawElements(PrimitiveType.Triangles, surface.Count, DrawElementsType.UnsignedInt, IntPtr.Zero);
                    }
                    _reflectShader.Unbind();
                }
                Gl.BindVertexArray(0);
                _isReflectionReady = true;
            }
            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, target);
            Gl.Viewport(0, 0, width, height);
        }

        /// <summary>먼 물과 수면을 그린다. 디퍼드로 그린 화면이 붙어 있고 뷰포트가 그 크기여야 한다.</summary>
        /// <param name="duration">이번 프레임 시간 (초)</param>
        /// <param name="viewProj">월드 기준의 투영 x 뷰 행렬. 화면에 들어온 존을 고르는 데 쓴다</param>
        /// <param name="eye">카메라 자리 (월드)</param>
        /// <param name="albedo">G-버퍼의 알베도 텍스처</param>
        /// <param name="normal">G-버퍼의 법선 텍스처</param>
        /// <param name="depth">G-버퍼의 선형 깊이 텍스처</param>
        /// <param name="skyLut">하늘 LUT (`SkyLutShader.LutTexture`)</param>
        /// <param name="airLut">공기의 색 표 (`SkyLutShader.AirTexture`)</param>
        /// <param name="width">화면 너비 (픽셀)</param>
        /// <param name="height">화면 높이 (픽셀)</param>
        public void Render(float duration, Matrix4x4f viewProj, Vertex3f eye, uint albedo, uint normal, uint depth, uint skyLut, uint airLut, int width, int height)
        {
            DrawnCount = 0;
            Advance(duration);
            if (!IsEnabled || width <= 0 || height <= 0)
            {
                Hulls.Clear();
                _wakes.ClearMoving();
                return;
            }

            if (!Look(viewProj, eye) && _splashes.Count == 0)
            {
                Hulls.Clear();
                _wakes.ClearMoving();
                return;
            }
            DrawnCount = _keys.Count;

            uint reflection = _isReflectionReady ? _reflection.Texture : 0;
            if (_keys.Count > 0 && !_isSceneCopied)     // 먼 물을 그리기 전에 베낀다. 가까운 물의 바닥에 먼 물이 비치지 않는다
            {
                GpuTimerManager.Begin("Water_Copy");
                CopyScene(width, height);
                GpuTimerManager.End("Water_Copy");
            }
            Gl.Disable(EnableCap.DepthTest);        // 가려졌는지는 셰이더가 G-버퍼의 깊이로 본다
            Gl.Disable(EnableCap.CullFace);
            Gl.Enable(EnableCap.Blend);
            Gl.BlendFuncSeparate(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha, BlendingFactor.Zero, BlendingFactor.One);

            if (IsReflected) _reflection.BeginCount();
            if (_isFarSeen)
            {
                GpuTimerManager.Begin("Water_Far");
                _farShader.Bind();
                _farShader.LoadFrame(albedo, normal, depth, skyLut, airLut, reflection, width, height);
                Gl.BindVertexArray(_farVao);
                Gl.DrawArrays(PrimitiveType.TriangleStrip, 0, 4);
                _farShader.Unbind();
                GpuTimerManager.End("Water_Far");
            }
            if (_keys.Count > 0)
            {
                GpuTimerManager.Begin("Water_Near");
                RenderSurfaces(eye, depth, skyLut, airLut, reflection, width, height);
                GpuTimerManager.End("Water_Near");
            }
            _reflection.EndCount();
            GpuTimerManager.Begin("Water_Wake");
            if (_keys.Count > 0) _wakes.Render(depth, _ripple, airLut, width, height, _time, Hulls, eye);
            _splashes.Render(depth, airLut, width, height);     // 물방울은 수면보다 높이 튀므로 수면이 보이지 않아도 그린다
            GpuTimerManager.End("Water_Wake");
            _wakes.ClearMoving();
            Hulls.Clear();
            Gl.BindVertexArray(0);
            _isSceneCopied = false;         // 다음 프레임에는 다시 베낀다
            _isReflectionReady = false;

            Gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
            Gl.Disable(EnableCap.Blend);
        }

        /// <summary>GL 자원을 해제한다. 만들던 지도는 버린다.</summary>
        public void Dispose()
        {
            foreach (Surface surface in _surfaces.Values) Release(surface);
            _surfaces.Clear();
            _shader.Dispose();
            _farShader.Dispose();
            _reflectShader.Dispose();
            _farReflectShader.Dispose();
            _reflection.Dispose();
            _wakes.Dispose();
            _splashes.Dispose();
            Gl.DeleteVertexArrays(_farVao);
            Gl.DeleteTextures(_ripple);
            if (_scene != 0) Gl.DeleteTextures(_scene);
            _scene = 0;
            _map = null;
            _loading = null;
        }

        /// <summary>
        /// 화면에 들어올 수 있는 물을 고른다. 가까운 존은 `_keys`, 먼 물은 `_isFarSeen` 에 남긴다.
        /// 하늘만 보고 있으면 둘 다 비고 false 를 돌려준다. 그때는 화면을 베낄 것도 없다
        /// </summary>
        /// <param name="viewProj">월드 기준의 투영 x 뷰 행렬</param>
        /// <param name="eye">카메라 자리 (월드)</param>
        private bool Look(Matrix4x4f viewProj, Vertex3f eye)
        {
            // 화면의 (sx, sy) 로 나가는 시선 d 는 a·d = sx, b·d = sy, c·d = 1 을 만족한다 (a, b, c = 클립 x, y, w 의 행)
            Vertex3f a = new Vertex3f(viewProj[0, 0], viewProj[1, 0], viewProj[2, 0]);
            Vertex3f b = new Vertex3f(viewProj[0, 1], viewProj[1, 1], viewProj[2, 1]);
            Vertex3f c = new Vertex3f(viewProj[0, 3], viewProj[1, 3], viewProj[2, 3]);
            Vertex3f right = Cross(b, c), up = Cross(c, a), middle = Cross(a, b);
            float scale = 1.0f / (a.x * right.x + a.y * right.y + a.z * right.z);
            _isFarSeen = false;
            _rise = float.MaxValue;
            for (int i = 0; i < _rays.Length; i++)
            {
                _rays[i] = (right * ((i & 1) == 0 ? -1.0f : 1.0f) + up * ((i & 2) == 0 ? -1.0f : 1.0f) + middle) * scale;
                _isFarSeen |= _rays[i].z < HORIZON_MARGIN;
                _rise = Math.Min(_rise, _rays[i].z <= 0.0f ? -1.0f : _rays[i].z / (float)Math.Sqrt(_rays[i].x * _rays[i].x + _rays[i].y * _rays[i].y + 1.0e-12f));
            }

            _keys.Clear();
            foreach (KeyValuePair<(int x, int y), Surface> pair in _surfaces)
                if (pair.Value.Count > 0 && _ground.IsHighDrawn(pair.Key.x, pair.Key.y, _zoneSize) && IsVisible(viewProj, eye, pair.Key.x, pair.Key.y, pair.Value)) _keys.Add(pair.Key);
            return _isFarSeen || _keys.Count > 0;
        }

        /// <summary>고른 존(`_keys`)의 수면을 그린다.</summary>
        private void RenderSurfaces(Vertex3f eye, uint depth, uint skyLut, uint airLut, uint reflection, int width, int height)
        {
            _shader.Bind();
            _shader.LoadTextures(depth, _scene, _ripple, skyLut, airLut, reflection);
            _shader.LoadFrame(_ground, eye, width, height, _time, _drift);
            _shader.LoadHulls(Hulls, eye);
            foreach ((int x, int y) key in _keys)
            {
                Surface surface = _surfaces[key];
                _shader.LoadZone(eye.x - key.x * (float)_zoneSize, eye.y - key.y * (float)_zoneSize, _ground.GetZoneBlend(key.x, key.y));
                Gl.BindVertexArray(surface.Vao);
                Gl.DrawElements(PrimitiveType.Triangles, surface.Count, DrawElementsType.UnsignedInt, IntPtr.Zero);
            }
            _shader.Unbind();
        }

        /// <summary>시계와 바람의 자리를 옮긴다.</summary>
        private void Advance(float duration)
        {
            _time = (_time + duration) % TIME_RANGE;
            _splashes.Advance(duration);
            if (Wind == null) return;

            Vertex4f flow = Wind.Flow;
            float move = Wind.Speed * DRIFT_SPEED * duration;
            _drift = new Vertex2f((_drift.x + flow.x * move) % 10.0f, (_drift.y + flow.y * move) % 10.0f);      // 셰이더가 1.7 을 곱해 읽으므로 10 마다 돌아가야 이어진다
        }

        /// <summary>존 하나의 수면을 올린다.</summary>
        private Surface Upload(RiverMap.Zone zone)
        {
            const int SIDE = RiverMap.SIDE;
            const int STRIDE = FLOATS_PER_VERTEX * sizeof(float);
            int[] numbers = new int[SIDE * SIDE];       // 칸 -> 꼭짓점 번호 + 1
            float[] rapids = RiverRapids.Make(_map, zone);
            List<float> vertices = new List<float>();
            List<uint> indices = new List<uint>();
            Surface surface = new Surface { MinZ = float.MaxValue, MaxZ = float.MinValue };

            for (int y = 0; y < SIDE - 1; y++)
            {
                for (int x = 0; x < SIDE - 1; x++)
                {
                    int corner = y * SIDE + x;
                    if (!IsWet(zone.Data, corner, corner + 1, corner + SIDE, corner + SIDE + 1)) continue;

                    uint a = AddVertex(zone.Data, rapids, x, y, numbers, vertices, ref surface), b = AddVertex(zone.Data, rapids, x + 1, y, numbers, vertices, ref surface);
                    uint c = AddVertex(zone.Data, rapids, x, y + 1, numbers, vertices, ref surface), d = AddVertex(zone.Data, rapids, x + 1, y + 1, numbers, vertices, ref surface);
                    indices.AddRange(new[] { a, b, d, a, d, c });
                }
            }
            if (indices.Count == 0) return new Surface();

            surface.Count = indices.Count;
            surface.Tops = GetTops(vertices, _zoneSize);
            surface.Vao = Gl.GenVertexArray();
            surface.Vertices = Gl.GenBuffer();
            surface.Indices = Gl.GenBuffer();
            Gl.BindVertexArray(surface.Vao);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, surface.Vertices);
            StructureInstanceBuffer.SetData(BufferTarget.ArrayBuffer, vertices.ToArray(), vertices.Count * sizeof(float), BufferUsage.StaticDraw);
            Gl.VertexAttribPointer(0, 3, VertexAttribType.Float, false, STRIDE, IntPtr.Zero);
            Gl.EnableVertexAttribArray(0);
            Gl.VertexAttribPointer(1, 3, VertexAttribType.Float, false, STRIDE, (IntPtr)(3 * sizeof(float)));
            Gl.EnableVertexAttribArray(1);
            Gl.VertexAttribPointer(2, 1, VertexAttribType.Float, false, STRIDE, (IntPtr)(6 * sizeof(float)));
            Gl.EnableVertexAttribArray(2);
            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, surface.Indices);
            StructureInstanceBuffer.SetData(BufferTarget.ElementArrayBuffer, indices.ToArray(), indices.Count * sizeof(uint), BufferUsage.StaticDraw);
            Gl.BindVertexArray(0);
            Gl.BindBuffer(BufferTarget.ArrayBuffer, 0);
            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, 0);
            return surface;
        }

        /// <summary>지금까지 그린 화면을 베낀다.</summary>
        private void CopyScene(int width, int height)
        {
            if (_scene == 0 || _sceneWidth != width || _sceneHeight != height)
            {
                if (_scene != 0) Gl.DeleteTextures(_scene);
                _scene = Gl.GenTexture();
                _sceneWidth = width;
                _sceneHeight = height;
                Gl.BindTexture(TextureTarget.Texture2d, _scene);
                Gl.TexImage2D(TextureTarget.Texture2d, 0, InternalFormat.Rgba8, width, height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, IntPtr.Zero);
                Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
                Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
                Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
                Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            }
            else Gl.BindTexture(TextureTarget.Texture2d, _scene);
            Gl.CopyTexSubImage2D(TextureTarget.Texture2d, 0, 0, 0, 0, 0, width, height);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            _isSceneCopied = true;
        }

        private void RemoveFar(int centerX, int centerY)
        {
            _keys.Clear();
            foreach ((int x, int y) key in _surfaces.Keys)
                if (Math.Max(Math.Abs(key.x - centerX), Math.Abs(key.y - centerY)) > RADIUS + 1) _keys.Add(key);
            foreach ((int, int) key in _keys)
            {
                Release(_surfaces[key]);
                _surfaces.Remove(key);
            }
        }

        /// <summary>
        /// 존의 상자가 화면에 들어올 수 있는가. 여덟 꼭짓점이 모두 화면의 한쪽 면 밖이면 아니다.
        /// 상자의 바깥에서 모든 시선이 상자와 멀어져도 아니다. 물가에 서서 하늘을 볼 때는 앞의 검사로 걸러지지 않는다
        /// </summary>
        private bool IsVisible(Matrix4x4f viewProj, Vertex3f eye, int zoneX, int zoneY, Surface surface)
        {
            Vertex3f min = new Vertex3f(zoneX * (float)_zoneSize, zoneY * (float)_zoneSize, surface.MinZ);
            Vertex3f max = new Vertex3f(min.x + _zoneSize, min.y + _zoneSize, surface.MaxZ);
            bool isBelow = eye.z <= min.z, isEast = eye.x >= max.x, isWest = eye.x <= min.x, isNorth = eye.y >= max.y, isSouth = eye.y <= min.y;
            foreach (Vertex3f ray in _rays)
            {
                isBelow &= ray.z <= 0.0f;
                isEast &= ray.x >= 0.0f;
                isWest &= ray.x <= 0.0f;
                isNorth &= ray.y >= 0.0f;
                isSouth &= ray.y <= 0.0f;
            }
            if (isBelow || isEast || isWest || isNorth || isSouth) return false;
            if (_rise > 0.0f && !IsHigher(eye, min.x, min.y, surface)) return false;

            int left = 0, right = 0, below = 0, above = 0, behind = 0;
            for (int i = 0; i < 8; i++)
            {
                float x = (i & 1) == 0 ? min.x : max.x, y = (i & 2) == 0 ? min.y : max.y, z = (i & 4) == 0 ? min.z : max.z;
                float clipX = viewProj[0, 0] * x + viewProj[1, 0] * y + viewProj[2, 0] * z + viewProj[3, 0];
                float clipY = viewProj[0, 1] * x + viewProj[1, 1] * y + viewProj[2, 1] * z + viewProj[3, 1];
                float clipW = viewProj[0, 3] * x + viewProj[1, 3] * y + viewProj[2, 3] * z + viewProj[3, 3];
                if (clipX < -clipW) left++;
                if (clipX > clipW) right++;
                if (clipY < -clipW) below++;
                if (clipY > clipW) above++;
                if (clipW <= 0.0f) behind++;
            }
            return left < 8 && right < 8 && below < 8 && above < 8 && behind < 8;
        }

        /// <summary>
        /// 화면이 모두 지평선 위일 때, 존의 수면 가운데 가장 낮은 시선보다 높은 곳이 있는가.
        /// 눈보다 높은 상류의 물만 보일 수 있다. 멀수록 더 높아야 한다
        /// </summary>
        private bool IsHigher(Vertex3f eye, float zoneX, float zoneY, Surface surface)
        {
            if (eye.z >= surface.MaxZ) return false;

            float size = _zoneSize / (float)BLOCKS;
            for (int i = 0; i < surface.Tops.Length; i++)
            {
                float high = surface.Tops[i] - eye.z;
                if (high <= 0.0f) continue;

                float left = zoneX + i % BLOCKS * size, low = zoneY + i / BLOCKS * size;
                float dx = Math.Max(Math.Max(left - eye.x, eye.x - left - size), 0.0f), dy = Math.Max(Math.Max(low - eye.y, eye.y - low - size), 0.0f);
                if (high >= _rise * (float)Math.Sqrt(dx * dx + dy * dy)) return true;
            }
            return false;
        }

        /// <summary>지도를 새로 만들어 파일로 남긴다 (백그라운드)</summary>
        private static RiverMap Make(TilePackReader elevation, TilePackReader feature, long signature, string cachePath)
        {
            Stopwatch watch = Stopwatch.StartNew();
            RiverMapMaker maker = new RiverMapMaker(elevation, feature);
            RiverMap map = maker.Make();
            if (map.Zones.Count == 0)
            {
                Console.WriteLine("[River] 정밀한 땅에 물이 없다");
                return map;
            }
            Console.WriteLine($"[River] 강의 지도를 만듦: 물길 {maker.RiverCount}개, 가장 긴 것 {maker.LongestLength / 1000.0f:F1} km, "
                + $"수면 {maker.LowestLevel:F1} ~ {maker.HighestLevel:F1} m, 존 {map.Zones.Count}개, {watch.ElapsedMilliseconds} ms");
            try
            {
                map.Save(cachePath, signature);
                RiverMapPicture.Save(map, Path.ChangeExtension(cachePath, ".png"));
            }
            catch (Exception e) { Console.WriteLine($"[River] 강의 지도를 남기지 못함 (그리는 데는 문제없다): {e.Message}"); }
            return map;
        }

        /// <summary>네 칸에 모두 수면이 있고, 적어도 하나는 물가에서 가까운가</summary>
        private static bool IsWet(float[] data, int a, int b, int c, int d)
        {
            const int CHANNELS = RiverMap.Zone.CHANNELS;
            if (float.IsNaN(data[a * CHANNELS] + data[b * CHANNELS] + data[c * CHANNELS] + data[d * CHANNELS])) return false;
            return Math.Min(Math.Min(data[a * CHANNELS + 3], data[b * CHANNELS + 3]), Math.Min(data[c * CHANNELS + 3], data[d * CHANNELS + 3])) < DRY_SHORE;
        }

        /// <summary>칸(`BLOCKS`)마다 가장 높은 수면 (m). 칸의 경계에 걸친 수면은 두 칸에 모두 넣는다</summary>
        private static float[] GetTops(List<float> vertices, int zoneSize)
        {
            float[] tops = new float[BLOCKS * BLOCKS];
            for (int i = 0; i < tops.Length; i++) tops[i] = float.NegativeInfinity;

            float size = zoneSize / (float)BLOCKS;
            for (int i = 0; i < vertices.Count; i += FLOATS_PER_VERTEX)
            {
                int right = Math.Min((int)(vertices[i] / size), BLOCKS - 1), left = Math.Max((int)((vertices[i] - RiverMap.CELL) / size), 0);
                int high = Math.Min((int)(vertices[i + 1] / size), BLOCKS - 1), low = Math.Max((int)((vertices[i + 1] - RiverMap.CELL) / size), 0);
                for (int y = low; y <= high; y++)
                    for (int x = left; x <= right; x++) tops[y * BLOCKS + x] = Math.Max(tops[y * BLOCKS + x], vertices[i + 2]);
            }
            return tops;
        }

        private static Vertex3f Cross(Vertex3f a, Vertex3f b) => new Vertex3f(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);

        private static uint AddVertex(float[] data, float[] rapids, int x, int y, int[] numbers, List<float> vertices, ref Surface surface)
        {
            int cell = y * RiverMap.SIDE + x, index = cell * RiverMap.Zone.CHANNELS;
            if (numbers[cell] == 0)
            {
                vertices.Add(x * RiverMap.CELL);
                vertices.Add(y * RiverMap.CELL);
                for (int i = 0; i < FLOATS_PER_VERTEX - 3; i++) vertices.Add(data[index + i]);
                vertices.Add(rapids[cell]);
                numbers[cell] = vertices.Count / FLOATS_PER_VERTEX;
                surface.MinZ = Math.Min(surface.MinZ, data[index]);
                surface.MaxZ = Math.Max(surface.MaxZ, data[index]);
            }
            return (uint)(numbers[cell] - 1);
        }

        private static uint UploadRipple(byte[] pixels)
        {
            uint texture = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, texture);
            GCHandle handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try
            {
                Gl.TexImage2D(TextureTarget.Texture2d, 0, InternalFormat.Rgba8, RiverRipple.SIZE, RiverRipple.SIZE, 0, PixelFormat.Rgba, PixelType.UnsignedByte, handle.AddrOfPinnedObject());
            }
            finally { handle.Free(); }

            Gl.GenerateMipmap(TextureTarget.Texture2d);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.LinearMipmapLinear);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, (int)TextureWrapMode.Repeat);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, (int)TextureWrapMode.Repeat);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            return texture;
        }

        private static void Release(Surface surface)
        {
            if (surface.Vao == 0) return;
            Gl.DeleteVertexArrays(surface.Vao);
            Gl.DeleteBuffers(surface.Vertices, surface.Indices);
        }
    }
}
