using Camera3d;
using Common;
using Common.Abstractions;
using Geometry;
using OpenGL;
using System;
using ZetaExt;

namespace Terrain
{
    public class FarTerrainRenderer : IDisposable
    {
        // --------------------------------------------------
        // 테셀레이션 파라미터
        // --------------------------------------------------
        private const float TESS_MIN = 1f;        // 먼 거리 최소 레벨 (패치당 사각형 1개)
        private const float TESS_MAX = 8f;        // 가까운 거리 최대 레벨 (1152m / 8 = 144m 간격)
        private const float TESS_DIST_MIN = 4000f;     // 이 거리 이내는 최대 레벨
        private const float TESS_DIST_MAX = 30000f;    // 이 거리 이상은 최소 레벨

        // --------------------------------------------------
        // 원거리 단일 메시 지형
        // --------------------------------------------------
        uint _farTerrainTexId;
        uint _farTerrainNormalTexId;
        FarTerrainMesh _farTerrainMesh;
        FarTerrainShader _farTerrainShader;
        TerrainTextureSet _textureSet;

        // 근거리 창 컬링 영역 (xy=min, zw=max). min > max 이면 비활성
        Vertex4f _nearRect = new Vertex4f(0, 0, -1, -1);

        int _currentRegionX;
        int _currentRegionY;

        public uint FarTerrainTexId => _farTerrainTexId;
        public uint FarTerrainNormalTexId => _farTerrainNormalTexId;

        public FarTerrainRenderer(TerrainTextureSet textureSet)
        {
            _farTerrainMesh = new FarTerrainMesh();
            _farTerrainMesh.Initialize();
            _farTerrainShader = new FarTerrainShader(StrRes.PROJECT_PATH);
            _textureSet = textureSet;
        }

        /// <summary>근거리 창 영역을 설정한다. 이 영역에 완전히 포함된 원거리 패치는 TCS에서 컬링된다.</summary>
        public void SetNearCullRect(float minX, float minY, float maxX, float maxY)
            => _nearRect = new Vertex4f(minX, minY, maxX, maxY);

        /// <summary>근거리 창 컬링을 끈다. 근거리 지형이 없을 때 구멍이 생기지 않도록 한다.</summary>
        public void DisableNearCull()
            => _nearRect = new Vertex4f(0, 0, -1, -1);

        public void SetFarTerrainTexture(uint farTexId, uint farNormalTexId)
        {
            // 먼 지형 텍스처 아이디를 업데이트한다.
            if (farTexId != 0)
                _farTerrainTexId = farTexId;
            if (farNormalTexId != 0)
                _farTerrainNormalTexId = farNormalTexId;
        }

        public void Update(Camera camera, Polyhedron viewFrustum, int currentRegionX, int currentRegionY)
        {
            _currentRegionX = currentRegionX;
            _currentRegionY = currentRegionY;
            _farTerrainMesh.Update(camera, viewFrustum);
        }

        public void Render(Camera camera, CameraUBO cameraUBO, float prevNearDistance, float prevFarDistance)
        {
            using (PerfTimer.Measure("FarTerrain Render"))
            {
                GpuTimerManager.Begin("FarTerrainShader");

                // 원거리 메시 렌더링을 위해 카메라의 원근 범위를 확장한다.
                camera.NEAR = 50;
                camera.FAR = 100_000;

                // 카메라의 원근 범위만 일시적으로 변경하므로 행렬만 직접 계산한다.
                Matrix4x4f farProj = Matrix4x4F.CreateProjectionMatrix(
                    camera.FOV, camera.AspectRatio, camera.NEAR, camera.FAR);
                Matrix4x4f farView = camera.ViewMatrix;  // View는 그대로
                cameraUBO.UpdateViewProjMatrices(farView, farProj, camera.Position);

                _farTerrainShader.Bind();
                {
                    // ── 텍스처 ──
                    _farTerrainShader.LoadDetailMap(_textureSet.Detail == null ? 0 : _textureSet.Detail.TextureID);
                    _farTerrainShader.LoadHeightMap(_farTerrainTexId);
                    _farTerrainShader.LoadRockTexture(_textureSet.Rock.TextureID);
                    _farTerrainShader.LoadNormalMap(_farTerrainNormalTexId);
                    _farTerrainShader.LoadTerrainTextures(
                        _textureSet.GroundTextures[0].TextureID,
                        _textureSet.GroundTextures[1].TextureID,
                        _textureSet.GroundTextures[2].TextureID,
                        _textureSet.GroundTextures[3].TextureID,
                        _textureSet.GroundTextures[4].TextureID);

                    // ── 공통 파라미터 ──
                    _farTerrainShader.LoadTerrainHeights(0, 1700);   // TCS 컬링용 높이 범위
                    _farTerrainShader.LoadModel(Matrix4x4f.Identity);
                    _farTerrainShader.LoadCameraPivot(camera.PivotPosition);
                    _farTerrainShader.LoadHeightThresholds(100, 300, 500, 800, 1200);
                    _farTerrainShader.LoadColorTexCoordScaling(800.0f);

                    // ── 테셀레이션 / 컬링 ──
                    _farTerrainShader.LoadTessParams(TESS_MIN, TESS_MAX, TESS_DIST_MIN, TESS_DIST_MAX);
                    _farTerrainShader.LoadNearRect(_nearRect.x, _nearRect.y, _nearRect.z, _nearRect.w);

                    // ── 리전별 드로우 (LOD는 TCS가 패치 단위로 결정) ──
                    foreach (var region in _farTerrainMesh.VisibleRegions)
                    {
                        _farTerrainShader.LoadRegionOffset(region.X, region.Y);
                        _farTerrainMesh.Render();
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

        public void Dispose()
        {
            _farTerrainMesh?.Dispose();
            _farTerrainShader?.Dispose();
        }
    }
}