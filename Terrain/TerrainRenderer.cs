using Camera3d;
using Common;
using Common.Abstractions;
using Geometry;
using Model3d;
using Noise;
using Occlusion;
using OpenGL;
using Shader;
using System;
using System.Collections.Generic;
using Terrain.Terrain;
using ZetaExt;

namespace Terrain
{
    public partial class TerrainRenderer
    {
        // --------------------------------------------------------
        // 내부 사용 상수 
        // --------------------------------------------------------
        private const float TERRAIN_REGION_WIDTH = Constants.TERRAIN_TILE_SIZE * 9.0f;

        // --------------------------------------------------------
        // 내부 핵심 사용 변수
        // --------------------------------------------------------
        float _time = 0.0f;                 // 누적 시간 (초 단위)
        private float _lastHizTime = -1f;   // 마지막 HiZ 테스트 시간 (ms)
        Matrix4x4f _worldMatrix;            // 타일 월드 변환 행렬을 위한 재사용 변수
        TerrainStreamingManager _streamingManager;

        // --------------------------------------------------------
        // 내부 사용 지형 좌표 구조체
        // --------------------------------------------------------

        struct TerrainTileCoord
        {
            public int x; // 타일 좌표 X
            public int y; // 타일 좌표 Y
            public int dx; // 중심 타일로부터의 상대 좌표 X (-1, 0, 1)
            public int dy; // 중심 타일로부터의 상대 좌표 Y (-1, 0, 1)
        }

        // --------------------------------------------------
        // 매프레임 지형을 순회할 때 사용하는 타일 좌표 리스트
        // --------------------------------------------------
        // 현재 프레임에 순회 중인 리전 좌표
        int _currentRegionX = int.MinValue;
        int _currentRegionY = int.MinValue;

        // 이전 프레임에 렌더링한 타일 좌표 (변경 감지용)
        private int _lastTileX = int.MinValue;
        private int _lastTileY = int.MinValue;
        private int _lastRenderedTileCount;

        // 전체 타일 후보 리스트 (컬링 전)
        private TerrainTileCoord[] _travHighTileCoords;         // 항상 9개 고정
        private List<TerrainTileCoord[]> _travLowTileCoords;     // 타입별 최대 개수
        private int _travHighTileCount = 0;                     // 실제 개수 (0~9)
        private int[] _travLowTileCounts = new int[5];          // 타입별 개수 (0: 외곽, 1: +X 인접, 2: +Y 인접, 3: -X 인접, 4: -Y 인접)

        // 컬링(뷰프러스텀+HiZ) 후 실제 렌더링 타일 리스트
        private TerrainTileCoord[] _renderHighCoords;
        private List<TerrainTileCoord[]> _renderLowCoords;
        private int _renderHighTileCount = 0;                   // 실제 개수 (0~9)
        private int[] _renderLowTileCounts = new int[5];        // 타입별 개수 (0: 외곽, 1: +X 인접, 2: +Y 인접, 3: -X 인접, 4: -Y 인접)

        // 컬링 후 실제 렌더링할 타일 좌표 딕셔너리
        private Dictionary<long, bool> _renderTileDict;         // 빠른 조회를 위해서 비트패킹을 적용함

        // --------------------------------------------------------
        // 지형 VAO/IBO 및 카운트 (고해상도 1개, 저해상도 5개)
        // --------------------------------------------------------
        // 고해상도 지형 렌더링 변수들
        uint _vao = 0;
        uint _ibo = 0;
        int _count = 0;

        // 저해상도 지형 변수(5개)
        uint[] _vao1 = new uint[5];
        uint[] _ibo1 = new uint[5];
        int[] _count1 = new int[5];

        // --------------------------------------------------------
        // 원거리 지형
        // --------------------------------------------------------
        FarTerrainRenderer _farTerrainRenderer;

        // --------------------------------------------------------
        // 단층 파라미터 설정
        // --------------------------------------------------------
        float _faultScale = 0.0001f;           // UV 스케일 (값이 작을수록 넓은 범위 표현)
        float _displacement = 80.0f;           // 단층으로 인한 상하/좌우 변위량 (미터 단위)
        float _zoneWidth = 0.05f;              // 단층 경계면(각력암)의 폭
        float _intensity = 0.1f;               // 단층 흔적의 시각적 강도

