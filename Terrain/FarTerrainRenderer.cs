using Camera3d;
using Common;
using Common.Abstractions;
using Geometry;
using OpenGL;
using System;
using ZetaExt;

namespace Terrain
{
    public class FarTerrainRenderer: IDisposable
    {

        // --------------------------------------------------
        // 원거리 단일 메시 지형
        // --------------------------------------------------
        uint _farTerrainTexId;
        uint _farTerrainNormalTexId;
        FarTerrainMesh _farTerrainMesh;
        FarTerrainShader _farTerrainShader;
        TerrainTextureSet _textureSet;

        int _currentRegionX;
        int _currentRegionY;

        public FarTerrainRenderer(TerrainTextureSet textureSet)
        {
            _farTerrainMesh = new FarTerrainMesh();
            _farTerrainMesh.Initialize();
            _farTerrainShader = new FarTerrainShader(StrRes.PROJECT_PATH);
            _textureSet = textureSet;
        }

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
                camera.NEAR = 50;    // 5km 이상도 렌더링 (실제 지형은 10km 정도지만 여유 있게 설정)
                camera.FAR = 100_000;   // 50km 이상도 렌더링 (실제 지형은 10km 정도지만 여유 있게 설정)

                // Update() 대신 행렬만 직접 계산(왜냐하면 카메라의 원근 범위만 일시적으로 변경하면 되기 때문)
                Matrix4x4f farProj = Matrix4x4F.CreateProjectionMatrix(
                    camera.FOV, camera.AspectRatio, camera.NEAR, camera.FAR);
                Matrix4x4f farView = camera.ViewMatrix;  // View는 그대로
                cameraUBO.UpdateViewProjMatrices(farView, farProj, camera.Position);
                _farTerrainShader.Bind();
                {
                    _farTerrainShader.LoadDetailMap(_textureSet.Detail == null ? 0 : _textureSet.Detail.TextureID);
                    _farTerrainShader.LoadHeightMap(_farTerrainTexId);
                    _farTerrainShader.LoadRockTexture(_textureSet.Rock.TextureID);
                    _farTerrainShader.LoadNormalMap(_farTerrainNormalTexId);
                    _farTerrainShader.LoadTerrainHeights(0, 1700);
                    _farTerrainShader.LoadModel(Matrix4x4f.Identity);
                    _farTerrainShader.LoadCameraPivot(camera.PivotPosition);
                    _farTerrainShader.LoadTerrainTextures(
                        _textureSet.GroundTextures[0].TextureID,
                         _textureSet.GroundTextures[1].TextureID,
                         _textureSet.GroundTextures[2].TextureID,
                         _textureSet.GroundTextures[3].TextureID,
                         _textureSet.GroundTextures[4].TextureID);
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

        public void Dispose()
        {
            _farTerrainMesh?.Dispose();
            _farTerrainShader?.Dispose();
        }
    }
}
