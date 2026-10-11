using Camera3d;
using Common;
using Common.Abstractions;
using Geometry;
using Model3d;
using Noise;
using Occlusion;
using OpenGL;
using System;
using Terrain.Loader2;
using static Terrain.TerrainRenderShader;

namespace Terrain
{
    /// <summary>
    /// 근거리(7×7 타일) 지형과 원거리 지형의 렌더링을 담당한다.
    /// 텍스처 관리는 <see cref="TerrainTextureSet"/>,
    /// 타일 윈도우·페이드·AABB 업로드는 <see cref="TerrainTileManager"/>에 위임한다.
    /// </summary>
    public partial class TerrainRenderer2: IDisposable
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const float TERRAIN_REGION_WIDTH = Constants.TERRAIN_REGION_SIZE;
        private const int TERRAIN_REGION_COORD_OFFSET = 4;
        private const int TILE_LOW_SIZE = Constants.TERRAIN_TILE_SIZE_LOW;

        /// <summary>원거리 컬링 사각형을 안쪽으로 줄이는 여유 폭(미터).</summary>
        private const float NEAR_CULL_INSET = 50f;


        // 원거리 지형 텍스처가 덮는 월드 범위 (9×9 리전, 리전 4가 월드 원점)
        private const float FAR_REGION_SIZE = 9216f;
        private const int FAR_REGION_COUNT = 9;
        private const float FAR_WORLD_ORIGIN = -(FAR_REGION_COUNT / 2) * FAR_REGION_SIZE;  // -36864
        private const float FAR_WORLD_SIZE = FAR_REGION_COUNT * FAR_REGION_SIZE;  //  82944


        private const int HIZ_TEX_UNIT_BASE = 16;
        private const int HIZ_TEX_UNIT_CHAIN = 16;  // MipChain 텍스처 슬롯 오프셋 (BASE+CHAIN = 32)

        private float _currentTime = 0f;

        // ────────────────────────────────────────────────────────────────────
        //  원거리 지형 페이드
        // ────────────────────────────────────────────────────────────────────
        private ulong _farHeightHandle;
        private ulong _farNormalHandle;

        // ────────────────────────────────────────────────────────────────────
        //  Terrain VAO / VBO / EBO
        // ────────────────────────────────────────────────────────────────────

        private uint _quadVao, _quadVbo, _quadEbo;
        private int _indexCount;
        private DebugMode _debugMode = DebugMode.Normal;

        private readonly TerrainCullComputeShader _terrainCullComputeShader;
        private readonly TerrainRenderShader _terrainRenderShader;
        /// <summary> 고해상도 존 전용 셰이더 (비-GPU Driven, 3×3 루프 드로우). </summary>
        private readonly TerrainZoneShader _zoneShader;

        // ── 핵심 참조 ────────────────────────────────────────────────
        private readonly HierarchyZBuffer _hizBuffer;          // HiZ 버퍼 (GPU 컬링용)
        private readonly TerrainStreamingManager2 _streamingManager;
        private readonly TerrainGPUCuller _gpuCuller;      // 중거리 7×7 타일
        private readonly TerrainTileWindowUploader _tileWindowUploader;
        private readonly FarTerrainRenderer _farTerrainRenderer;

        // ── 텍스처 ───────────────────────────────────────────────────
        private readonly TerrainTextureSet _textureSet;

        /// <summary>외부에서 텍스처를 로드·교체할 수 있도록 노출한다.</summary>
        public TerrainTextureSet Textures => _textureSet;

        // ── 메시 ─────────────────────────────────────────────────────
        private uint _lowVao;
        private uint _lowIbo;
        private int _lowCount;

        // ── 프레임 상태 ──────────────────────────────────────────────
        private Matrix4x4f _worldMatrix;
        private Matrix4x4f _vp;
        private Matrix4x4f _view;
        private Plane[] _frustumPlanes;

        // 현재 프레임의 리전 좌표 (리전은 타일보다 4칸 넓게 잡는다)
        private int _currentRegionX = int.MinValue;
        private int _currentRegionY = int.MinValue;

        /// <summary>AABB(및 핸들) GPU 업로드 완료 여부(저해상도 타일만)</summary>
        private bool _aabbUploaded = false;