        // --------------------------------------------------------
        // GPU 컬링
        // --------------------------------------------------------
        public bool UseGpuCulling { get; set; } = false;
        private TerrainGPUCuller _gpuCuller;
        private Dictionary<int, TerrainTileCoord> _gpuUploadedTiles;
        private readonly TerrainGPUCuller.AABB[] _gpuAabbScratch;// 최대 49개 (고해상도 9 + 저해상도 최대 40)

        // --------------------------------------------------
        // 셰이더
        // --------------------------------------------------
        TerrainTessellationShader _shader;
        TerrainNormalLineShader _nshader;
        TerrainShadowMapShader _shadowShader;
        AABBBoxShader _boxShader;
        WaterSurfaceShader _waterShader;
        TerrainGpuDrivenShader _gpuDrivenShader;

        // --------------------------------------------------
        // 텍스처
        // --------------------------------------------------
        TerrainTextureSet _textureSet;

        // --------------------------------------------------
        // 속도 향상을 위한 재사용 변수들
        // --------------------------------------------------
        uint _heightMapTextureId = 0;       // 현재 타일의 높이맵 텍스처 ID (타일의 상태에 따라 고해상도 또는 저해상도일 수 있음)
        uint _normalMapTextureId = 0;       // 현재 타일의 노멀맵 텍스처 ID (타일의 상태에 따라 고해상도 또는 저해상도일 수 있음)
        uint _featureMapTextureId = 0;      // 현재 타일의 피처맵 텍스처 ID (타일의 상태에 따라 고해상도 또는 저해상도일 수 있음)
        uint _waterNormalMapTexId = 0;      // 수면 노멀맵 텍스처 ID (타일의 상태에 따라 고해상도 또는 저해상도일 수 있음)

        private ulong[] _gpuHeightMapHandles = new ulong[49];
        private ulong[] _gpuNormalMapHandles = new ulong[49];
        private ulong[] _gpuFeatureMapHandles = new ulong[49];
        // 핸들 캐시 (텍스처 ID → Bindless 핸들)
        private Dictionary<uint, ulong> _bindlessHandleCache = new Dictionary<uint, ulong>();

        int _aabbUpdateFrame = 0;               // AABB 업데이트를 위한 프레임 카운터
        const int AABB_UPDATE_INTERVAL = 10;    // AABB 업데이트 간격 (프레임 단위)

        /// <summary>
        /// 물 렌더링시 사용되는 클리핑 평면을 설정합니다. (기본값: 클리핑 없음)
        /// </summary>
        private Vertex4f _clipPlane = new Vertex4f(0, 0, 1, 1e10f); // 기본값: 클리핑 없음

        public uint WaterNormalMapTexId => _waterNormalMapTexId;

        private uint _cameraUbo;

        public void SetClipPlane(Vertex4f plane)
        {
            _clipPlane = plane;
        }

        // --------------------------------------------------
        // 미정리 변수
        // --------------------------------------------------
        // 강 메시 (AABB 쿼드 패치)
        uint _riverVao = 0;
        uint _riverIbo = 0;
        int _riverCount = 0;
        ShadowMap _shadowmap;


        // --------------------------------------------------------
        // 속성
        // --------------------------------------------------------
        public bool IsDebugMode { get; set; } = false;
        public bool IsChangedTile { get; set; } = false;
        public uint HeightMapTextureId => _heightMapTextureId;
        private static long PackTileKey(int x, int y) => ((long)(uint)x << 32) | (uint)y;

        // --------------------------------------------------------
        // 생성자
        // --------------------------------------------------------

