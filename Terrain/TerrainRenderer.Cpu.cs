using Common.Abstractions;
using Common;
using OpenGL;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Geometry;
using Occlusion;

namespace Terrain
{
    public partial class TerrainRenderer
    {
        
        /// <summary>
        /// 저해상도 타일의 VAO 타입 인덱스를 반환한다.
        /// 타입 1(+X 인접), 2(+Y 인접), 3(-X 인접), 4(-Y 인접), 0(외곽)
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static int GetLowTileType(int dx, int dy, int absX, int absY)
        {
            if (absX == 2 && absY <= 1) return dx > 0 ? 1 : 3;
            if (absY == 2 && absX <= 1) return dy > 0 ? 2 : 4;
            return 0;
        }

        /// <summary>
        /// 렌더링할 타일의 월드 위치를 월드 행렬에 설정한다.
        /// </summary>
        public void BuildTileWorldMatrix(int coordX, int coordY)
        {
            const float WORLD_POSITION_OFFSET = Constants.TERRAIN_TILE_SIZE / 2.0f;
            const int TILE_SIZE = Constants.TERRAIN_TILE_SIZE;

            _worldMatrix[3, 0] = coordX * TILE_SIZE + WORLD_POSITION_OFFSET;
            _worldMatrix[3, 1] = coordY * TILE_SIZE + WORLD_POSITION_OFFSET;
        }

        /// <summary>
        /// 타일의 AABB가 뷰 프러스텀 안에 있는지 검사한다.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private bool IsTileVisible(int cx, int cy, Plane[] frustumPlanes)
        {
            if (frustumPlanes == null) return true;

            AABB3f? aabb = _streamingManager.GetTileAABB(cx, cy);
            if (aabb == null) return true;

            return ((AABB3f)aabb).Visible(frustumPlanes);
        }