        // 셀컬링 사용 유무
        private bool _enableCellCulling = false;
        private bool _enableCellHiZCulling = false;
        private bool _visibleCellAabbs = false;

        // ── 단층 파라미터 ────────────────────────────────────────────
        private float _faultScale = 0.001f;  // UV 스케일 (값이 작을수록 넓은 범위 표현)
        private float _displacement = 80.0f;   // 단층으로 인한 상하/좌우 변위량 (미터 단위)
        private float _zoneWidth = 0.05f;   // 단층 경계면(각력암)의 폭
        private float _intensity = 0.1f;    // 단층 흔적의 시각적 강도

        // ── 속성 ─────────────────────────────────────────────────────
        public bool IsChangedTile { get; private set; }
        public int CurrentTileX => _tileWindowUploader.CurrentTileX;
        public int CurrentTileY => _tileWindowUploader.CurrentTileY;
        public bool VisibleCellAabbs { get => _visibleCellAabbs; set => _visibleCellAabbs = value; }
        public uint QuadVao => _quadVao;
        public int IndexCount => _indexCount;
        public TerrainGPUCuller TerrainGPUCuller => _gpuCuller;
        public TerrainCullComputeShader ComputeShader => _terrainCullComputeShader;


        // ── 생성자 ───────────────────────────────────────────────────
        public TerrainRenderer2(TerrainStreamingManager2 streamingManager, HierarchyZBuffer hiZBuffer)
        {
            InitializeDebug();

            _streamingManager = streamingManager;
            _worldMatrix = Matrix4x4f.Identity;
            _hizBuffer = hiZBuffer;

            CreateTerrainMesh();

            //  중거리 culler (기존)GPU 컬러 (컴퓨트 컬링 + 렌더)
            _terrainCullComputeShader = new TerrainCullComputeShader(StrRes.PROJECT_PATH);
            _terrainRenderShader = new TerrainRenderShader(StrRes.PROJECT_PATH);
            _zoneShader = new TerrainZoneShader(StrRes.PROJECT_PATH);
            _gpuCuller = new TerrainGPUCuller(_hizBuffer, (uint)_indexCount);

            // 타일 윈도우 관리자
            _tileWindowUploader = new TerrainTileWindowUploader(_streamingManager, _gpuCuller);

            // 텍스처 세트 — Fault는 절차적 생성이므로 Load() 전에 먼저 넣어둔다.
            // Load() 내부의 Refresh()가 Fault 핸들까지 함께 올려준다.
            _textureSet = new TerrainTextureSet();
            _textureSet.Fault = FaultTextureMapGenerator.Generate(512, 512, 45);

            // 원거리 단일 메시 지형 렌더러
            _farTerrainRenderer = new FarTerrainRenderer(_textureSet);

        }

        // ── 공개 메서드 ──────────────────────────────────────────────
        public bool ToggleCellCulling()
        {
            _enableCellCulling = !_enableCellCulling;
            return _enableCellCulling;
        }

        public bool ToggleHiZCellCulling()
        {
            _enableCellHiZCulling = !_enableCellHiZCulling;
            return _enableCellHiZCulling;
        }

        public bool ToggleHiZCulling()
        {
            _gpuCuller.EnableHiZCulling = !_gpuCuller.EnableHiZCulling;
            return _gpuCuller.EnableHiZCulling;
        }


        public void SetFarTerrainTexture(uint farTexId, uint farNormalTexId)
        {
            _farHeightHandle = farTexId;
            _farNormalHandle = farNormalTexId;
            _farTerrainRenderer.SetFarTerrainTexture(farTexId, farNormalTexId);
            _farTerrainRenderer.SetFeatureTexture(_farTerrainRenderer.FarTerrainFeatureTexId);
        }

        // ── 메시 생성 ────────────────────────────────────────────────
        private void CreateTerrainMesh()
        {
            // 1024m 타일을 4×4 패치(16개)로 분할, 패치 한 칸 = 256m
            RawModel3d lowPlane = Loader3d.LoadPlaneNxN(n: 4, unitSize: TILE_LOW_SIZE / 4);
            _lowVao = lowPlane.VAO;
            _lowIbo = lowPlane.IBO;
            _lowCount = lowPlane.IndexCount;

            TerrainQuadMesh.QuadPatchMesh(out uint quadVao, out uint quadEbo, out int indexCount);
            _quadVao = quadVao;
            _quadEbo = quadEbo;
            _indexCount = indexCount;

            Console.WriteLine($"[Create TerrainMesh] quadVao={_quadVao}, quadEbo={_quadEbo}, indexCount = {_indexCount}");
        }

