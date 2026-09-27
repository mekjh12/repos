using Camera3d;
using Common;
using Common.Abstractions;
using Geometry;
using Model3d;
using Noise;
using Occlusion;
using OpenGL;
using System;
using System.Collections.Generic;
using Terrain.Loader2;
using ZetaExt;

namespace Terrain
{
    public partial class TerrainRenderer2
    {
        struct TerrainTileCoord
        {
            public int x;
            public int y;
            public int dx;
            public int dy;
        }

        // --------------------------------------------------
        // 매프레임 지형을 순회할 때 사용하는 타일 좌표 리스트
        // --------------------------------------------------
        // 현재 프레임에 순회 중인 리전 좌표
        int _currentRegionX = int.MinValue;
        int _currentRegionY = int.MinValue;

        // ── 상수 ─────────────────────────────────────────────────────
        private const float TERRAIN_REGION_WIDTH = Constants.TERRAIN_REGION_SIZE;
        private const int TERRAIN_REGION_COORD_OFFSET = 4;
        private const int TILE_LOW_SIZE = Constants.TERRAIN_TILE_SIZE_LOW;
        private const int TILE_HIGH_SIZE = Constants.TERRAIN_TILE_SIZE_HIGH;
        private const int DEPTH_TILE_COUNT = 9;
        private const int GPU_MAX_SLOTS = 49;
        private const int TILE_RADIUS = 3;
        private const int NEAR_CULL_INSET = 1;

        // ── 핵심 참조 ────────────────────────────────────────────────
        private readonly TerrainStreamingManager2 _streamingManager;
        private TerrainGPUCuller _gpuCuller;

        // ── 메시 ─────────────────────────────────────────────────────
        private uint _lowVao;
        private uint _lowIbo;
        private int _lowCount;

        // ── 재사용 변수 ──────────────────────────────────────────────
        private Matrix4x4f _worldMatrix;
        private float _time = 0f;

        // ── 로딩 관련 변수 ───────────────────────────────────────────
        private bool _aabbUploaded = false;
        private int _originX;
        private int _originY;
        private Plane[] _frustumPlanes;
        private Matrix4x4f _vp;
        private Matrix4x4f _view;

        // ── 변경 감지 ────────────────────────────────────────────────
        private int _lastTileX = int.MinValue;
        private int _lastTileY = int.MinValue;

        // ── 페이드 인-아웃 ────────────────────────────────────────────
        private HashSet<(int, int)> _prevTileSet = new HashSet<(int, int)>();
        private float _fadeStartTime = 0f;
        private bool _isFirstLoad = true;
        private const float FADE_DURATION = 0.2f;
        private readonly List<(int, int)> _fadeOutTiles = new List<(int, int)>();

        // ── 지형 공통 텍스처 ─────────────────────────────────────────
        private TerrainTextureSet _textureSet;
        private readonly Dictionary<uint, ulong> _permanentHandleCache
            = new Dictionary<uint, ulong>(); // 영구 텍스처 전용 (삭제되지 않으므로 캐시 안전)

        // ── 원거리 지형 ──────────────────────────────────────────────
        FarTerrainRenderer _farTerrainRenderer;

        // ── 단층 파라미터 설정 ───────────────────────────────────────
        float _faultScale = 0.0001f;           // UV 스케일 (값이 작을수록 넓은 범위 표현)
        float _displacement = 80.0f;           // 단층으로 인한 상하/좌우 변위량 (미터 단위)
        float _zoneWidth = 0.05f;              // 단층 경계면(각력암)의 폭
        float _intensity = 0.1f;               // 단층 흔적의 시각적 강도

        // ── 속성 ─────────────────────────────────────────────────────
        public bool IsChangedTile { get; private set; }

        // ── 생성자 ───────────────────────────────────────────────────
        public TerrainRenderer2(TerrainStreamingManager2 streamingManager)
        {
            InitializeDebug();

            _streamingManager = streamingManager;
            _worldMatrix = Matrix4x4f.Identity;

            var computeShader = new TerrainCullComputeShader(StrRes.PROJECT_PATH);
            var renderShader = new TerrainRenderShader(StrRes.PROJECT_PATH);
            _gpuCuller = new TerrainGPUCuller(computeShader, renderShader, hiZBuffer: null);

            // 지형 텍스처 세트 초기화
            _textureSet = new TerrainTextureSet();

            // 단층 텍스처 생성
            _textureSet.Fault = FaultTextureMapGenerator.Generate(512, 512, 45);

            // 원거리 단일 메시 지형 렌더러 초기화
            _farTerrainRenderer = new FarTerrainRenderer(_textureSet);

            CreateTerrainMesh();
        }