        public TerrainRenderer(TerrainStreamingManager streamingManager)
        {
            // 디버그 별도 파일을 가지고 있으므로, 디버그 모드 초기화는 생성자에서 수행한다.
            InitializeDebug();

            _shader = ShaderManager.Instance.GetShader<TerrainTessellationShader>();
            _shadowmap = new ShadowMap(2048, 2048);  // 해상도 상향 권장

            ShaderManager.Instance.AddShader(new AABBBoxShader(StrRes.PROJECT_PATH));
            _boxShader = ShaderManager.Instance.GetShader<AABBBoxShader>();
            _shadowShader = new TerrainShadowMapShader(StrRes.PROJECT_PATH);
            _nshader = new TerrainNormalLineShader(StrRes.PROJECT_PATH);
            _waterShader = new WaterSurfaceShader(StrRes.PROJECT_PATH);
            _tileGridDebugShader = new TileGridDebugShader(StrRes.PROJECT_PATH);
            _gpuDrivenShader = new TerrainGpuDrivenShader(StrRes.PROJECT_PATH);

            _streamingManager = streamingManager;

            CreateTerrainMesh(32, 8);
            CreateRiverMesh(32);

            // 매프레임 고해상도와 저해상도 리전을 순회하기 위한 리스트
            const uint HIGH_REGION_COUNT = 3 * 3;
            _travHighTileCoords = new TerrainTileCoord[HIGH_REGION_COUNT];

            const int LOW_COUNT_DIRECTIONAL = 3;
            const int LOW_COUNT_OUTER = 28;

            // 후보 리스트 (컬링 전)
            _travLowTileCoords = new List<TerrainTileCoord[]>(5);
            _travLowTileCoords.Add(new TerrainTileCoord[LOW_COUNT_OUTER]);
            _travLowTileCoords.Add(new TerrainTileCoord[LOW_COUNT_DIRECTIONAL]);
            _travLowTileCoords.Add(new TerrainTileCoord[LOW_COUNT_DIRECTIONAL]);
            _travLowTileCoords.Add(new TerrainTileCoord[LOW_COUNT_DIRECTIONAL]);
            _travLowTileCoords.Add(new TerrainTileCoord[LOW_COUNT_DIRECTIONAL]);

            // 렌더링 리스트 (컬링 후)
            _renderHighCoords = new TerrainTileCoord[HIGH_REGION_COUNT];
            _renderLowCoords = new List<TerrainTileCoord[]>(5);
            _renderLowCoords.Add(new TerrainTileCoord[LOW_COUNT_OUTER]);
            _renderLowCoords.Add(new TerrainTileCoord[LOW_COUNT_DIRECTIONAL]);
            _renderLowCoords.Add(new TerrainTileCoord[LOW_COUNT_DIRECTIONAL]);
            _renderLowCoords.Add(new TerrainTileCoord[LOW_COUNT_DIRECTIONAL]);
            _renderLowCoords.Add(new TerrainTileCoord[LOW_COUNT_DIRECTIONAL]);

            // 렌더링할 타일 좌표를 빠르게 조회하기 위한 딕셔너리 초기화
            _renderTileDict = new Dictionary<long, bool>();
            _renderTileDict.Clear();

            // 지형 텍스처 세트 초기화
            _textureSet = new TerrainTextureSet();

            // 단층 텍스처 생성
            _textureSet.Fault = FaultTextureMapGenerator.Generate(512, 512, 45);

            _gpuAabbScratch = new TerrainGPUCuller.AABB[49];

            // 원거리 단일 메시 지형 렌더러 초기화
            _farTerrainRenderer = new FarTerrainRenderer(_textureSet);
        }

        public void UpdateHiZBuffer(HierarchyZBuffer hiZBuffer)
        {
            _gpuCuller?.UpdateHiZBuffer(hiZBuffer);
        }

        private ulong MakeResident(uint texId)
        {
            if (texId == 0) return 0;
            if (_bindlessHandleCache.TryGetValue(texId, out ulong handle)) return handle;

            handle = Gl.GetTextureHandleARB(texId);
            Gl.MakeTextureHandleResidentARB(handle);
            _bindlessHandleCache[texId] = handle;
            return handle;
        }

        /// <summary>
        /// GPU HiZ 컬러 초기화.
        /// Init3d()에서 HierarchyZBuffer 초기화 이후 호출합니다.
        /// </summary>
        public void InitGpuCuller(HierarchyZBuffer hiZBuffer)
        {
            var computeShader = new TerrainCullComputeShader(StrRes.PROJECT_PATH);
            var renderShader = new TerrainRenderShader(StrRes.PROJECT_PATH);

            _gpuCuller = new TerrainGPUCuller(computeShader, renderShader, hiZBuffer);
        }

        /// <summary>
        /// 지형 공통 텍스처 바인드리스 핸들을 초기화한다.
        /// 모든 텍스처 로드 완료 후 명시적으로 호출할 것.
        /// </summary>
        public void InitializeBindlessTextures()
        {
            UploadTerrainTextureHandles();
        }

        #region HiZ 버퍼 렌더링에 필요한 타일 데이터 구조체
        TerrainDepthRenderData _terrainDepthRenderData;