        private static float[] ReadHeightTexture(uint texId, out int width, out int height)
        {
            width = height = 0;
            if (texId == 0) return null;

            Gl.BindTexture(TextureTarget.Texture2d, texId);
            Gl.GetTexLevelParameter(TextureTarget.Texture2d, 0, GetTextureParameter.TextureWidth, out width);
            Gl.GetTexLevelParameter(TextureTarget.Texture2d, 0, GetTextureParameter.TextureHeight, out height);

            var data = new float[width * height];
            Gl.GetTexImage(TextureTarget.Texture2d, 0, PixelFormat.Red, PixelType.Float, data);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            return data;
        }

        /// <summary>
        /// 인접 타일 간 높이맵 경계 픽셀을 복사해 T-junction 균열을 방지한다.
        /// <para>X 패스: 왼쪽 타일 오른쪽 끝 열 → 현재 타일 왼쪽 끝 열</para>
        /// <para>Y 패스: 아래 타일 위쪽 끝 행 → 현재 타일 아래쪽 끝 행</para>
        /// 7×7 윈도우 내 인접 타일의 경계 픽셀(열·행)을 glCopyImageSubData로 덮어써 T-junction 균열을 제거한다.
        /// </summary>
        private void StitchWindowEdges()
        {
            BufferTarget TEX2D = (BufferTarget)Gl.TEXTURE_2D;

            // 7*7
            const int R = 3;
            const int N = 33;   // 높이맵 한 변 샘플 수
            int bx = _streamingManager.CurrentTileX;
            int by = _streamingManager.CurrentTileY;

            // X 패스: (x,y) 왼쪽 열 ← (x-1,y) 오른쪽 열
            for (int y = by - R; y <= by + R; y++)
                for (int x = bx - R + 1; x <= bx + R; x++)
                {
                    uint src = _streamingManager.GetElevTexture(x - 1, y);
                    uint dst = _streamingManager.GetElevTexture(x, y);
                    if (src == 0 || dst == 0) continue;

                    Gl.CopyImageSubData(
                        src, TEX2D, 0, N - 1, 0, 0,
                        dst, TEX2D, 0, 0, 0, 0,
                        1, N, 1);
                }

            // Y 패스: (x,y) 아래 행 ← (x,y-1) 위 행
            for (int y = by - R + 1; y <= by + R; y++)
                for (int x = bx - R; x <= bx + R; x++)
                {
                    uint src = _streamingManager.GetElevTexture(x, y - 1);
                    uint dst = _streamingManager.GetElevTexture(x, y);
                    if (src == 0 || dst == 0) continue;

                    Gl.CopyImageSubData(
                        src, TEX2D, 0, 0, N - 1, 0,
                        dst, TEX2D, 0, 0, 0, 0,
                        N, 1, 1);
                }
        }

