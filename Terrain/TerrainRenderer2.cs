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
using ZetaExt;
using static Terrain.TerrainGPUCuller;

namespace Terrain
{
    /// <summary>
    /// 근거리(7×7 타일) 지형과 원거리 지형의 렌더링을 담당한다.
    /// 텍스처 관리는 <see cref="TerrainTextureSet"/>,
    /// 타일 윈도우·페이드·AABB 업로드는 <see cref="TerrainTileManager"/>에 위임한다.
    /// </summary>
    public partial class TerrainRenderer2
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const float TERRAIN_REGION_WIDTH = Constants.TERRAIN_REGION_SIZE;
        private const int TERRAIN_REGION_COORD_OFFSET = 4;
        private const int TILE_LOW_SIZE = Constants.TERRAIN_TILE_SIZE_LOW;

        /// <summary>원거리 컬링 사각형을 안쪽으로 줄이는 여유 폭(미터).</summary>
        private const float NEAR_CULL_INSET = 50f;

        // ── 핵심 참조 ────────────────────────────────────────────────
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

        // AABB(및 핸들) GPU 업로드 완료 여부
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
        public uint QuadVao => _gpuCuller.QuadVao;
        public int IndexCount => _gpuCuller.IndexCount;



        // ── 생성자 ───────────────────────────────────────────────────
        public TerrainRenderer2(TerrainStreamingManager2 streamingManager, HierarchyZBuffer hiZBuffer)
        {
            InitializeDebug();

            _streamingManager = streamingManager;
            _worldMatrix = Matrix4x4f.Identity;

            //  중거리 culler (기존)GPU 컬러 (컴퓨트 컬링 + 렌더)
            var computeShader = new TerrainCullComputeShader(StrRes.PROJECT_PATH);
            var renderShader = new TerrainRenderShader(StrRes.PROJECT_PATH);
            _gpuCuller = new TerrainGPUCuller(computeShader, renderShader, hiZBuffer);

            // 타일 윈도우 관리자
            _tileWindowUploader = new TerrainTileWindowUploader(_streamingManager, _gpuCuller);

            // 텍스처 세트 — Fault는 절차적 생성이므로 Load() 전에 먼저 넣어둔다.
            // Load() 내부의 Refresh()가 Fault 핸들까지 함께 올려준다.
            _textureSet = new TerrainTextureSet();
            _textureSet.Fault = FaultTextureMapGenerator.Generate(512, 512, 45);

            // 원거리 단일 메시 지형 렌더러
            _farTerrainRenderer = new FarTerrainRenderer(_textureSet);

            CreateTerrainMesh();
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
            => _farTerrainRenderer.SetFarTerrainTexture(farTexId, farNormalTexId);

        // ── 메시 생성 ────────────────────────────────────────────────
        private void CreateTerrainMesh()
        {
            // 1024m 타일을 4×4 패치(16개)로 분할, 패치 한 칸 = 256m
            RawModel3d lowPlane = Loader3d.LoadPlaneNxN(n: 4, unitSize: TILE_LOW_SIZE / 4);
            _lowVao = lowPlane.VAO;
            _lowIbo = lowPlane.IBO;
            _lowCount = lowPlane.IndexCount;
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

        private void StitchWindowEdges()
        {
            BufferTarget TEX2D = (BufferTarget)Gl.TEXTURE_2D;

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
        public void Update(float duration, Camera camera, Matrix4x4f vp, Matrix4x4f view,
                           Polyhedron viewFrustum, HierarchyZBuffer hiZBuffer)
        {
            _vp = vp;
            _view = view;
            _frustumPlanes = viewFrustum.Planes;

            _tileWindowUploader.Tick(duration);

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
                _gpuCuller.SetMinTile(_tileWindowUploader.MinTileX, _tileWindowUploader.MinTileY);
                _gpuCuller.SetUseCellCulling(_streamingManager.HasHeightmapPyramid && _enableCellCulling);
                _gpuCuller.Dispatch();
            }

            // ── 원거리 지형 갱신 ─────────────────────────────────────
            _currentRegionX = (int)(camera.Position.x / TERRAIN_REGION_WIDTH) + TERRAIN_REGION_COORD_OFFSET;
            _currentRegionY = (int)(camera.Position.y / TERRAIN_REGION_WIDTH) + TERRAIN_REGION_COORD_OFFSET;
            _farTerrainRenderer.Update(camera, viewFrustum, _currentRegionX, _currentRegionY);
        }

        // ── Render ───────────────────────────────────────────────────
        public void Render(Camera camera, CameraUBO cameraUBO, Matrix4x4f vp, uint cameraUbo,
                           bool isRenderFarTerrain = true)
        {
            float prevNear = camera.NEAR;
            float prevFar = camera.FAR;

            _gpuCuller.SetCamera(camera);

            // ── 패스 1: 중거리 메시 렌더링 + 스텐실 쓰기 ───────────
            Gl.Enable(EnableCap.StencilTest);
            Gl.StencilMask(0xFF);
            Gl.StencilFunc(StencilFunction.Always, 1, 0xFF);
            Gl.StencilOp(StencilOp.Keep, StencilOp.Keep, StencilOp.Replace);

            if (_aabbUploaded)
            {
                // 타일 윈도우 업데이트
                ulong farHandle = _textureSet.GetOrCreateHandle(_farTerrainRenderer.FarTerrainTexId);
                ulong farNormalHandle = _textureSet.GetOrCreateHandle(_farTerrainRenderer.FarTerrainNormalTexId);
                _tileWindowUploader.ApplyFadeParams(farHandle, farNormalHandle);

                _textureSet.BindUBO();
                _gpuCuller.Draw(cameraUbo);
                _textureSet.UnbindUBO();

                if (_visibleCellAabbs) _gpuCuller._zDEBUG_Draw_AABB(cameraUbo);
            }

            // ── 패스 2: 원거리 메시 렌더링 + 스텐실 읽기 ───────────
            if (!isRenderFarTerrain) return;

            Gl.StencilFunc(StencilFunction.Equal, 0, 0xFF);
            Gl.StencilMask(0x00);
            Gl.StencilOp(StencilOp.Keep, StencilOp.Keep, StencilOp.Keep);

            // 업로드된 49개 타일 중 높이맵이 정상 로드된 타일들로 이루어진
            // 가장 큰 축-정렬 사각형을 원거리 컬링 영역으로 사용한다.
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

            _farTerrainRenderer.Render(camera, cameraUBO, prevNear, prevFar);
        }

        public void RenderNear(Camera camera, CameraUBO cameraUBO, Matrix4x4f vp, uint cameraUbo,
                       bool isRenderFarTerrain = true)
        {
            // ── Zone 좌표 및 고해상도 높이맵 확인 (반드시 1개) ──────────────
            _streamingManager.GetZoneCoord(camera.Position.x, camera.Position.y, out int zx, out int zy);

            uint zoneElevTexId = _streamingManager.GetZoneElevTexture(zx, zy);
            if (zoneElevTexId == 0) return;

            ulong zoneElevHandle = _streamingManager.GetZoneElevHandle(zx, zy);
            ulong zoneNormalHandle = _streamingManager.GetZoneNormalHandle(zx, zy);
            ulong zoneFeatureHandle = _streamingManager.GetZoneFeatureHandle(zx, zy);
            AABB3f aabb = _streamingManager.GetZoneAABB(zx, zy);

            // ── SSBO에 Zone 1개 데이터 업로드 ───────────────────────────────
            // binding=0 AABBBuffer: AABB 1개 (Min, Max, heightMapIndex, tileX, tileY, padding)
            // binding=1 VisibleIndexBuffer: [0] — 인덱스 0만
            // binding=4 HeightMapHandles: [0] = zoneElevHandle
            // binding=5 NormalMapHandles: [0] = zoneNormalHandle
            // binding=6 FeatureMapHandles:[0] = zoneFeatureHandle
            // binding=10 TileStateBuffer: [0] = TILE_STABLE(0)
            UploadZoneSSBOs(
                aabb, zx, zy,
                zoneElevHandle, zoneNormalHandle, zoneFeatureHandle);

            // ── 셰이더 설정 ─────────────────────────────────────────────────
            var shader = _gpuCuller.RenderShader;
            shader.Bind();
            shader.LoadMinTile(zx, zy);          // uMinTileX/Y → Zone 자신의 좌표
            //shader.LoadUseCellCulling(false);    // Zone은 셀 SSBO 없으므로 off
            shader.LoadUseCellHiZCulling(true);
            shader.LoadTessParams(tessMin: 2f, tessMax: 32f, distMin: 50f, distMax: 500f);
            shader.LoadDebugMode(TerrainRenderShader.DebugMode.Normal);
            shader.LoadCurrentTime(0f);
            shader.LoadFadeStartTime(0f);
            shader.LoadFadeDuration(1f);
            // 원거리 핸들은 Zone 렌더에서 불필요 — 0으로 비워둠
            shader.LoadFarHeightHandle(0UL);
            shader.LoadFarNormalHandle(0UL);

            _textureSet.BindUBO();

            Gl.BindVertexArray(_lowVao);
            // instanced 1개 — vert의 gl_InstanceID=0 → visibleIndices[0]=0 → aabbs[0]
            Gl.DrawElementsInstanced(
                PrimitiveType.Patches,
                _lowCount,
                DrawElementsType.UnsignedInt,
                IntPtr.Zero,
                1);  // instanceCount → 이름 없이 4번째 위치 인수
            Gl.BindVertexArray(0);

            _textureSet.UnbindUBO();
            shader.Unbind();
        }

        // ── SSBO 업로드 헬퍼 ────────────────────────────────────────────────────
        private uint _nearAabbSsbo;
        private uint _nearVisibleSsbo;
        private uint _nearHeightHandleSsbo;
        private uint _nearNormalHandleSsbo;
        private uint _nearFeatureSsbo;
        private uint _nearTileStateSsbo;
        private bool _nearSsbosCreated = false;

        private unsafe void UploadZoneSSBOs(
            AABB3f aabb, int zx, int zy,
            ulong elevHandle, ulong normalHandle, ulong featureHandle)
        {
            if (!_nearSsbosCreated)
            {
                _nearAabbSsbo = Gl.GenBuffer();
                _nearVisibleSsbo = Gl.GenBuffer();
                _nearHeightHandleSsbo = Gl.GenBuffer();
                _nearNormalHandleSsbo = Gl.GenBuffer();
                _nearFeatureSsbo = Gl.GenBuffer();
                _nearTileStateSsbo = Gl.GenBuffer();
                _nearSsbosCreated = true;
            }

            // AABBBuffer (binding=0): Min(vec4) + Max(vec4) + heightMapIndex(int) + tileX + tileY + padding
            float[] aabbData =
            {
        aabb.Min.x, aabb.Min.y, aabb.Min.z, 0f,   // Min (vec4)
        aabb.Max.x, aabb.Max.y, aabb.Max.z, 0f,   // Max (vec4)
        0f, (float)zx, (float)zy, 0f               // heightMapIndex=0, tileX, tileY, padding
    };
            UploadSsbo(_nearAabbSsbo, 0, aabbData);

            // VisibleIndexBuffer (binding=1): 인덱스 0만
            uint[] visIdx = { 0u };
            UploadSsbo(_nearVisibleSsbo, 1, visIdx);

            // HeightMapHandles (binding=4): uvec2 = (lo, hi)
            ulong[] elevHandles = { elevHandle };
            ulong[] normHandles = { normalHandle };
            ulong[] featHandles = { featureHandle };
            UploadSsbo(_nearHeightHandleSsbo, 4, elevHandles);
            UploadSsbo(_nearNormalHandleSsbo, 5, normHandles);
            UploadSsbo(_nearFeatureSsbo, 6, featHandles);

            // TileStateBuffer (binding=10): TILE_STABLE = 0
            int[] tileStates = { 0 };
            UploadSsbo(_nearTileStateSsbo, 10, tileStates);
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
    }
}