        /// <summary>
        /// HiZ버퍼 렌더링에 필요한 데이터를 제공합니다. 
        /// 타일이 변경된 경우에만 새로 구축하고 타일이 변경되지 않았으면 이전에 구축된 데이터를 반환합니다.
        /// </summary>
        public TerrainDepthRenderData TerrainDepthRenderData
        {
            get
            {
                if (IsChangedTile)
                {
                    _terrainDepthRenderData = BuildTerrainDepthRenderData();
                    return _terrainDepthRenderData;
                }
                else
                {
                    return _terrainDepthRenderData;
                }
            }
        }

        /// <summary>
        /// 중앙과 주변 8개 타일에 대한 텍스처 ID와 AABB 정보를 기반으로 TerrainDepthRenderData 구조체를 구축합니다.
        /// </summary>
        private TerrainDepthRenderData BuildTerrainDepthRenderData()
        {
            TerrainDepthRenderData data = new TerrainDepthRenderData
            {
                VAO = _vao,
                IBO = _ibo,
                Count = _count
            };

            int idx = 0;
            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dy = -1; dy <= 1; dy++)
                {
                    int cx = _streamingManager.CurrentTileX + dx;
                    int cy = _streamingManager.CurrentTileY + dy;

                    uint textureId = _streamingManager.GetTileTexture(cx, cy);
                    AABB3f aabb = _streamingManager.GetTileAABB(cx, cy);

                    BuildTileWorldMatrix(cx, cy);

                    data[idx++] = new TileData
                    {
                        HeightMapTextureId = textureId,
                        WorldMatrix = _worldMatrix,
                        AABBHeight = new Vertex2f(aabb.Min.z, aabb.Max.z)
                    };
                }
            }

