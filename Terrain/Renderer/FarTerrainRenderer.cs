using Camera3d;
using Common;
using Common.Abstractions;
using Geometry;
using OpenGL;
using System;
using System.Diagnostics;
using Terrain.Loader2;
using ZetaExt;

namespace Terrain
{
    public class FarTerrainRenderer : IDisposable
    {
        // ── 테셀레이션 파라미터 ──────────────────────────────────────
        private const float TESS_MIN = 1f;        // 먼 거리 최소 레벨 (패치당 사각형 1개)
        private const float TESS_MAX = 8f;        // 가까운 거리 최대 레벨 (1152m / 8 = 144m 간격)
        private const float TESS_DIST_MIN = 4000f;     // 이 거리 이내는 최대 레벨
        private const float TESS_DIST_MAX = 30000f;    // 이 거리 이상은 최소 레벨

        // ── 원거리 단일 메시 지형 ────────────────────────────────────
        private uint _farTerrainTexId;
        private uint _farTerrainNormalTexId;
        private readonly FarTerrainMesh _farTerrainMesh;
        private readonly TerrainFarShader _farTerrainShader;
        private readonly TerrainTextureSet _textureSet;

        private readonly Stopwatch _stopwatch = Stopwatch.StartNew();

        private uint _featureTexId;
        public uint FarTerrainFeatureTexId => _featureTexId;



        // 근거리 창 컬링 영역 (xy=min, zw=max). min > max 이면 비활성
        private Vertex4f _nearRect = new Vertex4f(0, 0, -1, -1);

        private int _currentRegionX;
        private int _currentRegionY;

        public uint FarTerrainTexId => _farTerrainTexId;
        public uint FarTerrainNormalTexId => _farTerrainNormalTexId;

        public FarTerrainRenderer(TerrainTextureSet textureSet)
        {
            _textureSet = textureSet;
            _farTerrainMesh = new FarTerrainMesh();
            _farTerrainMesh.Initialize();
            _farTerrainShader = new TerrainFarShader(StrRes.PROJECT_PATH);

            // 원거리 높이맵·노말맵 로드하는 곳 근처에 추가
            _featureTexId = FarTerrainLoader.LoadSdfMapRAW(
                @"C:\csgl3d\csgl3d\bin\Debug\Res\Terrain\yangshuo\Tiles\region_feature_sdf.raw");
            Console.WriteLine(_featureTexId);
            Console.WriteLine("여기 _featureTexId를 TerrainStreamingManager2으로 옮겨야함.");
        }

        public void SetFeatureTexture(uint featureTexId)
        {
            if (featureTexId != 0) _featureTexId = featureTexId;
        }

        /// <summary>근거리 창 영역을 설정한다. 이 영역에 완전히 포함된 원거리 패치는 TCS에서 컬링된다.</summary>
        public void SetNearCullRect(float minX, float minY, float maxX, float maxY)
            => _nearRect = new Vertex4f(minX, minY, maxX, maxY);

        /// <summary>근거리 창 컬링을 끈다. 근거리 지형이 없을 때 구멍이 생기지 않도록 한다.</summary>
        public void DisableNearCull()
            => _nearRect = new Vertex4f(0, 0, -1, -1);

        public void SetFarTerrainTexture(uint farTexId, uint farNormalTexId)
        {
            if (farTexId != 0) _farTerrainTexId = farTexId;
            if (farNormalTexId != 0) _farTerrainNormalTexId = farNormalTexId;
        }

        public void Update(Camera camera, Polyhedron viewFrustum, int currentRegionX, int currentRegionY)
        {
            using (PerfTimer.Measure("FarTerrain Update"))
            {
                GpuTimerManager.Begin("FarTerrainUpdate");
                _currentRegionX = currentRegionX;
                _currentRegionY = currentRegionY;
                _farTerrainMesh.Update(camera, viewFrustum);
                GpuTimerManager.End("FarTerrainUpdate");
            }
        }

