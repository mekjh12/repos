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
using ZetaExt;

namespace Terrain
{
    public class TerrainRenderer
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
        // 단층 파라미터 설정
        // --------------------------------------------------------
        float _faultScale = 0.0001f;           // UV 스케일 (값이 작을수록 넓은 범위 표현)
        float _displacement = 80.0f;           // 단층으로 인한 상하/좌우 변위량 (미터 단위)
        float _zoneWidth = 0.05f;              // 단층 경계면(각력암)의 폭
        float _intensity = 0.1f;               // 단층 흔적의 시각적 강도

        // --------------------------------------------------
        // 원거리 단일 메시 지형
        // --------------------------------------------------
        uint _farTerrainTexId;
        uint _farTerrainNormalTexId;
        FarTerrainMesh _farTerrainMesh;
        FarTerrainShader _farTerrainShader;

        // --------------------------------------------------------
        // GPU 컬링
        // --------------------------------------------------------
        public bool UseGpuCulling { get; set; } = false;
        private TerrainGpuCuller _gpuCuller;

        // --------------------------------------------------
        // 셰이더
        // --------------------------------------------------
        TerrainTessellationShader _shader;
        TerrainNormalLineShader _nshader;
        TerrainShadowMapShader _shadowShader;
        AABBBoxShader _boxShader;
        WaterSurfaceShader _waterShader;

        // --------------------------------------------------
        // 텍스처
        // --------------------------------------------------
        Texture[] _groundTextures;  // 높이에 따른 블렌딩 텍스처
        Texture _detailTexture;     // 세부 디테일 텍스처
        uint _normalTexture;        // 노멀맵 텍스처 ID (GPU에 직접 로드된 경우)
        Texture _rockTexture;       // 바위 텍스처
        Texture _faultTexture;      // 단층 텍스처
        Texture _riverMap;          // 강 텍스처
        Texture _mossRockTexture;   // 이끼 낀 바위 텍스처
        Texture _roadTexture;       // 도로 텍스처
        Texture _waterNormalTexture; // 수면 노멀맵 텍스처

        // --------------------------------------------------
        // 속도 향상을 위한 재사용 변수들
        // --------------------------------------------------
        uint _heightMapTextureId = 0;       // 현재 타일의 높이맵 텍스처 ID (타일의 상태에 따라 고해상도 또는 저해상도일 수 있음)
        uint _normalMapTextureId = 0;       // 현재 타일의 노멀맵 텍스처 ID (타일의 상태에 따라 고해상도 또는 저해상도일 수 있음)
        uint _featureMapTextureId = 0;      // 현재 타일의 피처맵 텍스처 ID (타일의 상태에 따라 고해상도 또는 저해상도일 수 있음)
        uint _waterNormalMapTexId = 0;      // 수면 노멀맵 텍스처 ID (타일의 상태에 따라 고해상도 또는 저해상도일 수 있음)

        /// <summary>
        /// 물 렌더링시 사용되는 클리핑 평면을 설정합니다. (기본값: 클리핑 없음)
        /// </summary>
        private Vertex4f _clipPlane = new Vertex4f(0, 0, 1, 1e10f); // 기본값: 클리핑 없음
        
        public uint WaterNormalMapTexId => _waterNormalMapTexId;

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
        public bool ShowNormals { get; set; } = false;
        public float NormalLength { get; set; } = 0.3f;
        public bool IsDebugMode { get; set; } = false;
        public bool IsChangedTile { get; set; } = false;
        public uint HeightMapTextureId => _heightMapTextureId;
        private static long PackTileKey(int x, int y) => ((long)(uint)x << 32) | (uint)y;

        // --------------------------------------------------------
        // 생성자
        // --------------------------------------------------------

        public TerrainRenderer(TerrainStreamingManager streamingManager)
        {
            _shader = ShaderManager.Instance.GetShader<TerrainTessellationShader>();
            _shadowmap = new ShadowMap(2048, 2048);  // 해상도 상향 권장

            ShaderManager.Instance.AddShader(new AABBBoxShader(StrRes.PROJECT_PATH));
            _boxShader = ShaderManager.Instance.GetShader<AABBBoxShader>();
            _shadowShader = new TerrainShadowMapShader(StrRes.PROJECT_PATH);
            _nshader = new TerrainNormalLineShader(StrRes.PROJECT_PATH);
            _waterShader = new WaterSurfaceShader(StrRes.PROJECT_PATH);

            _streamingManager = streamingManager;

            CreateTerrainMesh(32, 8);
            CreateRiverMesh(32);

            // 매프레임 고해상도와 저해상도 리전을 순회하기 위한 리스트
            const uint HIGH_REGION_COUNT = 3 * 3;
            _travHighTileCoords = new TerrainTileCoord[HIGH_REGION_COUNT];   // 생성시 초기화됨

            // 생성자
            const int LOW_COUNT_DIRECTIONAL = 3;   // 타입 1,2,3,4
            const int LOW_COUNT_OUTER = 28;        // 타입 0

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

            // 초기화
            _farTerrainMesh = new FarTerrainMesh();
            _farTerrainMesh.Initialize();
            _farTerrainShader = new FarTerrainShader(StrRes.PROJECT_PATH);

            // 지형 단층맵 만들기
            _faultTexture = FaultTextureMapGenerator.Generate(512, 512, 45);

        }