            data.ActiveTileCount = idx;
            return data;
        }
        #endregion

        #region 메시 생성 영역
        private void CreateRiverMesh(int patchGridSize = 32)
        {
            RawModel3d riverPlane = Loader3d.LoadPlaneNxN(patchGridSize / 2,
                (int)((1024 + 32) / patchGridSize));
            _riverVao = riverPlane.VAO;
            _riverIbo = riverPlane.IBO;
            _riverCount = riverPlane.IndexCount;
        }

        private void CreateTerrainMesh(int resHigh = 32, int resLow = 2)
        {
            int tileSize = Constants.TERRAIN_TILE_SIZE;

            RawModel3d planeNxN = Loader3d.LoadPlaneNxN(resHigh / 2, tileSize / resHigh);
            _vao = planeNxN.VAO;
            _ibo = planeNxN.IBO;
            _count = planeNxN.IndexCount;

            for (int i = 0; i < 5; i++)
            {
                CreateAdaptivePlane(i, resHigh, resLow);
            }

            _worldMatrix = Matrix4x4f.Identity;
        }

        private void CreateAdaptivePlane(int index, int resHigh = 32, int resLow = 2)
        {
            int tileSize = Constants.TERRAIN_TILE_SIZE;

            bool[] edgeFlags = new bool[4];

            if (index == 0) edgeFlags = new bool[] { false, false, false, false };
            if (index == 1) edgeFlags = new bool[] { false, false, true, false };
            if (index == 2) edgeFlags = new bool[] { false, false, false, true };
            if (index == 3) edgeFlags = new bool[] { true, false, false, false };
            if (index == 4) edgeFlags = new bool[] { false, true, false, false };

            RawModel3d adaptivePlane = Loader3d.LoadAdaptivePlane(
                innerN: resLow / 2,
                edgeN: resHigh / 2,
                unitSize: tileSize / resLow,
                edgeFlags: edgeFlags
            );

            _vao1[index] = adaptivePlane.VAO;
            _ibo1[index] = adaptivePlane.IBO;
            _count1[index] = adaptivePlane.IndexCount;
        }
        #endregion

        #region 텍스처 로드 영역


        /// <summary>
        /// 지형 공통 텍스처 핸들을 UBO에 업로드한다.
        /// 텍스처 세트가 모두 로드된 후 1회 호출.
        /// </summary>
        public void UploadTerrainTextureHandles()
        {
            // Ground0~4, Rock, Road, River, Fault, Detail 을
            // MakeResident로 resident 상태로 만든 뒤 UBO 업로드
            foreach (var tex in _textureSet.GroundTextures)
                if (tex != null) MakeResident(tex.TextureID);

            MakeResident(_textureSet.Rock?.TextureID ?? 0);
            MakeResident(_textureSet.Road?.TextureID ?? 0);
            MakeResident(_textureSet.River?.TextureID ?? 0);
            MakeResident(_textureSet.Fault?.TextureID ?? 0);
            MakeResident(_textureSet.Detail?.TextureID ?? 0);

            _textureSet.CreateUBO();
            _textureSet.UploadHandles(_bindlessHandleCache);
        }

        public void SetMossRockTexture(string fileName)
        {
            _textureSet.MossRock = new Texture(fileName);
        }

        public void SetRiverMapTexture(string fileName)
        {
            _textureSet.River = new Texture(fileName);
        }

        public void SetWaterNormalMapTexture(string fileName)
        {
            _textureSet.WaterNormal = new Texture(fileName);
            _waterNormalMapTexId = _textureSet.WaterNormal.TextureID;
        }

        public void SetRockTexture(string fileName)
        {
            _textureSet.Rock = new Texture(fileName);
        }

        public void SetRoadTexture(string fileName)
        {
            _textureSet.Road = new Texture(fileName);
        }

        public void SetTerrainLevelTextures(string path, string[] fileNames)
        {
            if (fileNames.Length != _textureSet.GroundCount)
            {
                throw new Exception($"지형 레벨 텍스처 개수는 {_textureSet.GroundCount}개여야 합니다. 현재 개수: {fileNames.Length}");
            }

            for (int i = 0; i < fileNames.Length; i++)
                _textureSet.SetGroundTexture(i, new Texture(path + fileNames[i]));
        }

        public void SetFarTerrainTexture(uint farTexId, uint farNormalTexId)
        {
            _farTerrainRenderer.SetFarTerrainTexture(farTexId, farNormalTexId);
        }

        public void SetDetailTexture(string fileName)
        {
            _textureSet.Detail = new Texture(fileName);
        }

        public void LoadTerrainNormalMap(uint textureId)
        {
            _textureSet.NormalTextureId = textureId;
        }
        #endregion

        public void Update(float duration, Camera camera, Matrix4x4f vp, Matrix4x4f view,
           Polyhedron viewFrustum, HierarchyZBuffer hiZBuffer, bool useCellHiZCulling = false)
        {
            _time += duration;

            // 현재 카메라 위치를 기준으로 리전 좌표를 계산한다. (리전 좌표는 타일 좌표보다 4칸 더 넓게 잡는다)
            _currentRegionX = (int)(camera.Position.x / TERRAIN_REGION_WIDTH) + 4;
            _currentRegionY = (int)(camera.Position.y / TERRAIN_REGION_WIDTH) + 4;

            // 현재 타일 좌표를 가져온다.
            int currentTileX = _streamingManager.CurrentTileX;
            int currentTileY = _streamingManager.CurrentTileY;

            // 타일 좌표가 변경되었는지 확인하고, 변경되었다면 IsChangedTile을 true로 설정한다.
            if (currentTileX != _lastTileX || currentTileY != _lastTileY)
            {
                _lastTileX = currentTileX;
                _lastTileY = currentTileY;
                IsChangedTile = true;
            }
            else
            {
                IsChangedTile = false;
            }

            // 타일 후보 리스트를 갱신한다. (컬링 없음)
            UpdateTileTravCoords();

            // 컬링을 적용하여 실제 렌더링할 타일 리스트를 갱신한다.
            if (UseGpuCulling && _gpuCuller != null)
            {
                // -- GPU 컬링을 사용하여 렌더링
                if (IsChangedTile)
                {
                    // 타일이 변경되었으므로 GPU 컬링용 AABB를 즉시 업로드
                    UploadGpuCullerAABBs();
                    _aabbUpdateFrame = 0;
                }
                else if (!_streamingManager.IsAllTilesReady)
                {
                    // 타일이 모두 준비되지 않았으므로 GPU 컬링용 AABB를 일정 간격으로 업로드
                    _aabbUpdateFrame++;
                    if (_aabbUpdateFrame >= AABB_UPDATE_INTERVAL)
                    {
                        _aabbUpdateFrame = 0;
                        UploadGpuCullerAABBs();
                    }
                }

                // GPU 컬링을 수행하여 실제 렌더링할 타일 리스트를 갱신
                _gpuCuller.SetDispatchPlanes(viewFrustum.Planes);
                _gpuCuller.SetViewProjMatrix(vp);
                _gpuCuller.SetViewMatrix(view);
                _gpuCuller.SetPyramidSsboId(_streamingManager.PyramidSsboId);
                _gpuCuller.SetMinTile(_streamingManager.CurrentTileX - 3, _streamingManager.CurrentTileY - 3);
                _gpuCuller.SetUseCellCulling(_streamingManager.IsAllTilesReady && _streamingManager.IsPyramidVisualSaved);
                //_gpuCuller.SetUseCellHiZCulling(useCellHiZCulling);
                _gpuCuller.Dispatch();
            }
            else
            {
                // -- CPU 컬링을 사용하여 렌더링
                ApplyCulling(vp, view, viewFrustum, hiZBuffer);
            }

            _farTerrainRenderer.Update(camera, viewFrustum, _currentRegionX, _currentRegionY);
        }

        /// <summary>
        /// 캐시된 핸들을 모두 non-resident 로 되돌리고 캐시를 비운다.
        /// </summary>
        private void ResetBindlessHandleCache()
        {
            foreach (ulong handle in _bindlessHandleCache.Values)
                Gl.MakeTextureHandleNonResidentARB(handle);

            while (Gl.GetError() != ErrorCode.NoError) { }

            _bindlessHandleCache.Clear();
        }

        private void UploadGpuCullerAABBs()
        {
            ResetBindlessHandleCache();

            if (_gpuUploadedTiles == null)
                _gpuUploadedTiles = new Dictionary<int, TerrainTileCoord>();
            else
                _gpuUploadedTiles.Clear();

            int idx = 0;

            for (int i = 0; i < _travHighTileCount; i++)
                FillGpuTileSlot(idx++, ref _travHighTileCoords[i]);

            for (int typeIdx = 0; typeIdx < 5; typeIdx++)
            {
                int count = _travLowTileCounts[typeIdx];
                for (int i = 0; i < count; i++)
                    FillGpuTileSlot(idx++, ref _travLowTileCoords[typeIdx][i]);
            }

            _gpuCuller.SetData(_gpuAabbScratch, idx);
            _gpuCuller.Upload();
            _gpuCuller.UploadHeightMapHandles(_gpuHeightMapHandles, idx);
            _gpuCuller.UploadNormalMapHandles(_gpuNormalMapHandles, idx);
            _gpuCuller.UploadFeatureMapHandles(_gpuFeatureMapHandles, idx);

            // 캐시가 비워졌으므로 지형 공통 텍스처 핸들도 재발급 + UBO 재업로드
            UploadTerrainTextureHandles();

            // 타일 구성이 바뀌었으므로 다음 프레임에 즉시 리드백
            _debugReadbackFrame = DEBUG_READBACK_INTERVAL;
        }

        /// <summary>
        /// 텍스처를 삭제하기 직전에 반드시 호출해야 한다.
        /// </summary>
        public void InvalidateBindlessHandle(uint texId)
        {
            if (texId == 0) return;
            if (!_bindlessHandleCache.TryGetValue(texId, out ulong handle)) return;

            Gl.MakeTextureHandleNonResidentARB(handle);
            _bindlessHandleCache.Remove(texId);
        }

        /// <summary>
        /// 타일 1개 분량의 AABB + 바인드리스 핸들 3종을 슬롯에 채운다.
        /// </summary>
        private void FillGpuTileSlot(int idx, ref TerrainTileCoord coord)
        {
            AABB3f aabb = _streamingManager.GetTileAABB(coord.x, coord.y);

            _gpuUploadedTiles[idx] = coord;
            _gpuAabbScratch[idx] = new TerrainGPUCuller.AABB(aabb.Min, aabb.Max,
                heightMapIndex: idx, tileX: coord.x, tileY: coord.y);

            uint heightTexId = _streamingManager.GetTileTexture(coord.x, coord.y);
            uint normalTexId = _streamingManager.GetTileNormalTexture(coord.x, coord.y, out _);
            uint featureTexId = _streamingManager.GetTileFeatureTexture(coord.x, coord.y);

            _gpuHeightMapHandles[idx] = MakeResident(heightTexId);
            _gpuNormalMapHandles[idx] = MakeResident(normalTexId);
            _gpuFeatureMapHandles[idx] = MakeResident(featureTexId);
        }

        /// <summary>
        /// 타일 후보 리스트를 갱신한다. (컬링 없음)
        /// </summary>
        private void UpdateTileTravCoords()
        {
            int tileLowRadius = _streamingManager.LowTileRadius;
            int originX = _streamingManager.CurrentTileX;
            int originY = _streamingManager.CurrentTileY;

            _travHighTileCount = 0;
            for (int i = 0; i < 5; i++) _travLowTileCounts[i] = 0;

            for (int dx = -tileLowRadius; dx <= tileLowRadius; dx++)
            {
                for (int dy = -tileLowRadius; dy <= tileLowRadius; dy++)
                {
                    int absX = Math.Abs(dx);
                    int absY = Math.Abs(dy);
                    int cx = originX + dx;
                    int cy = originY + dy;

                    if (absX <= 1 && absY <= 1)
                    {
                        ref TerrainTileCoord h = ref _travHighTileCoords[_travHighTileCount++];
                        h.x = cx; h.y = cy; h.dx = dx; h.dy = dy;
                    }
                    else
                    {
                        int typeIdx = GetLowTileType(dx, dy, absX, absY);
                        ref TerrainTileCoord l = ref _travLowTileCoords[typeIdx][_travLowTileCounts[typeIdx]++];
                        l.x = cx; l.y = cy; l.dx = dx; l.dy = dy;
                    }
                }
            }
        }


        public void RenderTerrain(Camera camera, Matrix4x4f vp, Matrix4x4f view, bool isClipPlane = false)
        {
            if (UseGpuCulling && _gpuCuller != null)
            {
                // GPU 컬링을 사용하여 렌더링
                _textureSet.BindUBO();
                _gpuCuller.Draw(_cameraUbo);
                _textureSet.UnbindUBO();
            }
            else
            {
                // CPU 컬링을 사용하여 렌더링
                RenderTerrainCpu(camera, vp, view, isClipPlane);
            }
        }

        public void Render(Camera camera, CameraUBO cameraUBO, Matrix4x4f vp, Matrix4x4f view, bool isRenderFarTerrain = true)
        {
            float prevNearDistance = camera.NEAR;
            float prevFarDistance = camera.FAR;
            _cameraUbo = cameraUBO.UboHandle;

            // ── 패스 1: 근거리 메시 렌더링 + 스텐실 쓰기 ──
            Gl.Enable(EnableCap.StencilTest);
            Gl.StencilMask(0xFF);
            Gl.StencilFunc(StencilFunction.Always, 1, 0xFF);
            Gl.StencilOp(StencilOp.Keep, StencilOp.Keep, StencilOp.Replace);

            using (PerfTimer.Measure("RenderTerrain"))
            {
                RenderTerrain(camera, vp, view, isClipPlane: false);
            }

            // ── 패스 2: 원거리 메시 렌더링 + 스텐실 읽기 ──
            if (!isRenderFarTerrain) return;

            Gl.StencilFunc(StencilFunction.Equal, 0, 0xFF);
            Gl.StencilMask(0x00);
            Gl.StencilOp(StencilOp.Keep, StencilOp.Keep, StencilOp.Keep);

            float result = GpuTimerManager.GetMilliseconds("FarTerrainShader");
            if (result >= 0)
            {
                _lastHizTime = result;
            }
            _farTerrainRenderer.Render(camera, cameraUBO, prevNearDistance, prevFarDistance);
        }

        public void RenderWaterSurface(Camera camera, Matrix4x4f vp,
            uint gPositionTexId, uint gAlbedoTexId, uint skyTexId,
            int screenW, int screenH, float waveScale)
        {
            int currentTileX = _streamingManager.CurrentTileX;
            int currentTileY = _streamingManager.CurrentTileY;
            int tileRadius = _streamingManager.LowTileRadius;
            const int TILE_SIZE = Constants.TERRAIN_TILE_SIZE;

            _waterShader.Bind();
            Gl.Disable(EnableCap.CullFace);

            _waterShader.LoadWaterColor(0.1f, 0.4f, 0.8f, 0.5f);
            _waterShader.LoadWaterOffset(-0.3f);
            _waterShader.LoadFresnelPower(3.0f);
            _waterShader.LoadFresnelColor(0.8f, 0.9f, 1.0f, 1.0f);
            _waterShader.LoadTime(_time);
            _waterShader.LoadFlowSpeed(0.01f);
            _waterShader.LoadGPosition(gPositionTexId);
            _waterShader.LoadGAlbedo(gAlbedoTexId);
            _waterShader.LoadScreenSize(screenW, screenH);
            _waterShader.LoadSSRStrength(0.8f);
            _waterShader.LoadFoamDepth(1.0f);
            _waterShader.LoadFoamStrength(0.6f);
            _waterShader.LoadSkyTexture(skyTexId);
            _waterShader.LoadWaveScale(waveScale);
            _waterShader.LoadWaterNormalMap(_waterNormalMapTexId);

            for (int dy = -tileRadius; dy <= tileRadius; dy++)
            {
                for (int dx = -tileRadius; dx <= tileRadius; dx++)
                {
                    int tileX = currentTileX + dx;
                    int tileY = currentTileY + dy;

                    _renderTileDict.TryGetValue(PackTileKey(tileX, tileY), out bool isRenderTile);
                    if (!isRenderTile) continue;

                    if (!_streamingManager.TryGetWaterMesh(tileX, tileY, out uint vao, out uint indexCount))
                        continue;

                    uint featureTexId = _streamingManager.GetTileFeatureTexture(tileX, tileY);
                    uint heightTexId = _streamingManager.GetTileTexture(tileX, tileY);

                    _worldMatrix = Matrix4x4f.Identity;
                    _worldMatrix[0, 0] = TILE_SIZE;
                    _worldMatrix[1, 1] = TILE_SIZE;
                    _worldMatrix[2, 2] = 1.0f;
                    _worldMatrix[3, 0] = tileX * TILE_SIZE;
                    _worldMatrix[3, 1] = tileY * TILE_SIZE;

                    _waterShader.LoadModelMatrix(_worldMatrix);
                    _waterShader.LoadFeatureMap(featureTexId);
                    _waterShader.LoadHeightTextureMap(heightTexId);

                    Gl.BindVertexArray(vao);
                    Gl.DrawElements(PrimitiveType.Triangles,
                        (int)indexCount, DrawElementsType.UnsignedInt, IntPtr.Zero);
                    Gl.BindVertexArray(0);
                }
            }

            _worldMatrix = Matrix4x4f.Identity;
            Gl.Enable(EnableCap.CullFace);
            _waterShader.Unbind();
        }


        public void RenderWaterMeshOnly(Common.IWaterTileShader waterShader)
        {
            int currentTileX = _streamingManager.CurrentTileX;
            int currentTileY = _streamingManager.CurrentTileY;
            int tileRadius = _streamingManager.LowTileRadius;
            const int TILE_SIZE = Constants.TERRAIN_TILE_SIZE;

            Gl.Disable(EnableCap.CullFace);

            for (int dy = -tileRadius; dy <= tileRadius; dy++)
                for (int dx = -tileRadius; dx <= tileRadius; dx++)
                {
                    int tileX = currentTileX + dx;
                    int tileY = currentTileY + dy;

                    _renderTileDict.TryGetValue(PackTileKey(tileX, tileY), out bool isRender);
                    if (!isRender) continue;

                    if (!_streamingManager.TryGetWaterMesh(tileX, tileY,
                            out uint vao, out uint indexCount)) continue;

                    _worldMatrix = Matrix4x4f.Identity;
                    _worldMatrix[0, 0] = TILE_SIZE;
                    _worldMatrix[1, 1] = TILE_SIZE;
                    _worldMatrix[3, 0] = tileX * TILE_SIZE;
                    _worldMatrix[3, 1] = tileY * TILE_SIZE;

                    waterShader.LoadModelMatrix(_worldMatrix);
                    waterShader.LoadHeightMap(_streamingManager.GetTileTexture(tileX, tileY));
                    waterShader.LoadNormalMap(_waterNormalMapTexId);
                    waterShader.LoadTime(_time);

                    Gl.BindVertexArray(vao);
                    Gl.DrawElements(PrimitiveType.Triangles,
                        (int)indexCount, DrawElementsType.UnsignedInt, IntPtr.Zero);
                    Gl.BindVertexArray(0);
                }

            _worldMatrix = Matrix4x4f.Identity;
            Gl.Enable(EnableCap.CullFace);
        }
    }
}