        public void UpdateHiZBuffer(HierarchyZBuffer hiZBuffer)
        {
            _gpuCuller?.UpdateHiZBuffer(hiZBuffer);
        }

        public bool ToggleHiZCulling()
        {
            _gpuCuller.EnableHiZCulling = !_gpuCuller.EnableHiZCulling;
            return _gpuCuller.EnableHiZCulling;
        }


        public void SetFarTerrainTexture(uint farTexId, uint farNormalTexId)
        {
            _farTerrainRenderer.SetFarTerrainTexture(farTexId, farNormalTexId);
        }

        // ── 지형 공통 텍스처 ─────────────────────────────────────────
        public void InitializeBindlessTextures() => UploadTerrainTextureHandles();

        public void UploadTerrainTextureHandles()
        {
            foreach (var tex in _textureSet.GroundTextures)
                if (tex != null) MakePermanentResident(tex.TextureID);

            MakePermanentResident(_textureSet.Rock?.TextureID ?? 0);
            MakePermanentResident(_textureSet.Road?.TextureID ?? 0);
            MakePermanentResident(_textureSet.River?.TextureID ?? 0);
            MakePermanentResident(_textureSet.Fault?.TextureID ?? 0);
            MakePermanentResident(_textureSet.Detail?.TextureID ?? 0);

            _textureSet.CreateUBO();
            _textureSet.UploadHandles(_permanentHandleCache);
        }

        /// <summary>영구 텍스처(삭제되지 않는) 전용 핸들 캐시.</summary>
        private ulong MakePermanentResident(uint texId)
        {
            if (texId == 0) return 0;
            if (_permanentHandleCache.TryGetValue(texId, out ulong handle)) return handle;

            handle = Gl.GetTextureHandleARB(texId);
            Gl.MakeTextureHandleResidentARB(handle);
            _permanentHandleCache[texId] = handle;
            return handle;
        }

        public void SetWaterNormalMapTexture(string fileName) => _textureSet.WaterNormal = new Texture(fileName);
        public void SetRockTexture(string fileName) => _textureSet.Rock = new Texture(fileName);
        public void SetRoadTexture(string fileName) => _textureSet.Road = new Texture(fileName);
        public void SetMossRockTexture(string fileName) => _textureSet.MossRock = new Texture(fileName);
        public void SetRiverMapTexture(string fileName) => _textureSet.River = new Texture(fileName);
        public void SetDetailTexture(string fileName) => _textureSet.Detail = new Texture(fileName);

        public void SetTerrainLevelTextures(string path, string[] fileNames)
        {
            if (fileNames.Length != _textureSet.GroundCount)
                throw new Exception($"지형 레벨 텍스처 개수는 {_textureSet.GroundCount}개여야 합니다. 현재: {fileNames.Length}");

            for (int i = 0; i < fileNames.Length; i++)
                _textureSet.SetGroundTexture(i, new Texture(path + fileNames[i]));
        }

        // ── 메시 생성 ────────────────────────────────────────────────
        private void CreateTerrainMesh()
        {
            RawModel3d lowPlane = Loader3d.LoadPlaneNxN(n: 4, unitSize: TILE_LOW_SIZE / 4);
            _lowVao = lowPlane.VAO;
            _lowIbo = lowPlane.IBO;
            _lowCount = lowPlane.IndexCount;
        }

        #region HiZ 깊이 패스 데이터
        TerrainDepthRenderData _terrainDepthRenderData;
        private bool _hasDepthRenderData = false;

        private readonly uint[] _depthTexIds = new uint[DEPTH_TILE_COUNT];
        private readonly float[] _depthMinZ = new float[DEPTH_TILE_COUNT];
        private readonly float[] _depthMaxZ = new float[DEPTH_TILE_COUNT];

        public TerrainDepthRenderData TerrainDepthRenderData
        {
            get
            {
                if (!_hasDepthRenderData || IsChangedTile || IsDepthRenderDataStale())
                {
                    _terrainDepthRenderData = BuildTerrainDepthRenderData();
                    _hasDepthRenderData = true;
                }
                return _terrainDepthRenderData;
            }
        }

        private TerrainDepthRenderData BuildTerrainDepthRenderData()
        {
            var data = new TerrainDepthRenderData { VAO = _lowVao, IBO = _lowIbo, Count = _lowCount };

            int idx = 0;
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    int cx = _streamingManager.CurrentTileX + dx;
                    int cy = _streamingManager.CurrentTileY + dy;

                    uint textureId = _streamingManager.GetElevTexture(cx, cy);
                    AABB3f aabb = _streamingManager.GetTileAABB(cx, cy);

                    BuildTileWorldMatrix(cx, cy);
                    data[idx] = new TileData
                    {
                        HeightMapTextureId = textureId,
                        WorldMatrix = _worldMatrix,
                        AABBHeight = new Vertex2f(aabb.Min.z, aabb.Max.z)
                    };

                    _depthTexIds[idx] = textureId;
                    _depthMinZ[idx] = aabb.Min.z;
                    _depthMaxZ[idx] = aabb.Max.z;
                    idx++;
                }