        /// <summary>
        /// GPU HiZ 컬러 초기화
        /// Init3d() 에서 HierarchyZBuffer 초기화 이후 호출
        /// </summary>
        public void InitGpuCuller(HierarchyZBuffer hiZBuffer)
        {
            _gpuCuller = new TerrainGpuCuller(
                _streamingManager,
                hiZBuffer,
                _vao, _vao1,
                _ibo, _ibo1,
                _count, _count1);
        }

        #region HiZ 버퍼 렌더링에 필요한 타일 데이터 구조체
        // --------------------------------------------------
        // HiZ 버퍼 렌더링에 필요한 데이터 캐싱
        // --------------------------------------------------
        TerrainDepthRenderData _terrainDepthRenderData;

        /// <summary>
        /// HiZ버퍼 렌더링에 필요한 데이터를 제공합니다. 
        /// 타일이 변경된 경우에만 새로 구축하고 타일이 변경되지 않았으면 이전에 구축된 데이터를 반환합니다.
        /// </remarks>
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
        /// <returns></returns>
        private TerrainDepthRenderData BuildTerrainDepthRenderData()
        {
            // 초기화 (스택 할당)
            TerrainDepthRenderData data = new TerrainDepthRenderData
            {
                VAO = _vao,
                IBO = _ibo,
                Count = _count
            };

            // 중앙 타일과 주변 8개 타일에 대한 텍스처 ID와 AABB 정보를 가져와서 구조체에 기록
            int idx = 0;
            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dy = -1; dy <= 1; dy++)
                {
                    int cx = _streamingManager.CurrentTileX + dx;
                    int cy = _streamingManager.CurrentTileY + dy;

                    uint textureId = _streamingManager.GetTileTexture(cx, cy);
                    AABB3f aabb = _streamingManager.GetTileAABB(cx, cy);

                    // 타일의 월드 변환을 위해서 xy축으로만 평행이동시킨다.
                    BuildTileWorldMatrix(cx, cy);

                    // 인덱서를 통해 구조체 필드에 직접 기록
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
            // 영역 크기 계산
            int tileSize = Constants.TERRAIN_TILE_SIZE;

            // 기본 평면 메시 생성 (//.LoadPlaneNxN(resLow / 2, tileSize / resLow);)
            RawModel3d planeNxN = Loader3d.LoadPlaneNxN(resHigh / 2, tileSize / resHigh);
            _vao = planeNxN.VAO;
            _ibo = planeNxN.IBO;
            _count = planeNxN.IndexCount;

            // 저해상도 적응형 평면 메시 생성 (엣지만 고해상도)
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

            // 저해상도 적응형 평면 메시 생성 (엣지만 고해상도)
            RawModel3d adaptivePlane = Loader3d.LoadAdaptivePlane(
                innerN: resLow / 2,              // 내부는 저해상도 (예: 32/4 = 8)
                edgeN: resHigh / 2,              // 엣지는 고해상도 (예: 128/4 = 32)
                unitSize: tileSize / resLow,    // 고해상도와 동일한 unitSize 사용
                edgeFlags: edgeFlags // 모든 엣지 세분화
            );

            _vao1[index] = adaptivePlane.VAO;
            _ibo1[index] = adaptivePlane.IBO;
            _count1[index] = adaptivePlane.IndexCount;
        }
        #endregion

        #region 텍스처 로드 영역
        public void SetMossRockTexture(string fileName)
        {
            _mossRockTexture = new Texture(fileName);
        }

        public void SetRiverMapTexture(string fileName)
        {
            _riverMap = new Texture(fileName);
        }

        public void SetWaterNormalMapTexture(string fileName)
        {
            _waterNormalTexture = new Texture(fileName);
            _waterNormalMapTexId = _waterNormalTexture.TextureID;
        }

        public void SetRockTexture(string fileName)
        {
            _rockTexture = new Texture(fileName);
        }

        public void SetRoadTexture(string fileName)
        {
            _roadTexture = new Texture(fileName);
        }

        public void SetTerrainLevelTextures(string path, string[] fileNames)
        {
            _groundTextures = new Texture[fileNames.Length];
            for (int i = 0; i < fileNames.Length; i++)
            {
                _groundTextures[i] = new Texture(path + fileNames[i]);
            }
        }


        public void SetFarTerrainTexture(uint farTexId, uint farNormalTexId)
        {
            // 먼 지형 텍스처 아이디를 업데이트한다.
            if (farTexId != 0)
                _farTerrainTexId = farTexId;
            if (farNormalTexId != 0)
                _farTerrainNormalTexId = farNormalTexId;
        }