        /// <summary>
        /// 후보 리스트에서 프러스텀/HiZ 컬링을 적용하여 렌더링 리스트를 갱신한다.
        /// </summary>
        private void ApplyCulling(Matrix4x4f vp, Matrix4x4f view, Polyhedron viewFrustum, HierarchyZBuffer hiZBuffer)
        {
            Plane[] frustumPlanes = viewFrustum?.Planes;

            _renderTileDict.Clear();

            _renderHighTileCount = 0;
            for (int i = 0; i < _travHighTileCount; i++)
            {
                ref TerrainTileCoord coord = ref _travHighTileCoords[i];
                AABB3f? aabb = _streamingManager.GetTileAABB(coord.x, coord.y);

                if (!IsTileVisible(coord.x, coord.y, frustumPlanes)) continue;

                _renderHighCoords[_renderHighTileCount] = coord;
                _renderHighTileCount++;

                _renderTileDict[PackTileKey(coord.x, coord.y)] = true;
            }

            int frustumCulled = 0;
            int hizCulled = 0;

            for (int typeIdx = 0; typeIdx < 5; typeIdx++)
                _renderLowTileCounts[typeIdx] = 0;

            for (int typeIdx = 0; typeIdx < 5; typeIdx++)
            {
                int count = _travLowTileCounts[typeIdx];

                for (int i = 0; i < count; i++)
                {
                    ref TerrainTileCoord coord = ref _travLowTileCoords[typeIdx][i];
                    AABB3f? aabb = _streamingManager.GetTileAABB(coord.x, coord.y);

                    _streamingManager.SetTileAABBColor(coord.x, coord.y, new Vertex4f(1, 1, 0, 1));

                    if (!IsTileVisible(coord.x, coord.y, frustumPlanes))
                    {
                        _streamingManager.SetTileAABBColor(coord.x, coord.y, new Vertex4f(0, 1, 0, 1));
                        frustumCulled++;
                        continue;
                    }

                    if (hiZBuffer != null)
                    {
                        if (aabb != null && !hiZBuffer.TestVisibility(vp, view, (AABB3f)aabb))
                        {
                            _streamingManager.SetTileAABBColor(coord.x, coord.y, new Vertex4f(1, 0, 0, 1));
                            hizCulled++;
                            continue;
                        }
                    }

                    ref TerrainTileCoord r = ref _renderLowCoords[typeIdx][_renderLowTileCounts[typeIdx]++];
                    r = coord;

                    _renderTileDict[PackTileKey(coord.x, coord.y)] = true;
                }
            }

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

        private void DrawTerrainTile(bool isHighRes, int cx, int cy, int count)
        {
            _heightMapTextureId = _streamingManager.GetTileTexture(cx, cy);
            _normalMapTextureId = _streamingManager.GetTileNormalTexture(cx, cy, out bool isNormalHighRes);
            _featureMapTextureId = _streamingManager.GetTileFeatureTexture(cx, cy);

            BuildTileWorldMatrix(cx, cy);
            _shader.LoadModelMatrix(_worldMatrix);

            _shader.LoadUseHighRes(isHighRes);
            _shader.LoadHeightMapTexture(_heightMapTextureId);
            _shader.LoadNormalMap(_normalMapTextureId);
            _shader.LoadFeatureMap(_featureMapTextureId);

            _shader.LoadAdjacentHeightMaps(_streamingManager.GetAdjTileTextures(cx, cy));
            _shader.LoadRiverRoadMap(_textureSet.River.TextureID);

            Gl.DrawElements(PrimitiveType.Patches, count, DrawElementsType.UnsignedInt, IntPtr.Zero);
        }

        /// <summary>
        /// GPU/CPU 컬링 공통 셰이더 유니폼을 설정합니다.
        /// </summary>
        private void LoadTerrainCommonUniforms(bool isClipPlane)
        {
            _shader.LoadTime(_time);
            _shader.LoadClipPlane(isClipPlane ? _clipPlane : new Vertex4f(0, 0, 1, 1e10f));
            _shader.LoadDetailMap(_textureSet.Detail == null ? 0 : _textureSet.Detail.TextureID);
            _shader.LoadTerrainTextures(
                _textureSet.GroundTextures[0].TextureID, _textureSet.GroundTextures[1].TextureID,
                _textureSet.GroundTextures[2].TextureID, _textureSet.GroundTextures[3].TextureID,
                _textureSet.GroundTextures[4].TextureID);
            _shader.LoadMossRockTexture(_textureSet.MossRock.TextureID);
            _shader.LoadRoadTexture(_textureSet.Road.TextureID);
            _shader.LoadRockTexture(_textureSet.Rock.TextureID);
            _shader.LoadFaultMap(_textureSet.Fault.TextureID);
            _shader.LoadFaultParameters(_faultScale, _displacement, _zoneWidth, _intensity);
            _shader.LoadIsDetailMap(true);
            _shader.LoadColorTexCoordScaling(Constants.TERRAIN_VERTICAL_SCALE);
            _shader.LoadBlendFactor(0.0f);
            _shader.LoadNormalMatrix(Matrix3x3f.Identity);
            _shader.LoadHeightThresholds(100, 300, 500, 800, 1200);
        }

        public void RenderTerrainCpu(Camera camera, Matrix4x4f vp, Matrix4x4f view, bool isClipPlane = false)
        {
            _shader.Bind();
            LoadTerrainCommonUniforms(isClipPlane);
            Gl.PatchParameter(PatchParameterName.PatchVertices, 4);

            // ── 고해상도 타일 ──
            Gl.BindVertexArray(_vao);
            Gl.EnableVertexAttribArray(0);
            Gl.EnableVertexAttribArray(1);
            Gl.EnableVertexAttribArray(2);
            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, _ibo);

            for (int i = 0; i < _renderHighTileCount; i++)
            {
                ref TerrainTileCoord coord = ref _renderHighCoords[i];
                AABB3f aabb = _streamingManager.GetTileAABB(coord.x, coord.y);
                _shader.LoadTileAABBInfo(aabb.Min.z, aabb.Max.z);
                DrawTerrainTile(isHighRes: true, coord.x, coord.y, _count);
            }

            // ── 저해상도 타일 ──
            for (int typeIdx = 0; typeIdx < 5; typeIdx++)
            {
                int tileCount = _renderLowTileCounts[typeIdx];
                if (tileCount == 0) continue;

                Gl.BindVertexArray(_vao1[typeIdx]);
                Gl.EnableVertexAttribArray(0);
                Gl.EnableVertexAttribArray(1);
                Gl.EnableVertexAttribArray(2);
                Gl.BindBuffer(BufferTarget.ElementArrayBuffer, _ibo1[typeIdx]);

                for (int i = 0; i < tileCount; i++)
                {
                    ref TerrainTileCoord coord = ref _renderLowCoords[typeIdx][i];
                    AABB3f aabb = _streamingManager.GetTileAABB(coord.x, coord.y);
                    _shader.LoadTileAABBInfo(aabb.Min.z, aabb.Max.z);
                    DrawTerrainTile(isHighRes: false, coord.x, coord.y, _count1[typeIdx]);
                }
            }

            // ── 정리 ──
            Gl.DisableVertexAttribArray(2);
            Gl.DisableVertexAttribArray(1);
            Gl.DisableVertexAttribArray(0);
            Gl.BindVertexArray(0);
            _shader.Unbind();

            _clipPlane = new Vertex4f(0, 0, 1, 1e10f);
            if (IsDebugMode) RenderTileGrid(camera.Width, camera.Height);
        }

    }
}