            data.ActiveTileCount = idx;
            return data;
        }

        private bool IsDepthRenderDataStale()
        {
            int idx = 0;
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    int cx = _streamingManager.CurrentTileX + dx;
                    int cy = _streamingManager.CurrentTileY + dy;

                    if (_streamingManager.GetElevTexture(cx, cy) != _depthTexIds[idx]) return true;

                    AABB3f aabb = _streamingManager.GetTileAABB(cx, cy);
                    if (aabb.Min.z != _depthMinZ[idx] || aabb.Max.z != _depthMaxZ[idx]) return true;
                    idx++;
                }
            return false;
        }

        public void BuildTileWorldMatrix(int coordX, int coordY)
        {
            const float OFFSET = Constants.TERRAIN_TILE_SIZE / 2.0f;
            const int TILE_SIZE = Constants.TERRAIN_TILE_SIZE;

            _worldMatrix[3, 0] = coordX * TILE_SIZE + OFFSET;
            _worldMatrix[3, 1] = coordY * TILE_SIZE + OFFSET;
        }
        #endregion

        // ── Update ───────────────────────────────────────────────────
        public void Update(float duration, Camera camera, Matrix4x4f vp, Matrix4x4f view, Polyhedron viewFrustum, HierarchyZBuffer hiZBuffer)
        {
            _time += duration;
            _vp = vp;
            _view = view;
            _frustumPlanes = viewFrustum.Planes;

            // 현재 타일 좌표
            int tx = _streamingManager.CurrentTileX;
            int ty = _streamingManager.CurrentTileY;

            IsChangedTile = (tx != _lastTileX || ty != _lastTileY);
            if (IsChangedTile)
            {
                _lastTileX = tx;
                _lastTileY = ty;
                _aabbUploaded = false;
            }

            if (_streamingManager.IsReady && !_aabbUploaded)
            {
                UploadAabbs();
                _aabbUploaded = true;
            }

            // 페이드아웃 종료 → 49개만 다시 올린 뒤 은퇴 텍스처 해제 (순서 중요)
            if (_aabbUploaded && _fadeOutTiles.Count > 0 && _time - _fadeStartTime >= FADE_DURATION)
            {
                UploadAabbs(isWindowChange: false);
                _streamingManager.ReleaseRetiredTiles();
            }

            if (_gpuCuller != null && _aabbUploaded)
            {
                _gpuCuller.SetUseCellHiZCulling(false);
                _gpuCuller.SetDispatchPlanes(_frustumPlanes);
                _gpuCuller.SetViewProjMatrix(_vp);
                _gpuCuller.SetViewMatrix(_view);
                _gpuCuller.SetMinTile(_originX - TILE_RADIUS, _originY - TILE_RADIUS);
                _gpuCuller.Dispatch();
            }

            // ── 원거리 지형 업데이트 ───────────────────────────────────────────────────
            // 현재 카메라 위치를 기준으로 리전 좌표를 계산한다. (리전 좌표는 타일 좌표보다 4칸 더 넓게 잡는다)
            _currentRegionX = (int)(camera.Position.x / TERRAIN_REGION_WIDTH) + TERRAIN_REGION_COORD_OFFSET;
            _currentRegionY = (int)(camera.Position.y / TERRAIN_REGION_WIDTH) + TERRAIN_REGION_COORD_OFFSET;
            _farTerrainRenderer.Update(camera, viewFrustum, _currentRegionX, _currentRegionY);
        }

        private void UploadAabbs(bool isWindowChange = true)
        {
            _originX = _streamingManager.CurrentTileX;
            _originY = _streamingManager.CurrentTileY;

            const int COUNT = (TILE_RADIUS * 2 + 1) * (TILE_RADIUS * 2 + 1);

            // ── 현재 창 타일 집합 + 나가는 타일 목록 ──
            var currentTileSet = new HashSet<(int, int)>();
            for (int dy = -TILE_RADIUS; dy <= TILE_RADIUS; dy++)
                for (int dx = -TILE_RADIUS; dx <= TILE_RADIUS; dx++)
                    currentTileSet.Add((_originX + dx, _originY + dy));

            _fadeOutTiles.Clear();
            if (isWindowChange && !_isFirstLoad)
                foreach (var key in _prevTileSet)
                    if (!currentTileSet.Contains(key)) _fadeOutTiles.Add(key);

            int total = COUNT + _fadeOutTiles.Count;
            var aabbs = new TerrainGPUCuller.AABB[total];
            var elevHandles = new ulong[total];
            var normalHandles = new ulong[total];
            var tileStates = new int[total];

            int idx = 0;
            void AddTile(int tileX, int tileY, int state)
            {
                ulong elevHandle = _streamingManager.GetElevHandle(tileX, tileY);
                AABB3f aabb = _streamingManager.GetTileAABB(tileX, tileY);

                aabbs[idx] = new TerrainGPUCuller.AABB(aabb.Min, aabb.Max,
                    heightMapIndex: elevHandle != 0 ? idx : -1, tileX: tileX, tileY: tileY);
                elevHandles[idx] = elevHandle;
                normalHandles[idx] = _streamingManager.GetNormalHandle(tileX, tileY);
                tileStates[idx] = state;
                idx++;
            }

            // 창 안 타일: 0=기존, 1=페이드인
            for (int dy = -TILE_RADIUS; dy <= TILE_RADIUS; dy++)
                for (int dx = -TILE_RADIUS; dx <= TILE_RADIUS; dx++)
                {
                    var key = (_originX + dx, _originY + dy);
                    bool isNew = isWindowChange && !_isFirstLoad && !_prevTileSet.Contains(key);
                    AddTile(key.Item1, key.Item2, isNew ? 1 : 0);
                }

            // 나가는 타일: 2=페이드아웃 (은퇴 목록에서 핸들 조회)
            foreach (var key in _fadeOutTiles)
                AddTile(key.Item1, key.Item2, 2);

            _gpuCuller.SetData(aabbs, idx);
            _gpuCuller.Upload();
            _gpuCuller.UploadHeightMapHandles(elevHandles, idx);
            _gpuCuller.UploadNormalMapHandles(normalHandles, idx);
            _gpuCuller.UploadTileStates(tileStates, idx);

            if (!isWindowChange) return;   // 정리용 재업로드는 시각/집합을 건드리지 않음

            _prevTileSet = currentTileSet;
            if (_isFirstLoad) _isFirstLoad = false;
            else _fadeStartTime = _time;
        }

        // ── Render ───────────────────────────────────────────────────
        public void Render(Camera camera, CameraUBO cameraUBO, Matrix4x4f vp, uint cameraUbo, bool isRenderFarTerrain = true)
        {
            float prevNearDistance = camera.NEAR;
            float prevFarDistance = camera.FAR;

            // ── 패스 1: 근거리 메시 렌더링 + 스텐실 쓰기 ──
            Gl.Enable(EnableCap.StencilTest);
            Gl.StencilMask(0xFF);
            Gl.StencilFunc(StencilFunction.Always, 1, 0xFF);
            Gl.StencilOp(StencilOp.Keep, StencilOp.Keep, StencilOp.Replace);

            if (_gpuCuller != null && _aabbUploaded)
            {
                ulong farHandle = MakePermanentResident(_farTerrainRenderer.FarTerrainTexId);
                ulong farNormalHandle = MakePermanentResident(_farTerrainRenderer.FarTerrainNormalTexId);
                _gpuCuller.SetFadeParams(_time, _fadeStartTime, FADE_DURATION, farHandle, farNormalHandle);

                _textureSet.BindUBO();
                _gpuCuller.Draw(cameraUbo);
                _textureSet.UnbindUBO();
            }

            // ── 패스 2: 원거리 메시 렌더링 + 스텐실 읽기 ──
            if (!isRenderFarTerrain) return;

            Gl.StencilFunc(StencilFunction.Equal, 0, 0xFF);
            Gl.StencilMask(0x00);
            Gl.StencilOp(StencilOp.Keep, StencilOp.Keep, StencilOp.Keep);

            // 근거리 7×7 창 아래의 원거리 패치는 TCS에서 컬링
            // (근거리가 올라가 있지 않으면 구멍이 생기므로 비활성)
            if (_aabbUploaded)
            {
                int r = TILE_RADIUS - NEAR_CULL_INSET;   // 3 - 1 = 2 → 가운데 5×5만 컬링
                float minX = (_originX - r) * TILE_LOW_SIZE + 50;
                float minY = (_originY - r) * TILE_LOW_SIZE + 50;
                float maxX = (_originX + r + 1) * TILE_LOW_SIZE - 50;
                float maxY = (_originY + r + 1) * TILE_LOW_SIZE - 50;
                _farTerrainRenderer.SetNearCullRect(minX, minY, maxX, maxY);
            }
            else
            {
                _farTerrainRenderer.DisableNearCull();
            }

            float result = GpuTimerManager.GetMilliseconds("FarTerrainShader");
            _farTerrainRenderer.Render(camera, cameraUBO, prevNearDistance, prevFarDistance);
        }
    }
}