        // ── Update ───────────────────────────────────────────────────
        public void Update(float duration, Camera camera, CameraUBO cameraUBO, Matrix4x4f vp, Matrix4x4f view,
                           Polyhedron viewFrustum, HierarchyZBuffer hiZBuffer)
        {
            _currentTime += duration;
            _tileWindowUploader.Tick(duration);

            _vp = vp;
            _view = view;
            _frustumPlanes = viewFrustum.Planes;

            // ── 타일 윈도우 갱신 ─────────────────────────────────────
            IsChangedTile = _tileWindowUploader.UpdateTileCoords();
            if (IsChangedTile) _aabbUploaded = false;

            // UploadAabbs() → UpdateGridOrigin()이 새 윈도우 기준으로 동작하도록 먼저 설정
            _gpuCuller.SetMinTile(_tileWindowUploader.MinTileX, _tileWindowUploader.MinTileY);

            // 데이터 준비 완료 + 아직 업로드 전 → 49개(+페이드아웃) AABB 업로드
            if (_streamingManager.IsLowReady && !_aabbUploaded)
            {
                StitchWindowEdges();
                _tileWindowUploader.UploadAabbs();
                _aabbUploaded = true;
            }

            // 페이드아웃 종료 → 49개만 다시 올린 뒤 은퇴 텍스처 해제 (순서 중요)
            if (_aabbUploaded && _tileWindowUploader.IsFadeOutFinished())
            {
                _tileWindowUploader.UploadAabbs(isWindowChange: false);
                _streamingManager.ReleaseRetiredTiles();
            }

            // ── GPU 컴퓨트 컬링 디스패치 ─────────────────────────────
            if (_aabbUploaded)
            {
                _gpuCuller.SetUseCellHiZCulling(_enableCellHiZCulling);
                _gpuCuller.SetDispatchPlanes(_frustumPlanes);
                _gpuCuller.SetViewProjMatrix(_vp);
                _gpuCuller.SetViewMatrix(_view);
                _gpuCuller.SetPyramidSsboId(_streamingManager.PyramidSsboId);
                _gpuCuller.SetCurvatureSsboId(_streamingManager.CurvatureSsboId);
                _gpuCuller.SetUseCellCulling(_streamingManager.IsPyramidSsboReady && _enableCellCulling);
                _gpuCuller.Dispatch(_terrainCullComputeShader);
            }

            // ── 공유 엣지 테셀레이션 LOD 선계산 ─────────────────────────────
            _gpuCuller.PrecomputeSharedEdgeTess(cameraUBO.UboHandle);

            // ── 원거리 지형 갱신 ─────────────────────────────────────
            _currentRegionX = (int)(camera.Position.x / TERRAIN_REGION_WIDTH) + TERRAIN_REGION_COORD_OFFSET;
            _currentRegionY = (int)(camera.Position.y / TERRAIN_REGION_WIDTH) + TERRAIN_REGION_COORD_OFFSET;
            _farTerrainRenderer.Update(camera, viewFrustum, _currentRegionX, _currentRegionY);
        }


        // 스텐실 비트 할당
        private const uint STENCIL_HIGH = 0x01;
        private const uint STENCIL_LOW = 0x02;

        public void Render(Camera camera, CameraUBO cameraUBO, Matrix4x4f vp, uint cameraUbo,
                           bool isRenderFarTerrain = true)
        {
            float prevNear = camera.NEAR;
            float prevFar = camera.FAR;
            int width = camera.Width;
            int height = camera.Height;


            Gl.Enable(EnableCap.StencilTest);

            // ── 패스 1: 고해상도 존 → HIGH 비트 쓰기 ───────────────
            Gl.StencilMask(STENCIL_HIGH);
            Gl.StencilFunc(StencilFunction.Always, (int)STENCIL_HIGH, 0xFF);
            Gl.StencilOp(StencilOp.Keep, StencilOp.Keep, StencilOp.Replace);
            RenderHighTerrain(camera, cameraUBO);

            // ── 패스 2: 중거리 → HIGH 비트만 검사, LOW 비트만 쓰기 ─
            // 테스트: (ref & 0x01) == (stencil & 0x01) → (2 & 1) = 0 이므로 "HIGH 비트가 0"일 때 통과
            // LOW 비트는 검사하지 않으므로 중거리끼리는 깊이 테스트가 앞뒤를 결정
            _gpuCuller.SetCamera(camera);
            _gpuCuller.BindCameraUbo(cameraUBO.UboHandle);

            Gl.StencilMask(STENCIL_LOW);
            Gl.StencilFunc(StencilFunction.Equal, (int)STENCIL_LOW, STENCIL_HIGH);
            Gl.StencilOp(StencilOp.Keep, StencilOp.Keep, StencilOp.Replace); // ref(2) & mask(2) = 2 기록
            RenderLowTerrain(cameraUBO);


            // ── 패스 3: HIGH·LOW 둘 다 0인 곳만, 읽기 전용 ─────
            if (isRenderFarTerrain)
            {
                Gl.StencilMask(0x00);
                Gl.StencilFunc(StencilFunction.Equal, 0, STENCIL_HIGH | STENCIL_LOW);
                Gl.StencilOp(StencilOp.Keep, StencilOp.Keep, StencilOp.Keep);

                if (_aabbUploaded &&
                    _tileWindowUploader.TryGetLargestLoadedRect(
                        out int rMinX, out int rMinY, out int rMaxX, out int rMaxY))
                {
                    _farTerrainRenderer.SetNearCullRect(
                        rMinX * TILE_LOW_SIZE + NEAR_CULL_INSET,
                        rMinY * TILE_LOW_SIZE + NEAR_CULL_INSET,
                        rMaxX * TILE_LOW_SIZE - NEAR_CULL_INSET,
                        rMaxY * TILE_LOW_SIZE - NEAR_CULL_INSET);
                }
                else
                {
                    _farTerrainRenderer.DisableNearCull();
                }

                _textureSet.BindUBO();
                _farTerrainRenderer.Render(camera, cameraUBO, prevNear, prevFar);
                _textureSet.UnbindUBO();
            }

            // ── 정리: 다음 프레임 glClear가 스텐실을 지울 수 있게 복구 ──
            Gl.StencilMask(0xFF);
            Gl.Disable(EnableCap.StencilTest);


            // 디버깅용
            _streamingManager.ZoneStreamer.RenderDebug(_debugQuadVao, 10, 30);

            int halfWidth = width / 2;
            zDEBUG_DrawZoneGrid(halfWidth - 260, height - 110, 100, 100);
            zDEBUG_DrawRegionFeatureGrid(halfWidth - 150, height - 110, 100 , 100 , camera.PivotPosition.x, camera.PivotPosition.y);

        }

