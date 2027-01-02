using Camera3d;
using Common;
using Common.Abstractions;
using Geometry;
using OpenGL;
using System;
using System.Diagnostics;
using Terrain.Loader2;
using Terrain.Streamer;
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
        private readonly FarTerrainMesh _farTerrainMesh;
        private readonly TerrainFarShader _farTerrainShader;
        private readonly BindlessTerrainTextures _bindlessTerrainTextures;

        // 근거리 창 컬링 영역 (xy=min, zw=max). min > max 이면 비활성
        private Vertex4f _nearRect = new Vertex4f(0, 0, -1, -1);

        private int _currentRegionX;
        private int _currentRegionY;

        /// <summary>길의 폭의 절반 (m): 고속도로, 큰길, 작은 길</summary>
        public Vertex3f RoadHalfWidths { get; set; } = new Vertex3f(20.0f, 10.3f, 6.5f);

        /// <summary>길이 한 픽셀보다 좁을 때 남기는 가장 옅은 정도 (1 = 늘 짙게)</summary>
        public float RoadInkMin { get; set; } = 1.0f;

        public FarTerrainRenderer(BindlessTerrainTextures bindlessTerrainTextures)
        {
            _bindlessTerrainTextures = bindlessTerrainTextures;
            _farTerrainMesh = new FarTerrainMesh();
            _farTerrainMesh.Initialize();
            _farTerrainShader = new TerrainFarShader(StrRes.PROJECT_PATH);
        }

        /// <summary>근거리 창 영역을 설정한다. 이 영역에 완전히 포함된 원거리 패치는 TCS에서 컬링된다.</summary>
        public void SetNearCullRect(float minX, float minY, float maxX, float maxY)
            => _nearRect = new Vertex4f(minX, minY, maxX, maxY);

        /// <summary>근거리 창 컬링을 끈다. 근거리 지형이 없을 때 구멍이 생기지 않도록 한다.</summary>
        public void DisableNearCull()
            => _nearRect = new Vertex4f(0, 0, -1, -1);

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

        public void Render(Camera camera, CameraUBO cameraUBO, TerrainStreamingManager2 streamer,
            float prevNearDistance, float prevFarDistance)
        {
            using (PerfTimer.Measure("FarTerrain Render"))
            {
                GpuTimerManager.Begin("FarTerrainShader");

                // 원거리 메시 렌더링을 위해 카메라의 원근 범위를 확장한다.
                camera.NEAR = 500;
                camera.FAR = 200_000;
                Matrix4x4f farProj = Matrix4x4F.CreateProjectionMatrix(camera.FOV, camera.AspectRatio, camera.NEAR, camera.FAR);
                cameraUBO.UpdateViewProjMatrices(camera.ViewMatrix, farProj, camera.Position, camera.Time);

                _farTerrainShader.Bind();
                {
                    _bindlessTerrainTextures.BindUBO();

                    // ── 텍스처 ──────────────────────────────────────────
                    _farTerrainShader.LoadHeightHandle(_bindlessTerrainTextures.GetOrCreateHandle(streamer.FarTerrainTextureId));
                    _farTerrainShader.LoadHeightMinHandle(_bindlessTerrainTextures.GetOrCreateHandle(streamer.FarTerrainMinTextureId));
                    _farTerrainShader.LoadNormalHandle(_bindlessTerrainTextures.GetOrCreateHandle(streamer.FarTerrainNormalTextureId));
                    _farTerrainShader.LoadSdfHandle(_bindlessTerrainTextures.GetOrCreateHandle(streamer.FarTerrainFeatureTextureId));

                    _farTerrainShader.LoadRoadWidths(RoadHalfWidths, RoadInkMin);

                    // ── 공통 파라미터 ────────────────────────────────────
                    _farTerrainShader.LoadModel(Matrix4x4f.Identity);
                    _farTerrainShader.LoadCameraPivot(camera.PivotPosition);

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
            cameraUBO.UpdateViewProjMatrices(camera.ViewMatrix, camera.ProjectiveMatrix, camera.Position, camera.Time);

            GpuTimerManager.End("FarTerrainShader");
        }

        public void Dispose()
        {
            _farTerrainMesh?.Dispose();
            _farTerrainShader?.Dispose();
        }
    }
}