        public void SetDetailTexture(string fileName)
        {
            _detailTexture = new Texture(fileName);
        }

        public void LoadTerrainNormalMap(uint textureId)
        {
            _normalTexture = textureId;
        }

        #endregion

        #region 업데이트 영역
        public void Update(float duration, Camera camera, Matrix4x4f vp, Matrix4x4f view,
                   Polyhedron viewFrustum, HierarchyZBuffer hiZBuffer, bool isFridged = false)
        {
            // 시간 누적
            _time += duration;

            // 현재 리전 좌표를 저장하여 다음 프레임과 비교할 수 있도록 한다.
            _currentRegionX = (int)(camera.Position.x / TERRAIN_REGION_WIDTH) + 4;
            _currentRegionY = (int)(camera.Position.y / TERRAIN_REGION_WIDTH) + 4;

            // 현재 타일 좌표
            int currentTileX = _streamingManager.CurrentTileX;
            int currentTileY = _streamingManager.CurrentTileY;
            
            // 타일이 바뀐 경우에 IsChangedTile 플래그를 설정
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

            // GPU컬링이고 타일이 변경되면 GPU컬링 업데이트
            if (IsChangedTile && _gpuCuller != null)
                _gpuCuller.UpdateAABBs();

            // 얼음 모드가 아닌 경우에만
            if (!isFridged)
            {
                UpdateTileTravCoords();

                if (UseGpuCulling && _gpuCuller != null)
                {
                    _gpuCuller.Cull(vp, view);       // Compute + MemoryBarrier
                    _gpuCuller.ReadVisibilityResult(); // 49비트 읽기
                    ApplyCullingGpu(vp, view);         // 비트마스크로 렌더 리스트 구성
                }
                else
                {
                    ApplyCulling(vp, view, viewFrustum, hiZBuffer);
                }
            }

            // 원거리 단일 메시 지형 업데이트
            _farTerrainMesh.Update(camera, viewFrustum);
        }

        private void ApplyCullingGpu(Matrix4x4f vp, Matrix4x4f view)
        {
            _renderTileDict.Clear();
            _renderHighTileCount = 0;
            for (int i = 0; i < 5; i++) _renderLowTileCounts[i] = 0;

            int tileIdx = 0;
            int tileRadius = _streamingManager.LowTileRadius;
            int originX = _streamingManager.CurrentTileX;
            int originY = _streamingManager.CurrentTileY;

            for (int dx = -tileRadius; dx <= tileRadius; dx++)
            {
                for (int dy = -tileRadius; dy <= tileRadius; dy++)
                {
                    bool visible = _gpuCuller.IsTileVisible(tileIdx++);
                    if (!visible) continue;

                    int cx = originX + dx;
                    int cy = originY + dy;
                    int absX = Math.Abs(dx);
                    int absY = Math.Abs(dy);

                    if (absX <= 1 && absY <= 1)
                    {
                        // 고해상도
                        _renderHighCoords[_renderHighTileCount++] =
                            new TerrainTileCoord { x = cx, y = cy, dx = dx, dy = dy };
                    }
                    else
                    {
                        // 저해상도 타입별
                        int typeIdx = GetLowTileType(dx, dy, absX, absY);
                        ref TerrainTileCoord r =
                            ref _renderLowCoords[typeIdx][_renderLowTileCounts[typeIdx]++];
                        r.x = cx; r.y = cy; r.dx = dx; r.dy = dy;
                    }

                    _renderTileDict[PackTileKey(cx, cy)] = true;
                }
            }
        }

        /// <summary>
        /// 타일의 AABB가 뷰 프러스텀 안에 있는지 검사한다.
        /// AABB가 아직 로드되지 않은 타일은 일단 보이는 것으로 처리한다.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private bool IsTileVisible(int cx, int cy, Plane[] frustumPlanes)
        {
            if (frustumPlanes == null) return true;

            AABB3f? aabb = _streamingManager.GetTileAABB(cx, cy);
            if (aabb == null) return true;  // 미로드 타일은 컬링하지 않음

            return ((AABB3f)aabb).Visible(frustumPlanes);
        }