        public void RenderHighTerrain(Camera camera, CameraUBO cameraUBO)
        {
            if (!_streamingManager.IsLowReady) return;

            int cx = _streamingManager.CurrentZoneX;
            int cy = _streamingManager.CurrentZoneY;

            var streamer = _streamingManager.ZoneStreamer;
            int px = streamer.PrevZoneX;
            int py = streamer.PrevZoneY;
            float rawT = streamer.WindowLerp;
            float t = rawT * rawT * (3f - 2f * rawT);  // smoothstep 이징

            _textureSet.BindUBO();
            _zoneShader.Bind();

            _zoneShader.LoadTessParams(
                tessMin: 1.0f,
                tessMax: 16.0f,
                distMin: 20.0f,
                distMax: 250.0f);

            // ── 루프 밖 공통 파라미터 ────────────────────────────────
            _zoneShader.LoadFaultParams(0.0001f, 80.0f, 0.05f, 0.7f);
            _zoneShader.LoadDebugMode(_debugMode);
            _zoneShader.LoadColorTexcoordScaling(800.0f);
            _zoneShader.LoadSlopeBlendEdges(0.35f, 0.60f);
            _zoneShader.LoadRiverEdgeDist(14);
            _zoneShader.LoadIsDetailMap(true);
            _zoneShader.LoadHeightThresholds(100f, 300f, 500f, 800f, 1200f);

            float zs = Constants.TERRAIN_ZONE_SIZE;
            const int R = ZoneStreamer.RADIUS_NORMAL;

            _zoneShader.LoadWindowBounds(
                (cx - R) * zs, (cy - R) * zs,
                (cx + R + 1) * zs, (cy + R + 1) * zs);
            _zoneShader.LoadPrevWindowBounds(
                (px - R) * zs, (py - R) * zs,
                (px + R + 1) * zs, (py + R + 1) * zs);
            _zoneShader.LoadWindowLerp(t);
            _zoneShader.LoadOuterBlendWidth(160f);

            Gl.PatchParameter(PatchParameterName.PatchVertices, 4);
            Gl.BindVertexArray(_quadVao);

            // ── 현재 윈도우 ──────────────────────────────────────────
            for (int dy = -R; dy <= R; dy++)
                for (int dx = -R; dx <= R; dx++)
                    RenderZone(cx + dx, cy + dy);

            // ── 이전 윈도우에만 속한 존 (전환 중에만) ────────────────
            if (rawT < 1f)
            {
                for (int dy = -R; dy <= R; dy++)
                    for (int dx = -R; dx <= R; dx++)
                    {
                        int zx = px + dx;
                        int zy = py + dy;
                        if (Math.Max(Math.Abs(zx - cx), Math.Abs(zy - cy)) <= R) continue;
                        RenderZone(zx, zy);
                    }
            }

            Gl.BindVertexArray(0);
            _zoneShader.Unbind();
            _textureSet.UnbindUBO();
        }