        public void Render(Camera camera, CameraUBO cameraUBO, float prevNearDistance, float prevFarDistance)
        {
            using (PerfTimer.Measure("FarTerrain Render"))
            {
                GpuTimerManager.Begin("FarTerrainShader");

                // 원거리 메시 렌더링을 위해 카메라의 원근 범위를 확장한다.
                camera.NEAR = 50;
                camera.FAR = 100_000;

                // View는 그대로, Projection만 재계산한다.
                Matrix4x4f farProj = Matrix4x4F.CreateProjectionMatrix(
                    camera.FOV, camera.AspectRatio, camera.NEAR, camera.FAR);
                cameraUBO.UpdateViewProjMatrices(camera.ViewMatrix, farProj, camera.Position);

                _farTerrainShader.Bind();
                {
                    // ── 텍스처 ──────────────────────────────────────────
                    _farTerrainShader.LoadTime((float)_stopwatch.Elapsed.TotalSeconds);
                    _farTerrainShader.LoadDetailMap(
                        _textureSet.Detail?.TextureID ?? 0);
                    _farTerrainShader.LoadHeightMap(_farTerrainTexId);
                    _farTerrainShader.LoadRockTexture(
                        _textureSet.Rock?.TextureID ?? 0);
                    _farTerrainShader.LoadNormalMap(_farTerrainNormalTexId);
                    _farTerrainShader.LoadSdfMap(_featureTexId);
                    _farTerrainShader.LoadTerrainTextures(
                        _textureSet.GroundTextures[0]?.TextureID ?? 0,
                        _textureSet.GroundTextures[1]?.TextureID ?? 0,
                        _textureSet.GroundTextures[2]?.TextureID ?? 0,
                        _textureSet.GroundTextures[3]?.TextureID ?? 0,
                        _textureSet.GroundTextures[4]?.TextureID ?? 0);

                    // ── 공통 파라미터 ────────────────────────────────────
                    _farTerrainShader.LoadTerrainHeights(0, 1700);   // TCS 컬링용 높이 범위
                    _farTerrainShader.LoadModel(Matrix4x4f.Identity);
                    _farTerrainShader.LoadCameraPivot(camera.PivotPosition);
                    _farTerrainShader.LoadHeightThresholds(100, 300, 500, 800, 1200);
                    _farTerrainShader.LoadColorTexCoordScaling(800.0f);

                    _farTerrainShader.LoadFaultTexture(_textureSet.Fault?.TextureID ?? 0);

                    // 근거리 프로그램이 실제로 쓰는 값과 반드시 같게
                    _farTerrainShader.LoadFaultParams(0.0001f, 80f, 0.05f, 0.7f);


                    // ── 테셀레이션 / 컬링 ────────────────────────────────
                    _farTerrainShader.LoadTessParams(TESS_MIN, TESS_MAX, TESS_DIST_MIN, TESS_DIST_MAX);
                    _farTerrainShader.LoadNearRect(_nearRect.x, _nearRect.y, _nearRect.z, _nearRect.w);

                    // ── 리전별 드로우 (LOD는 TCS가 패치 단위로 결정) ────
                    foreach (var region in _farTerrainMesh.VisibleRegions)
                    {
                        _farTerrainShader.LoadRegionOffset(region.X, region.Y);
                        _farTerrainMesh.Render();
                    }
                }
                _farTerrainShader.Unbind();
            }

            // ── 스텐실 정리 ──────────────────────────────────────────
            Gl.StencilMask(0xFF);
            Gl.Disable(EnableCap.StencilTest);

            // ── 카메라 원래값 복원 ───────────────────────────────────
            camera.NEAR = prevNearDistance;
            camera.FAR = prevFarDistance;
            camera.UpdateCameraVectors();
            cameraUBO.UpdateViewProjMatrices(camera.ViewMatrix, camera.ProjectiveMatrix, camera.Position);

            GpuTimerManager.End("FarTerrainShader");
        }

        public void Dispose()
        {
            _farTerrainMesh?.Dispose();
            _farTerrainShader?.Dispose();
        }
    }
}