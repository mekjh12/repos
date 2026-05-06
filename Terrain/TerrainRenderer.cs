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
    /// <summary>
    /// 
    /// </summary>
    public class TerrainRenderer
    {
        const float WORLD_POSITION_OFFSET = (Constants.TERRAIN_TILE_SIZE - 1) / 2;
        const int regionSize = (Constants.TERRAIN_TILE_SIZE - 1);
        private const float TERRAIN_REGION_WIDTH = 9124.0f;
        TerrainTessellationShader _shader;
        TerrainNormalLineShader _nshader;
        TerrainShadowMapShader _shadowShader;

        AABBBoxShader _boxShader;
        Vertex4f _color = new Vertex4f(1, 0, 1, 1);

        // 강 메시 (AABB 쿼드 패치)
        uint _riverVao = 0;
        uint _riverIbo = 0;
        int _riverCount = 0;

        uint _heightMapTextureId = 0;
        uint _farTerrainNormalTexId;

        Texture[] _groundTextures;
        Texture _detailTexture;
        uint _normalTexture;
        Texture _rockTexture;
        Texture _faultTexture;
        Texture _riverMap;
        Texture _mossRockTexture;

        float _time = 0.0f;

        // 단층 파라미터 설정
        float _faultScale = 0.0001f;           // UV 스케일 (값이 작을수록 넓은 범위 표현)
        float _displacement = 80.0f;           // 단층으로 인한 상하/좌우 변위량 (미터 단위)
        float _zoneWidth = 0.05f;              // 단층 경계면(각력암)의 폭
        float _intensity = 0.1f;               // 단층 흔적의 시각적 강도

        private float _lastHizTime = -1f;

        // 고해상도 지형 렌더링 변수들
        uint _vao = 0;
        uint _ibo = 0;
        int _count = 0;

        // 저해상도 지형 변수(6개)
        uint[] _vao1 = new uint[6];
        uint[] _ibo1 = new uint[6];
        int[] _count1 = new int[6];

        Matrix4x4f _worldMatrix;

        TerrainStreamingManager _streamingManager;

        ShadowMap _shadowmap;

        TerrainDepthRenderData _terrainDepthRenderData;

        int _currentRegionX = int.MinValue;
        int _currentRegionY = int.MinValue;

        /// <summary>
        /// 현재 렌더링에 필요한 지형 깊이 데이터(TerrainDepthRenderData)를 가져옵니다.
        /// <para>
        /// [최적화] 리전 변경(<see cref="IsChangedRegion"/>)이 감지된 경우에만 데이터를 재계산(Build)하고,
        /// 그 외의 프레임에서는 캐싱된 데이터를 즉시 반환하여 불필요한 연산을 방지합니다.
        /// </para>
        /// </summary>
        /// <remarks>
        /// 반환되는 구조체는 내부적으로 배열을 포함하지 않는 값 타입이므로, 
        /// 반환 과정에서 Managed Heap 할당이 발생하지 않습니다.
        /// </remarks>
        public TerrainDepthRenderData TerrainDepthRenderData
        {
            get
            {
                if (IsChangedTile)
                {
                    _terrainDepthRenderData = BuildDepthRenderData();
                    return _terrainDepthRenderData;
                }
                else
                {
                    return _terrainDepthRenderData;
                }
            }
        }

        // --------------------------------------------------
        // 매프레임 지형을 순회할 때 사용하는 좌표 리스트들
        // --------------------------------------------------
        private int _lastTileX = int.MinValue;
        private int _lastTileY = int.MinValue;
        private int _lastRenderedCount;

        // 리전 기준 전체 후보 리스트 (컬링 전)
        private TerrainHighCoord[] _travTerrainHighCoords;      // 항상 9개 고정
        private List<TerrainLowCoord[]> _travTerrainLowCoords;  // 타입별 최대 개수
        private int _travHighCount = 0;
        private int[] _travLowCounts = new int[5];

        // 컬링(뷰프러스텀+HiZ) 후 실제 렌더링 리스트
        private TerrainHighCoord[] _renderHighCoords;
        private List<TerrainLowCoord[]> _renderLowCoords;
        private int _renderHighCount = 0;
        private int[] _renderLowCounts = new int[5];

        // 원거리 단일 메시 지형
        FarTerrainMesh _farTerrainMesh;
        uint _farTerrainTexId;
        FarTerrainShader _farTerrainShader;
        FarTerrainNormalShader _farTerrainNormalShader;


        // --------------------------------------------------------
        // 속성
        // --------------------------------------------------------
        public bool ShowNormals { get; set; } = false;
        public float NormalLength { get; set; } = 0.3f;
        public bool IsDebugMode { get; set; } = false;
        public bool IsChangedTile { get; set; } = false;
        public TerrainTessellationShader Shader => _shader;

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
            _farTerrainNormalShader = new FarTerrainNormalShader(StrRes.PROJECT_PATH);

            _streamingManager = streamingManager;

            CreateTerrainMesh(32, 8);
            CreateRiverMesh(32);

            // 매프레임 고해상도와 저해상도 리전을 순회하기 위한 리스트
            const uint HIGH_REGION_COUNT = 3 * 3;
            _travTerrainHighCoords = new TerrainHighCoord[HIGH_REGION_COUNT];   // 생성시 초기화됨

            // 생성자
            const int LOW_COUNT_DIRECTIONAL = 3;   // 타입 1,2,3,4
            const int LOW_COUNT_OUTER = 28;        // 타입 0

            // 후보 리스트 (컬링 전)
            _travTerrainLowCoords = new List<TerrainLowCoord[]>(5);
            _travTerrainLowCoords.Add(new TerrainLowCoord[LOW_COUNT_OUTER]);
            _travTerrainLowCoords.Add(new TerrainLowCoord[LOW_COUNT_DIRECTIONAL]);
            _travTerrainLowCoords.Add(new TerrainLowCoord[LOW_COUNT_DIRECTIONAL]);
            _travTerrainLowCoords.Add(new TerrainLowCoord[LOW_COUNT_DIRECTIONAL]);
            _travTerrainLowCoords.Add(new TerrainLowCoord[LOW_COUNT_DIRECTIONAL]);

            // 렌더링 리스트 (컬링 후)
            _renderHighCoords = new TerrainHighCoord[HIGH_REGION_COUNT];
            _renderLowCoords = new List<TerrainLowCoord[]>(5);
            _renderLowCoords.Add(new TerrainLowCoord[LOW_COUNT_OUTER]);
            _renderLowCoords.Add(new TerrainLowCoord[LOW_COUNT_DIRECTIONAL]);
            _renderLowCoords.Add(new TerrainLowCoord[LOW_COUNT_DIRECTIONAL]);
            _renderLowCoords.Add(new TerrainLowCoord[LOW_COUNT_DIRECTIONAL]);
            _renderLowCoords.Add(new TerrainLowCoord[LOW_COUNT_DIRECTIONAL]);

            // 초기화
            _farTerrainMesh = new FarTerrainMesh();
            _farTerrainMesh.Initialize();
            _farTerrainShader = new FarTerrainShader(StrRes.PROJECT_PATH);
        }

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
            int tileSize = (Constants.TERRAIN_TILE_SIZE - 1);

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
            int tileSize = Constants.TERRAIN_TILE_SIZE - 1;

            bool[] edgeFlags = new bool[4];

            if (index == 0) edgeFlags = new bool[] { false, false, false, false };
            if (index == 1) edgeFlags = new bool[] { false, false, true, false };
            if (index == 2) edgeFlags = new bool[] { false, false, false, true };
            if (index == 3) edgeFlags = new bool[] { true, false, false, false };
            if (index == 4) edgeFlags = new bool[] { false, true, false, false };
            if (index == 5) edgeFlags = null;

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

        public void CreateFaultTexture()
        {
            _faultTexture = FaultTextureMapGenerator.Generate(512, 512, 45);
            //FaultMapGenerator.SaveTexture(_faultTexture, @"C:\Users\mekjh\OneDrive\바탕 화면\fault.png", 512, 512);
        }

        public void LoadMossRockTexture(string fileName)
        {
            _mossRockTexture = new Texture(fileName);
        }

        public void LoadRiverMapTexture(string fileName)
        {
            _riverMap = new Texture(fileName);
        }

        public void LoadFarTerrainNormalTexture(string fileName)
        {
            _farTerrainNormalTexId = FarTerrainLoader.LoadFarTerrainNormalPNG(fileName);
        }

        public void LoadFarTerrainTexture(string fileName)
        {
            _farTerrainTexId = FarTerrainLoader.LoadFarTerrainPNG(fileName, out float minHeight, out float maxHeight); 
        }

        public void LoadRockTexture(string fileName)
        {
            _rockTexture = new Texture(fileName);
        }

        public void Update(float duration, Camera camera, Matrix4x4f vp, Matrix4x4f view,
                   Polyhedron viewFrustum, HierarchyZBuffer hiZBuffer, bool isFridged = false)
        {
            // 시간 누적
            _time += duration;

            // 현재 리전 좌표를 저장하여 다음 프레임과 비교할 수 있도록 한다.
            _currentRegionX = (int)(camera.Position.x / TERRAIN_REGION_WIDTH) + 4;
            _currentRegionY = (int)(camera.Position.y / TERRAIN_REGION_WIDTH) + 4;

            // 현재 리전 좌표
            int currentTileX = _streamingManager.CurrentTileX;
            int currentTileY = _streamingManager.CurrentTileY;

            // 리전이 바뀐 경우에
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

            // 리전이 바뀐 경우에 PreUpdate에서 IsChangedRegion 플래그가 설정되고,
            // Update에서 전체 후보 리스트를 갱신한 후 컬링을 적용하여 렌더링 리스트를 갱신한다.
            if (IsChangedTile)
            {
                UpdateRegionTravCoords();

                if (!isFridged) 
                    ApplyCulling(vp, view, viewFrustum, hiZBuffer);
            }
            else if (camera.IsCameraFrameMoved && !isFridged)
            {
                ApplyCulling(vp, view, viewFrustum, hiZBuffer);
            }

            // 원거리 단일 메시 지형 업데이트
            _farTerrainMesh.Update(camera, viewFrustum);
        }

        /// <summary>
        /// 후보 리스트에서 프러스텀/HiZ 컬링을 적용하여 렌더링 리스트를 갱신한다.
        /// </summary>
        private void ApplyCulling(Matrix4x4f vp, Matrix4x4f view, Polyhedron viewFrustum, HierarchyZBuffer hiZBuffer,
            bool isFridged = false)
        {
            Plane[] frustumPlanes = viewFrustum?.Planes;

            // 1. 고해상도: 뷰프러스텀 컬링만 적용 (항상 최대 9개)
            _renderHighCount = 0;
            for (int i = 0; i < _travHighCount; i++)
            {
                ref TerrainHighCoord coord = ref _travTerrainHighCoords[i];
                AABB3f? aabb = _streamingManager.GetTileAABB(coord.x, coord.y);

                // 프러스텀 컬링
                if (!IsTileVisible(coord.x, coord.y, frustumPlanes)) continue;

                _renderHighCoords[_renderHighCount] = coord;
                _renderHighCount++;
            } 

            // 2. 저해상도: 컬링 적용
            int frustumCulled = 0;
            int hizCulled = 0;

            // 렌더링 리스트 초기화
            for (int typeIdx = 0; typeIdx < 5; typeIdx++)
                _renderLowCounts[typeIdx] = 0;

            // 저해상도 타일의 타입별(외곽에 따라 다름)로 사전 순회 정보를 검사하여 컬링 적용 후 렌더링 리스트에 추가
            for (int typeIdx = 0; typeIdx < 5; typeIdx++)
            {
                // 사전 순회 정보를 가져와서 컬링 적용
                int count = _travLowCounts[typeIdx];

                // 각 타입별로 순회할 타일을 컬링하여 렌더링 리스트에 추가
                for (int i = 0; i < count; i++)
                {
                    ref TerrainLowCoord coord = ref _travTerrainLowCoords[typeIdx][i];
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
                        hizCulled++;
                        if (aabb != null && !hiZBuffer.TestVisibility(vp, view, (AABB3f)aabb))
                        {
                            // HiZ컬링은 빨강색
                            _streamingManager.SetTileAABBColor(coord.x, coord.y, new Vertex4f(1, 0, 0, 1));
                            continue;
                        }
                    }

                    // 모든 컬링을 통과한 타일을 렌더링 리스트에 추가
                    ref TerrainLowCoord r = ref _renderLowCoords[typeIdx][_renderLowCounts[typeIdx]++];
                    r = coord;
                }
            }

            int totalLow = 0;
            for (int i = 0; i < 5; i++) totalLow += _travLowCounts[i];
            int totalLowRendered = totalLow - frustumCulled - hizCulled;
            int totalRendered = _renderHighCount + totalLowRendered;

            if (totalRendered != _lastRenderedCount)
            {
                _lastRenderedCount = totalRendered;
                Console.WriteLine($"[Terrain] 렌더링: {totalRendered}/49  " +
                                  $"(고해상도: {_renderHighCount}/9  " +
                                  $"저해상도: {totalLowRendered}/{totalLow}  " +
                                  $"프러스텀컬링: {frustumCulled}  " +
                                  $"HiZ컬링: {hizCulled})");
            }
        }

        public void LoadTerrainLevelTextures(string path, string[] fileNames)
        {
            _groundTextures = new Texture[fileNames.Length];
            for (int i = 0; i < fileNames.Length; i++)
            {
                _groundTextures[i] = new Texture(path + fileNames[i]);
            }
        }

        public void LoadDetailTexture(string fileName)
        {
            _detailTexture = new Texture(fileName);
        }

        public void LoadTerrainNormalMap(uint textureId)
        {
            _normalTexture = textureId;
        }

        /// <summary>
        /// 렌더링할 타일의 월드 위치를 월드 행렬에 설정한다. (타일 중심이 원점이 되도록)
        /// </summary>
        public void BindTileRegion(int coordX, int coordY)
        {
            _worldMatrix[3, 0] = coordX * regionSize + WORLD_POSITION_OFFSET;
            _worldMatrix[3, 1] = coordY * regionSize + WORLD_POSITION_OFFSET;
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

        public void Render(Camera camera, CameraUBO cameraUBO,  Matrix4x4f vp, Matrix4x4f view)
        {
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

            RenderTerrain(camera, vp, view);
            //RenderRivers(camera);

            // ── 패스 2: 원거리 메시 렌더링 + 스텐실 읽기 ──
            Gl.StencilFunc(StencilFunction.Equal, 0, 0xFF);  // 스텐실 0인 곳만
            Gl.StencilMask(0x00);           // 쓰기 금지
            Gl.StencilOp(StencilOp.Keep, StencilOp.Keep, StencilOp.Keep);

            // 2. 원거리 메시 렌더링

            // HiZ 빌드
            float result = GpuTimerManager.GetMilliseconds("FarTerrainShader");
            if (result >= 0)
            {
                _lastHizTime = result;
                Console.WriteLine($"FarTerrainShader Render {_lastHizTime:F3}ms");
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

        private void DrawNormalTile(int cx, int cy)
        {
            BindTileRegion(cx, cy);
            _heightMapTextureId = _streamingManager.GetRegionTexture(cx, cy, 0, 0);

            _nshader.LoadHeightMap(_heightMapTextureId);
            _nshader.LoadAdjacentHeightMaps(_streamingManager.GetAdjRegionTextures(cx, cy));
            _nshader.LoadModelMatrix(_worldMatrix);

            Gl.DrawElements(PrimitiveType.Patches, _count, DrawElementsType.UnsignedInt, IntPtr.Zero);
        }

        /// <summary>
        /// 리전 기준 전체 후보 리스트를 갱신한다. (컬링 없음)
        /// </summary>
        private void UpdateRegionTravCoords()
        {
            int tileLowRadius = _streamingManager.LowTileRadius;
            int originX = _streamingManager.CurrentTileX;
            int originY = _streamingManager.CurrentTileY;

            _travHighCount = 0;
            for (int i = 0; i < 5; i++) _travLowCounts[i] = 0;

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
                        // 고해상도 타일이 로딩이 안되었으면 저해상도 타일로 지정한다.


                        ref TerrainHighCoord h = ref _travTerrainHighCoords[_travHighCount++];
                        h.x = cx; h.y = cy; h.dx = dx; h.dy = dy;
                    }
                    else
                    {
                        int typeIdx = GetLowTileType(dx, dy, absX, absY);
                        ref TerrainLowCoord l = ref _travTerrainLowCoords[typeIdx][_travLowCounts[typeIdx]++];
                        l.x = cx; l.y = cy; l.dx = dx; l.dy = dy;
                    }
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

        public void RenderTerrain(Camera camera, Matrix4x4f vp, Matrix4x4f view)
        {
            // ── 셰이더 바인드 & 공통 유니폼 (1회) ──
            _shader.Bind();
            _shader.LoadTime(_time);
            _shader.LoadDetailMap(_detailTexture == null ? 0 : _detailTexture.TextureID);
            _shader.LoadTerrainTextures(
                _groundTextures[0].TextureID, _groundTextures[1].TextureID,
                _groundTextures[2].TextureID, _groundTextures[3].TextureID,
                _groundTextures[4].TextureID);
            _shader.LoadMossRockTexture(_mossRockTexture.TextureID);
            _shader.LoadRockTexture(_rockTexture.TextureID);
            _shader.LoadFaultMap(_faultTexture.TextureID);
            _shader.LoadFaultParameters(_faultScale, _displacement, _zoneWidth, _intensity);
            _shader.LoadIsDetailMap(true);

            _shader.LoadColorTexCoordScaling(Constants.TERRAIN_VERTICAL_SCALE);
            _shader.LoadBlendFactor(0.0f);
            _shader.LoadNormalMatrix(Matrix3x3f.Identity);
            _shader.LoadHeightThresholds(100, 300, 500, 800, 1200);

            Gl.PatchParameter(PatchParameterName.PatchVertices, 4);

            // ── 패스 1: 고해상도 타일 (3×3 = 9개 고정) ──
            Gl.BindVertexArray(_vao);
            Gl.EnableVertexAttribArray(0);
            Gl.EnableVertexAttribArray(1);
            Gl.EnableVertexAttribArray(2);
            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, _ibo);

            // 고해상도 타일은 항상 최대 9개이므로 컬링 없이 모두 렌더링한다.
            for (int i = 0; i < _renderHighCount; i++)
            {
                ref TerrainHighCoord coord = ref _renderHighCoords[i];
                AABB3f aabb = _streamingManager.GetTileAABB(coord.x, coord.y);
                _shader.LoadTileAABBInfo(aabb.Min.z, aabb.Max.z);
                DrawTerrainTile(true, coord.x, coord.y, coord.dx, coord.dy, _count, vp, view);
            }

            // ── 패스 2: 저해상도 타일 (타입별로 최대 개수) ──
            for (int typeIdx = 0; typeIdx < 5; typeIdx++)
            {
                // 저해상도 타일은 타입별로 컬링된 리스트에서 렌더링한다.
                int tileCount = _renderLowCounts[typeIdx];
                if (tileCount == 0) continue;

                Gl.BindVertexArray(_vao1[typeIdx]);
                Gl.EnableVertexAttribArray(0);
                Gl.EnableVertexAttribArray(1);
                Gl.EnableVertexAttribArray(2);
                Gl.BindBuffer(BufferTarget.ElementArrayBuffer, _ibo1[typeIdx]);

                int count = _count1[typeIdx];
                for (int i = 0; i < tileCount; i++)
                {
                    ref TerrainLowCoord coord = ref _renderLowCoords[typeIdx][i];
                    AABB3f aabb = _streamingManager.GetTileAABB(coord.x, coord.y);
                    _shader.LoadTileAABBInfo(aabb.Min.z, aabb.Max.z);
                    DrawTerrainTile(false, coord.x, coord.y, coord.dx, coord.dy, count, vp, view);
                }
            }

            // ── 정리 ──
            Gl.DisableVertexAttribArray(2);
            Gl.DisableVertexAttribArray(1);
            Gl.DisableVertexAttribArray(0);
            Gl.BindVertexArray(0);
            _shader.Unbind();

            // 디버깅을 위한 저해상도 리전 AABB 렌더링
            if (IsDebugMode) RenderLowRegionAABB(camera);
        }

        private void RenderLowRegionAABB(Camera camera)
        {
            // [디버그] 렌더링된 타일의 AABB를 그린다. (컬링 결과 검증용)
            int[] prevPolygonMode = new int[2];
            Gl.GetInteger(GetPName.PolygonMode, 0, out prevPolygonMode[0]);
            Gl.GetInteger(GetPName.PolygonMode, 1, out prevPolygonMode[1]);

            //Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);
            _boxShader.Bind();
            for (int i = 0; i < _travTerrainLowCoords.Count; i++)
            {
                TerrainLowCoord[] coords = _travTerrainLowCoords[i];
                foreach (TerrainLowCoord coord in coords)
                {
                    AABB3f aabb = _streamingManager.GetTileAABB(coord.x, coord.y);
                    _boxShader.RenderAABB((AABB3f)aabb, camera, aabb.Color);
                }
            }
            _boxShader.Unbind();

            // 이전 폴리곤 모드 복원
            Gl.PolygonMode(MaterialFace.FrontAndBack, (PolygonMode)prevPolygonMode[1]);
        }

        private void DrawTerrainTile(bool isHighRes, int cx, int cy, int dx, int dy, int count, Matrix4x4f vp, Matrix4x4f view)
        {
            // 타일의 높이맵 텍스처 ID를 가져온다. (고해상도/저해상도 모두 같은 텍스처 ID를 사용하지만, 셰이더에서 UV 스케일링으로 구분하여 샘플링한다.)
            _heightMapTextureId = _streamingManager.GetRegionTexture(cx, cy, dx, dy);

            // 타일의 리전 좌표와 높이맵 텍스처 ID를 셰이더에 전달한다. (월드 행렬도 함께 계산하여 저장)
            BindTileRegion(cx, cy);

            _shader.LoadUseHighRes(isHighRes);
            _shader.LoadHeightHighResolutionMap(_heightMapTextureId);
            _shader.LoadHeightLowResolutionMap(_heightMapTextureId);
            _shader.LoadAdjacentHeightMaps(_streamingManager.GetAdjRegionTextures(cx, cy));
            _shader.LoadRiverRoadMap(_streamingManager.GetRiverRoadTexture(cx, cy));
            _shader.LoadModelMatrix(_worldMatrix);
            _shader.LoadNormalMap(_streamingManager.GetRegionNormalTexture(cx, cy));
            _shader.LoadNormalLowMap(_streamingManager.GetRegionNormalLowTexture(cx, cy));

            Gl.DrawElements(PrimitiveType.Patches, count, DrawElementsType.UnsignedInt, IntPtr.Zero);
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

        public TerrainDepthRenderData BuildDepthRenderData()
        {
            // 초기화 (스택 할당)
            var data = new TerrainDepthRenderData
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

                    uint textureId = _streamingManager.GetRegionTexture(cx, cy, dx, dy);
                    AABB3f aabb = _streamingManager.GetTileAABB(cx, cy);

                    BindTileRegion(cx, cy); // _worldMatrix 갱신

                    // 인덱서를 통해 구조체 필드에 직접 기록
                    data[idx++] = new TileData
                    {
                        HeightMapTextureId = textureId,
                        WorldMatrix = _worldMatrix,
                        AabbHeight = new Vertex2f(aabb.Min.z, aabb.Max.z)
                    };
                }
            }

            data.ActiveTileCount = idx;
            return data;
        }

        // --------------------------------------------------------
        // 내부 사용 지형 좌표 구조체
        // --------------------------------------------------------

        struct TerrainHighCoord
        {
            public int x; // 타일 좌표 X
            public int y; // 타일 좌표 Y
            public int dx; // 중심 타일로부터의 상대 좌표 X (-1, 0, 1)
            public int dy; // 중심 타일로부터의 상대 좌표 Y (-1, 0, 1)
        }

        struct TerrainLowCoord
        {
            public int x; // 타일 좌표 X
            public int y; // 타일 좌표 Y
            public int dx; // 중심 타일로부터의 상대 좌표 X (-1, 0, 1)
            public int dy; // 중심 타일로부터의 상대 좌표 Y (-1, 0, 1)
        }

    }


}