        /// <summary>
        /// 후보 리스트에서 프러스텀/HiZ 컬링을 적용하여 렌더링 리스트를 갱신한다.
        /// </summary>
        private void ApplyCulling(Matrix4x4f vp, Matrix4x4f view, Polyhedron viewFrustum, HierarchyZBuffer hiZBuffer,
            bool isFridged = false)
        {
            Plane[] frustumPlanes = viewFrustum?.Planes;

            // 렌더링할 타일 좌표 딕셔너리를 초기화
            _renderTileDict.Clear();

            // 1. 고해상도: 뷰프러스텀 컬링만 적용 (항상 최대 9개)
            _renderHighTileCount = 0;
            for (int i = 0; i < _travHighTileCount; i++)
            {
                ref TerrainTileCoord coord = ref _travHighTileCoords[i];
                AABB3f? aabb = _streamingManager.GetTileAABB(coord.x, coord.y);

                // 프러스텀 컬링
                if (!IsTileVisible(coord.x, coord.y, frustumPlanes)) continue;

                _renderHighCoords[_renderHighTileCount] = coord;
                _renderHighTileCount++;

                // 렌더링할 타일 좌표 딕셔너리에 추가
                _renderTileDict[PackTileKey(coord.x, coord.y)] = true;
            } 

            // 2. 저해상도: 컬링 적용
            int frustumCulled = 0;
            int hizCulled = 0;

            // 렌더링 리스트 초기화
            for (int typeIdx = 0; typeIdx < 5; typeIdx++)
                _renderLowTileCounts[typeIdx] = 0;

            // 저해상도 타일의 타입별(외곽에 따라 다름)로 사전 순회 정보를 검사하여 컬링 적용 후 렌더링 리스트에 추가
            for (int typeIdx = 0; typeIdx < 5; typeIdx++)
            {
                // 사전 순회 정보를 가져와서 컬링 적용
                int count = _travLowTileCounts[typeIdx];

                // 각 타입별로 순회할 타일을 컬링하여 렌더링 리스트에 추가
                for (int i = 0; i < count; i++)
                {
                    ref TerrainTileCoord coord = ref _travLowTileCoords[typeIdx][i];
                    AABB3f? aabb = _streamingManager.GetTileAABB(coord.x, coord.y);

                    // 보이는 영역은 노랑(디버깅)
                    _streamingManager.SetTileAABBColor(coord.x, coord.y, new Vertex4f(1, 1, 0, 1));

                    // 프러스텀 컬링
                    if (!IsTileVisible(coord.x, coord.y, frustumPlanes))
                    {
                        // 뷰 컬링은 녹색으로 표시
                        _streamingManager.SetTileAABBColor(coord.x, coord.y, new Vertex4f(0, 1, 0, 1));
                        frustumCulled++;
                        continue;
                    }

                    // HiZ 컬링
                    if (hiZBuffer != null)
                    {
                        if (aabb != null && !hiZBuffer.TestVisibility(vp, view, (AABB3f)aabb))
                        {
                            // HiZ컬링은 빨강색
                            _streamingManager.SetTileAABBColor(coord.x, coord.y, new Vertex4f(1, 0, 0, 1));
                            hizCulled++;
                            continue;
                        }
                    }

                    // 모든 컬링을 통과한 타일을 렌더링 리스트에 추가
                    ref TerrainTileCoord r = ref _renderLowCoords[typeIdx][_renderLowTileCounts[typeIdx]++];
                    r = coord;

                    // 렌더링할 타일 좌표 딕셔너리에 추가
                    _renderTileDict[PackTileKey(coord.x, coord.y)] = true;
                }
            }

            // 순회하여 추출한 렌더링 타일 리스트의 개수를 계산하여 디버깅 로그로 출력
            int totalLow = 0;
            for (int i = 0; i < 5; i++) totalLow += _travLowTileCounts[i];
            int totalLowRendered = totalLow - frustumCulled - hizCulled;
            int totalRendered = _renderHighTileCount + totalLowRendered;

            if (totalRendered != _lastRenderedTileCount)
            {
                _lastRenderedTileCount = totalRendered;
                Console.WriteLine(
                    $"[Terrain] (대상)--(프러스텀컬링후)--(HiZ컬링후) (9,40)>" +
                    $"({_renderHighTileCount},{(totalLow - frustumCulled)})>" +
                    $"({_renderHighTileCount},{totalLow - frustumCulled - hizCulled})");
            }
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

        /// <summary>
        /// 저해상도 타일의 VAO 타입 인덱스를 반환한다.
        /// 타입 1(+X 인접), 2(+Y 인접), 3(-X 인접), 4(-Y 인접), 0(외곽)
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static int GetLowTileType(int dx, int dy, int absX, int absY)
        {
            if (absX == 2 && absY <= 1) return dx > 0 ? 1 : 3;
            if (absY == 2 && absX <= 1) return dy > 0 ? 2 : 4;
            return 0;  // 외곽 전체 (absX>=3 or absY>=3 or 모서리 ±2,±2)
        }

        #endregion

        /// <summary>
        /// 렌더링할 타일의 월드 위치를 월드 행렬에 설정한다. (타일 중심이 원점이 되도록)
        /// </summary>
        public void BuildTileWorldMatrix(int coordX, int coordY)
        {
            // 타일 중심이 원점이 되도록 오프셋 적용
            const float WORLD_POSITION_OFFSET = Constants.TERRAIN_TILE_SIZE / 2.0f;
            const int TILE_SIZE = Constants.TERRAIN_TILE_SIZE;

            _worldMatrix[3, 0] = coordX * TILE_SIZE + WORLD_POSITION_OFFSET;
            _worldMatrix[3, 1] = coordY * TILE_SIZE + WORLD_POSITION_OFFSET;
        }

        #region 렌더링 영역
        public void Render(Camera camera, CameraUBO cameraUBO,  Matrix4x4f vp, Matrix4x4f view, bool isRenderFarTerrain = true)
        {
            // 카메라 원래값 저장
            float prevNearDistance = camera.NEAR;
            float prevFarDistance = camera.FAR;

            // ── 패스 1: 실제 타일 렌더링 + 스텐실 쓰기 ──
            Gl.Enable(EnableCap.StencilTest);
            Gl.StencilMask(0xFF);           // 쓰기 허용
            Gl.StencilFunc(StencilFunction.Always, 1, 0xFF);  // 항상 통과
            Gl.StencilOp(
                StencilOp.Keep,     // 스텐실 실패 시 유지
                StencilOp.Keep,     // 깊이 실패 시 유지
                StencilOp.Replace   // 둘 다 통과 시 1로 교체
            );

            using (PerfTimer.Measure("RenderTerrain"))
            {
                RenderTerrain(camera, vp, view);  // GPU/CPU 컬링 모두 동일하게 호출
            }

            // ── 패스 2: 원거리 메시 렌더링 + 스텐실 읽기 ──
            if (!isRenderFarTerrain) return;

            Gl.StencilFunc(StencilFunction.Equal, 0, 0xFF);  // 스텐실 0인 곳만
            Gl.StencilMask(0x00);           // 쓰기 금지
            Gl.StencilOp(StencilOp.Keep, StencilOp.Keep, StencilOp.Keep);

            // 2. 원거리 메시 렌더링

            // HiZ 빌드
            using (PerfTimer.Measure("FarTerrain Render"))
            {
                float result = GpuTimerManager.GetMilliseconds("FarTerrainShader");
                if (result >= 0)
                {
                    _lastHizTime = result;
                    //Console.WriteLine($"FarTerrainShader Render {_lastHizTime:F3}ms");
                }
                GpuTimerManager.Begin("FarTerrainShader");

                // 원거리 메시 렌더링을 위해 카메라의 원근 범위를 확장한다.
                camera.NEAR = 50;    // 5km 이상도 렌더링 (실제 지형은 10km 정도지만 여유 있게 설정)
                camera.FAR = 100_000;   // 50km 이상도 렌더링 (실제 지형은 10km 정도지만 여유 있게 설정)

                // Update() 대신 행렬만 직접 계산(왜냐하면 카메라의 원근 범위만 일시적으로 변경하면 되기 때문)
                Matrix4x4f farProj = Matrix4x4F.CreateProjectionMatrix(
                    camera.FOV, camera.AspectRatio, camera.NEAR, camera.FAR);
                Matrix4x4f farView = camera.ViewMatrix;  // View는 그대로
                cameraUBO.UpdateViewProjMatrices(farView, farProj, camera.Position);
                _farTerrainShader.Bind();
                {
                    _farTerrainShader.LoadDetailMap(_detailTexture == null ? 0 : _detailTexture.TextureID);
                    _farTerrainShader.LoadHeightMap(_farTerrainTexId);
                    _farTerrainShader.LoadRockTexture(_rockTexture.TextureID);
                    _farTerrainShader.LoadNormalMap(_farTerrainNormalTexId);
                    _farTerrainShader.LoadTerrainHeights(0, 1700);
                    _farTerrainShader.LoadModel(Matrix4x4f.Identity);
                    _farTerrainShader.LoadCameraPivot(camera.PivotPosition);
                    _farTerrainShader.LoadTerrainTextures(
                        _groundTextures[0].TextureID,
                        _groundTextures[1].TextureID,
                        _groundTextures[2].TextureID,
                        _groundTextures[3].TextureID,
                        _groundTextures[4].TextureID);
                    _farTerrainShader.LoadHeightThresholds(100, 300, 500, 800, 1200);
                    _farTerrainShader.LoadColorTexCoordScaling(800.0f);

                    _farTerrainShader.LoadCameraRegionOffset(_currentRegionX, _currentRegionY);
                    foreach (var region in _farTerrainMesh.VisibleRegions)
                    {
                        int rx = region.X;
                        int ry = region.Y;
                        _farTerrainShader.LoadRegionOffset(rx, ry);
                        int lod = Math.Max(Math.Abs(_currentRegionX - rx), Math.Abs(_currentRegionY - ry)) - 1;
                        lod = lod.Clamp(0, 2);
                        _farTerrainMesh.Render(lod);
                    }
                }
                _farTerrainShader.Unbind();
            }

            // ── 정리 ──
            Gl.StencilMask(0xFF);
            Gl.Disable(EnableCap.StencilTest);

            // 카메라 원래값 복원
            camera.NEAR = prevNearDistance;
            camera.FAR = prevFarDistance;
            camera.UpdateCameraVectors();
            cameraUBO.UpdateViewProjMatrices(camera.ViewMatrix, camera.ProjectiveMatrix, camera.Position);

            GpuTimerManager.End("FarTerrainShader");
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

                    // 현재 타일이 렌더링할 타일인지 검사한다.
                    _renderTileDict.TryGetValue(PackTileKey(tileX, tileY), out bool isRenderTile);
                    if (!isRenderTile) continue;

                    // VAO + indexCount만 받음 (IBO는 VAO 안에 이미 묶여 있음)
                    if (!_streamingManager.TryGetWaterMesh(tileX, tileY, out uint vao, out uint indexCount))
                        continue;

                    uint featureTexId = _streamingManager.GetTileFeatureTexture(tileX, tileY);
                    uint heightTexId = _streamingManager.GetTileTexture(tileX, tileY);

                    // 월드 매트릭스
                    //   [0,0] [1,1] : xy 스케일 (0~1 → 타일 월드 크기)
                    //   [2,2]       : 1.0 유지 (z는 이미 실제 높이)
                    //   [3,0] [3,1] : 타일 월드 오프셋
                    _worldMatrix = Matrix4x4f.Identity;
                    _worldMatrix[0, 0] = TILE_SIZE;
                    _worldMatrix[1, 1] = TILE_SIZE;
                    _worldMatrix[2, 2] = 1.0f;
                    _worldMatrix[3, 0] = tileX * TILE_SIZE;
                    _worldMatrix[3, 1] = tileY * TILE_SIZE;

                    _waterShader.LoadModelMatrix(_worldMatrix);
                    _waterShader.LoadFeatureMap(featureTexId);
                    _waterShader.LoadHeightTextureMap(heightTexId);

                    // VAO 바인딩 → 드로우 → 언바인드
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

        public void RenderTerrain(Camera camera, Matrix4x4f vp, Matrix4x4f view, bool isClipPlane = false)
        {
            // ── 셰이더 바인드 & 공통 유니폼 (1회) ──
            _shader.Bind();
            _shader.LoadTime(_time);
            _shader.LoadClipPlane(isClipPlane ? _clipPlane : new Vertex4f(0, 0, 1, 1e10f));

            _shader.LoadDetailMap(_detailTexture == null ? 0 : _detailTexture.TextureID);
            _shader.LoadTerrainTextures(
                _groundTextures[0].TextureID, _groundTextures[1].TextureID,
                _groundTextures[2].TextureID, _groundTextures[3].TextureID,
                _groundTextures[4].TextureID);
            _shader.LoadMossRockTexture(_mossRockTexture.TextureID);
            _shader.LoadRoadTexture(_roadTexture.TextureID);
            _shader.LoadRockTexture(_rockTexture.TextureID);
            _shader.LoadFaultMap(_faultTexture.TextureID);
            _shader.LoadFaultParameters(_faultScale, _displacement, _zoneWidth, _intensity);
            _shader.LoadIsDetailMap(true);
            _shader.LoadColorTexCoordScaling(Constants.TERRAIN_VERTICAL_SCALE);
            _shader.LoadBlendFactor(0.0f);
            _shader.LoadNormalMatrix(Matrix3x3f.Identity);
            _shader.LoadHeightThresholds(100, 300, 500, 800, 1200);

            Gl.PatchParameter(PatchParameterName.PatchVertices, 4);

            // ───────────────────────────────────────────
            // ── 패스 1: 고해상도 타일 (3×3 = 9개 고정) ──
            // ───────────────────────────────────────────
            Gl.BindVertexArray(_vao);
            Gl.EnableVertexAttribArray(0);
            Gl.EnableVertexAttribArray(1);
            Gl.EnableVertexAttribArray(2);
            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, _ibo);

            // 고해상도 타일은 최대 9개이므로 컬링된 고해상도 리스트에서 렌더링한다.
            for (int i = 0; i < _renderHighTileCount; i++)
            {
                ref TerrainTileCoord coord = ref _renderHighCoords[i];
                AABB3f aabb = _streamingManager.GetTileAABB(coord.x, coord.y);
                _shader.LoadTileAABBInfo(aabb.Min.z, aabb.Max.z);
                DrawTerrainTile(isHighRes: true, coord.x, coord.y, _count);
            }

            // ──────────────────────────────────────────────
            // ── 패스 2: 저해상도 타일 (타입별로 최대 개수) ──
            // ──────────────────────────────────────────────
            int lowTileCount = 0;
            for (int typeIdx = 0; typeIdx < 5; typeIdx++)
            {
                // 저해상도 타일은 타입별로 컬링된 리스트에서 렌더링한다.
                int tileCount = _renderLowTileCounts[typeIdx];
                lowTileCount += tileCount;
                if (tileCount == 0) continue;

                Gl.BindVertexArray(_vao1[typeIdx]);
                Gl.EnableVertexAttribArray(0);
                Gl.EnableVertexAttribArray(1);
                Gl.EnableVertexAttribArray(2);
                Gl.BindBuffer(BufferTarget.ElementArrayBuffer, _ibo1[typeIdx]);

                int count = _count1[typeIdx];
                for (int i = 0; i < tileCount; i++)
                {
                    ref TerrainTileCoord coord = ref _renderLowCoords[typeIdx][i];
                    AABB3f aabb = _streamingManager.GetTileAABB(coord.x, coord.y);
                    _shader.LoadTileAABBInfo(aabb.Min.z, aabb.Max.z);
                    DrawTerrainTile(isHighRes: false, coord.x, coord.y, _count);
                }
            }

            // ── 정리 ──
            Gl.DisableVertexAttribArray(2);
            Gl.DisableVertexAttribArray(1);
            Gl.DisableVertexAttribArray(0);
            Gl.BindVertexArray(0);
            _shader.Unbind();

            // 다음 프레임을 위한 세이더 복원
            _clipPlane = new Vertex4f(0, 0, 1, 1e10f);

            // 디버깅을 위한 저해상도 리전 AABB 렌더링
            if (IsDebugMode) RenderLowRegionAABB(camera);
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

                    // 월드 매트릭스
                    _worldMatrix = Matrix4x4f.Identity;
                    _worldMatrix[0, 0] = TILE_SIZE;
                    _worldMatrix[1, 1] = TILE_SIZE;
                    _worldMatrix[3, 0] = tileX * TILE_SIZE;
                    _worldMatrix[3, 1] = tileY * TILE_SIZE;

                    // waterShader.LoadFeatureMap() 호출 제거 — 지형 셰이더가 이미 Unit 2에 바인딩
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

        private void DrawTerrainTile(bool isHighRes, int cx, int cy, int count)
        {
            // 높이맵과 노멀맵 텍스처 ID를 스트리밍 매니저에서 가져온다.
            _heightMapTextureId = _streamingManager.GetTileTexture(cx, cy);
            _normalMapTextureId = _streamingManager.GetTileNormalTexture(cx, cy, out bool isNormalHighRes);
            _featureMapTextureId = _streamingManager.GetTileFeatureTexture(cx, cy);

            // 타일의 리전 좌표와 높이맵 텍스처 ID를 셰이더에 전달한다. (월드 행렬도 함께 계산하여 저장)
            BuildTileWorldMatrix(cx, cy);
            _shader.LoadModelMatrix(_worldMatrix);

            // 텍스쳐 유닛 설정
            _shader.LoadUseHighRes(isHighRes);
            _shader.LoadHeightMapTexture(_heightMapTextureId);
            _shader.LoadNormalMap(_normalMapTextureId);
            _shader.LoadFeatureMap(_featureMapTextureId);

            _shader.LoadAdjacentHeightMaps(_streamingManager.GetAdjTileTextures(cx, cy));
            _shader.LoadRiverRoadMap(_riverMap.TextureID);// _streamingManager.GetRiverRoadTexture(cx, cy));

            // 타일 렌더링
            Gl.DrawElements(PrimitiveType.Patches, count, DrawElementsType.UnsignedInt, IntPtr.Zero);
        }

        #endregion

        #region 디버그용 렌더링

        private void RenderLowRegionAABB(Camera camera)
        {
            // [디버그] 렌더링된 타일의 AABB를 그린다. (컬링 결과 검증용)
            int[] prevPolygonMode = new int[2];
            Gl.GetInteger(GetPName.PolygonMode, 0, out prevPolygonMode[0]);
            Gl.GetInteger(GetPName.PolygonMode, 1, out prevPolygonMode[1]);

            //Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);
            _boxShader.Bind();
            for (int i = 0; i < _travLowTileCoords.Count; i++)
            {
                TerrainTileCoord[] coords = _travLowTileCoords[i];
                foreach (TerrainTileCoord coord in coords)
                {
                    AABB3f aabb = _streamingManager.GetTileAABB(coord.x, coord.y);
                    _boxShader.RenderAABB((AABB3f)aabb, camera, aabb.Color);
                }
            }
            _boxShader.Unbind();

            // 이전 폴리곤 모드 복원
            Gl.PolygonMode(MaterialFace.FrontAndBack, (PolygonMode)prevPolygonMode[1]);
        }


        private void RenderTerrainNormals()
        {
            Gl.DepthMask(false);
            Gl.Disable(EnableCap.CullFace);

            _nshader.Bind();
            _nshader.LoadHeightScale(Constants.TERRAIN_VERTICAL_SCALE);
            _nshader.LoadNormalLength(NormalLength);

            Gl.BindVertexArray(_vao);
            Gl.EnableVertexAttribArray(0);
            Gl.EnableVertexAttribArray(1);
            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, _ibo);
            Gl.PatchParameter(PatchParameterName.PatchVertices, 4);

            // 중앙 타일만
            int cx = _streamingManager.CurrentTileX;
            int cy = _streamingManager.CurrentTileY;
            DrawNormalTile(cx, cy);

            Gl.DisableVertexAttribArray(1);
            Gl.DisableVertexAttribArray(0);
            Gl.BindVertexArray(0);

            _nshader.Unbind();
            Gl.Enable(EnableCap.CullFace);
            Gl.DepthMask(true);
        }


        /// <summary>
        /// 태양 관점에서 Shadow Map을 렌더링합니다.
        /// </summary>
        /// <param name="sunDirection">태양에서 지표로 향하는 벡터</param>
        /// <param name="heightScale"></param>
        public void RenderShadowMap(Vertex3f sunDirection, float heightScale = 200.0f, bool isClearBuffer = false)
        {
            // 그림자맵을 렌더링한다.
            Vertex3f terrainCenter = new Vertex3f(0, 0, 0);
            float terrainSize = 1024.0f;
            _shadowmap.Update(sunDirection, terrainCenter, terrainSize);

            // Shadow Map FBO 바인딩
            _shadowmap.Bind();

            // 지우기 옵션
            if (isClearBuffer) _shadowmap.Clear();

            // 앞면만 렌더링 (뒷면 컬링)
            Gl.Enable(EnableCap.CullFace);
            Gl.CullFace(CullFaceMode.Back);

            _shadowShader.Bind();
            _shadowShader.LoadLightProjMatrix(_shadowmap.LightProjMatrix);
            _shadowShader.LoadLightViewMatrix(_shadowmap.LightViewMatrix);
            _shadowShader.LoadModelMatrix(_worldMatrix);
            _shadowShader.LoadHeightScale(heightScale);

            Gl.BindVertexArray(_vao);
            Gl.EnableVertexAttribArray(0);
            Gl.EnableVertexAttribArray(1);

            _shadowShader.LoadHeightMap(_heightMapTextureId);

            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, _ibo);
            Gl.PatchParameter(PatchParameterName.PatchVertices, 4);
            Gl.DrawElements(PrimitiveType.Patches, _count, DrawElementsType.UnsignedInt, IntPtr.Zero);

            Gl.DisableVertexAttribArray(1);
            Gl.DisableVertexAttribArray(0);
            Gl.BindVertexArray(0);

            _shadowShader.Unbind();

            // 앞면만 렌더링으로 복원 (뒷면 컬링)
            Gl.CullFace(CullFaceMode.Back);

            _shadowmap.Unbind();
        }