        private void RenderZone(int zx, int zy)
        {
            ulong elevHandle = _streamingManager.GetZoneElevHandle(zx, zy);
            if (elevHandle == 0) return;

            AABB3f aabb = _streamingManager.GetZoneAABB(zx, zy);
            if (!aabb.IsVisibleInFrustum(_frustumPlanes)) return;

            float blendFactor = _streamingManager.GetZoneBlendFactor(zx, zy);
            if (blendFactor <= 0f) return;

            ulong normalHandle = _streamingManager.GetZoneNormalHandle(zx, zy);
            ulong featureHandle = _streamingManager.GetZoneFeatureHandle(zx, zy);

            int tileX = (int)Math.Floor((float)zx / 4);
            int tileY = (int)Math.Floor((float)zy / 4);
            ulong lowElevHandle = _streamingManager.GetElevHandle(tileX, tileY);
            ulong lowNormalHandle = _streamingManager.GetNormalHandle(tileX, tileY);
            AABB3f lowAabb = _streamingManager.GetTileAABB(tileX, tileY);
            float lowSizeX = lowAabb.Max.x - lowAabb.Min.x;
            float lowSizeY = lowAabb.Max.y - lowAabb.Min.y;

            _zoneShader.LoadWorldBounds(
                aabb.Min.x, aabb.Min.y, aabb.Min.z,
                aabb.Max.x, aabb.Max.y, aabb.Max.z);
            _zoneShader.LoadTileWorldSize(
                aabb.Max.x - aabb.Min.x,
                aabb.Max.y - aabb.Min.y);
            _zoneShader.LoadHeightHandle(elevHandle);
            _zoneShader.LoadNormalHandle(normalHandle);
            _zoneShader.LoadFeatureHandle(featureHandle);
            _zoneShader.LoadBlendFactor(blendFactor);
            _zoneShader.LoadLowElevHandle(lowElevHandle);
            _zoneShader.LoadLowWorldBounds(
                lowAabb.Min.x, lowAabb.Min.y, lowSizeX, lowSizeY);
            _zoneShader.LoadLowNormalHandle(lowNormalHandle);

            Gl.DrawElements(PrimitiveType.Patches, _indexCount,
                DrawElementsType.UnsignedInt, IntPtr.Zero);
        }