        private void DrawNormalTile(int cx, int cy)
        {
            BuildTileWorldMatrix(cx, cy);
            _heightMapTextureId = _streamingManager.GetTileTexture(cx, cy);

            _nshader.LoadHeightMap(_heightMapTextureId);
            _nshader.LoadAdjacentHeightMaps(_streamingManager.GetAdjTileTextures(cx, cy));
            _nshader.LoadModelMatrix(_worldMatrix);

            Gl.DrawElements(PrimitiveType.Patches, _count, DrawElementsType.UnsignedInt, IntPtr.Zero);
        }


        /// <summary>
        /// 지형의 법선 벡터를 RGB 라인으로 시각화하여 렌더링합니다.
        /// Vertex 0: 빨강, Vertex 1: 녹색, Vertex 2: 파랑
        /// </summary>
        public void RenderTerrainNormals(
            Entity terrainEntity,
            TerrainNormalLineShader normalShader,
            float normalLength = 5.0f,
            float heightScale = 200.0f)  // ⭐ 기본값 수정
        {
            if (terrainEntity is null) return;
            if (terrainEntity.Model == null) return;

            // 라인이 지형 위에 보이도록
            Gl.Disable(EnableCap.CullFace);

            normalShader.Bind();  // ⭐ Bind → Start

            // 전역 유니폼 설정 (한 번만)
            normalShader.LoadHeightScale(heightScale);
            normalShader.LoadNormalLength(normalLength);
            //normalShader.LoadModelMatrix(terrainEntity.ModelMatrix);  // ⭐ terrainEntity 사용

            foreach (RawModel3d rawModel in terrainEntity.Model)
            {
                Gl.BindVertexArray(rawModel.VAO);
                Gl.EnableVertexAttribArray(0); // position
                Gl.EnableVertexAttribArray(1); // texCoord

                TexturedModel modelTextured = rawModel as TexturedModel;

                // 높이맵만 바인딩
                normalShader.SetInt("gHeightMap", 0);
                Gl.ActiveTexture(TextureUnit.Texture0);
                Gl.BindTexture(TextureTarget.Texture2d, modelTextured.Texture.TextureID);
                Gl.TexParameteri(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, Gl.LINEAR);
                Gl.TexParameteri(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, Gl.LINEAR);
                Gl.TexParameteri(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, Gl.CLAMP_TO_EDGE);
                Gl.TexParameteri(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, Gl.CLAMP_TO_EDGE);

                // 지형 렌더링 (Patches)
                Gl.BindBuffer(BufferTarget.ElementArrayBuffer, rawModel.IBO);
                Gl.PatchParameter(PatchParameterName.PatchVertices, 4);
                Gl.DrawElements(PrimitiveType.Patches, rawModel.VertexCount, DrawElementsType.UnsignedInt, IntPtr.Zero);

                Gl.DisableVertexAttribArray(1);
                Gl.DisableVertexAttribArray(0);
                Gl.BindVertexArray(0);
            }

            normalShader.Unbind();

            Gl.Enable(EnableCap.CullFace);
        }

        #endregion

    }


}