        public void RenderLowTerrain(CameraUBO cameraUBO)
        {
            bool useHiZ = _hizBuffer != null && _hizBuffer.MipChain != 0;

            if (_aabbUploaded && _gpuCuller.ActiveCount != 0)
            {
                // 타일 윈도우 업데이트
                ulong farHandle = _textureSet.GetOrCreateHandle(_farTerrainRenderer.FarTerrainTexId);
                ulong farNormalHandle = _textureSet.GetOrCreateHandle(_farTerrainRenderer.FarTerrainNormalTexId);

                _textureSet.BindUBO();
                _terrainRenderShader.Bind();

                // 리전 SDF 핸들
                var regionStreamer = _streamingManager.RegionFeatureStreamer;
                regionStreamer.GetCurrent2x2Origin(out int rx0, out int ry0);
                float regionSize = 9f * Constants.TERRAIN_TILE_SIZE_LOW;

                // rx0에 +4가 포함돼 있으므로 -4 해서 실제 월드 좌표로 변환
                _terrainRenderShader.LoadRegionSdfOrigin(
                    (rx0 - 4) * regionSize,
                    (ry0 - 4) * regionSize);
                for (int i = 0; i < 4; i++)
                    _terrainRenderShader.LoadRegionSdfHandle(i, regionStreamer.GetHandleByIndex(i));

                // 페이드 유니폼
                _terrainRenderShader.LoadCurrentTime(_tileWindowUploader.Time);
                _terrainRenderShader.LoadFadeStartTime(_tileWindowUploader.FadeStartTime);
                _terrainRenderShader.LoadFadeDuration(_tileWindowUploader.FadeDuration);
                _terrainRenderShader.LoadFarWorldParam(FAR_WORLD_ORIGIN, FAR_WORLD_ORIGIN, FAR_WORLD_SIZE, FAR_WORLD_SIZE);
                _terrainRenderShader.LoadFarHeightHandle(farHandle);
                _terrainRenderShader.LoadFarNormalHandle(farNormalHandle);

                // HiZ 밉 체인 (HIZ_TEX_UNIT_BASE + HIZ_TEX_UNIT_CHAIN = 32)
                if (useHiZ)
                {
                    Gl.ActiveTexture(TextureUnit.Texture0 + HIZ_TEX_UNIT_BASE + HIZ_TEX_UNIT_CHAIN);
                    Gl.BindTexture(TextureTarget.Texture2d, _hizBuffer.MipChain);
                    _terrainRenderShader.LoadHiZNew(HIZ_TEX_UNIT_BASE + HIZ_TEX_UNIT_CHAIN);
                    int activeMipCount = Math.Min(_hizBuffer.Levels, 16);
                    _terrainRenderShader.LoadHiZMipCount(activeMipCount);
                }

                // 렌더 파라미터
                _terrainRenderShader.LoadTessParams(
                    TerrainGPUCuller.TESS_MIN,
                    TerrainGPUCuller.TESS_MAX,
                    TerrainGPUCuller.DIST_MIN,
                    TerrainGPUCuller.DIST_MAX);

                _terrainRenderShader.LoadCurrentTime(_currentTime);
                _terrainRenderShader.LoadDebugMode(_debugMode);
                _terrainRenderShader.LoadColorTexcoordScaling(800.0f);
                _terrainRenderShader.LoadSlopeBlendEdges(0.35f, 0.60f);
                _terrainRenderShader.LoadFaultParams(0.0001f, 80.0f, 0.05f, 0.7f);
                _terrainRenderShader.LoadRiverEdgeDist(14);
                _terrainRenderShader.LoadIsDetailMap(true);
                _terrainRenderShader.LoadHeightThresholds(100f, 300f, 500f, 800f, 1200f);
                _terrainRenderShader.LoadUseCellCulling(false);
                _terrainRenderShader.LoadUseCellHiZCulling(false);
                _terrainRenderShader.LoadMinTile(_tileWindowUploader.MinTileX, _tileWindowUploader.MinTileY);
                _terrainRenderShader.LoadOuterBlendStart(0.8f);
                _terrainRenderShader.LoadDepthRange(100_000f);

                _gpuCuller.BindSsboBuffers();
                _gpuCuller.BindCameraUbo(cameraUBO.UboHandle);

                // 간접 드로우
                Gl.PatchParameter(PatchParameterName.PatchVertices, 4);
                Gl.BindVertexArray(_quadVao);
                Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, _gpuCuller.DrawCmdBuffer);
                Gl.DrawElementsIndirect(PrimitiveType.Patches, DrawElementsType.UnsignedInt, IntPtr.Zero);
                Gl.BindBuffer(BufferTarget.DrawIndirectBuffer, 0);
                Gl.BindVertexArray(0);

                // 정리
                if (useHiZ)
                {
                    Gl.ActiveTexture(TextureUnit.Texture0 + HIZ_TEX_UNIT_BASE + HIZ_TEX_UNIT_CHAIN);
                    Gl.BindTexture(TextureTarget.Texture2d, 0);
                }
                Gl.ActiveTexture(TextureUnit.Texture0);

                _gpuCuller.UnbindSsboBuffers();
                _terrainRenderShader.Unbind();
                _textureSet.UnbindUBO();

                // 여기는 디버그 코드
                if (_visibleCellAabbs) _gpuCuller._zDEBUG_Draw_AABB(cameraUBO.UboHandle, _quadVao);
            }
        }


        private static void UploadSsbo<T>(uint ssbo, int binding, T[] data) where T : unmanaged
        {
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, ssbo);
            Gl.BufferData(BufferTarget.ShaderStorageBuffer,
                (uint)(data.Length * System.Runtime.InteropServices.Marshal.SizeOf<T>()),
                data, BufferUsage.DynamicDraw);
            Gl.BindBufferBase(BufferTarget.ShaderStorageBuffer, (uint)binding, ssbo);
            Gl.BindBuffer(BufferTarget.ShaderStorageBuffer, 0);
        }

        public void Dispose()
        {
            if (_quadVao != 0) Gl.DeleteVertexArrays(_quadVao);
            if (_quadVbo != 0) Gl.DeleteBuffers(_quadVbo);
            if (_quadEbo != 0) Gl.DeleteBuffers(_quadEbo);
            _zoneShader?.Dispose();
        }
    }
}