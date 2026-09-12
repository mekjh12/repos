using Common;
using Common.Abstractions;
using Model3d;
using OpenGL;
using System;

namespace Terrain
{
    public partial class TerrainRenderer
    {
        // --------------------------------------------------
        // 디버그
        // --------------------------------------------------
        TileGridDebugShader _tileGridDebugShader;
        int[] _cellColorScratch = new int[256];
        private uint _debugQuadVao = 0;

        public bool ShowNormals { get; set; } = false;
        public float NormalLength { get; set; } = 0.3f;


        private void zDEBUG_RenderLowRegionAABB(Camera camera)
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


        private void zDEBUG_RenderTerrainNormals()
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
            zDEBUG_DrawNormalTile(cx, cy);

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
        public void zDEBUG_RenderShadowMap(Vertex3f sunDirection, float heightScale = 200.0f, bool isClearBuffer = false)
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

        private void zDEBUG_DrawNormalTile(int cx, int cy)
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
        public void zDEBUG_RenderTerrainNormals(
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

        /// <summary>
        /// GPU 컬링 결과를 타일 격자로 시각화합니다. (디버그용)
        /// GPU 모드에서 RenderTileGrid 대신 호출합니다.
        ///
        /// 색상 규칙:
        ///   회색(0)   : 후보 없음 (순회 범위 밖)
        ///   노랑(7)   : GPU 후보 고해상도 (컬링 전)
        ///   주황(8)   : GPU 후보 저해상도 (컬링 전)
        ///   하늘(1)   : GPU 컬링 통과 고해상도
        ///   초록(2)   : GPU 컬링 통과 저해상도
        /// </summary>
        private void zDEBUG_RenderGpuCulledTileGrid(int w, int h)
        {
            if (_gpuCuller == null) return;

            int originX = _streamingManager.CurrentTileX;
            int originY = _streamingManager.CurrentTileY;
            int n = _streamingManager.LowTileRadius * 2 + 1;

            float size = 0.1f;
            float cellPx = w * size / n;
            float widthPx = cellPx * n;
            float halfWidthPx = widthPx / 2;
            float startX = w * 0.5f - halfWidthPx;
            float startY = h * 0.5f - halfWidthPx;

            if (_cellColorScratch == null || _cellColorScratch.Length < n * n)
                _cellColorScratch = new int[n * n];

            int totalCells = n * n;

            // ── 0단계: 전체 초기화 ────────────────────────────────────────
            for (int i = 0; i < totalCells; i++)
                _cellColorScratch[i] = 0;

            // ── 1단계: 순회 후보 전체를 "컬링 전" 색으로 표시 ─────────────
            // 고해상도 후보 (색 5 = 노랑)
            for (int i = 0; i < _travHighTileCount; i++)
            {
                ref TerrainTileCoord c = ref _travHighTileCoords[i];
                int flat = ToFlat(c.x, c.y, originX, originY, n);
                if (flat >= 0 && flat < totalCells)
                {
                    if (!_streamingManager.IsTileReady(c.x, c.y))
                    {
                        _cellColorScratch[flat] = 15;
                    }
                    else
                    {
                        _cellColorScratch[flat] = 13;
                    }
                }
            }

            // 저해상도 후보 (색 2 = 주황)
            for (int typeIdx = 0; typeIdx < 5; typeIdx++)
            {
                int count = _travLowTileCounts[typeIdx];
                for (int i = 0; i < count; i++)
                {
                    ref TerrainTileCoord c = ref _travLowTileCoords[typeIdx][i];
                    int flat = ToFlat(c.x, c.y, originX, originY, n);
                    if (flat >= 0 && flat < totalCells)
                    {
                        if (!_streamingManager.IsTileReady(c.x, c.y))
                        {
                            _cellColorScratch[flat] = 15;
                        }
                        else
                        {
                            _cellColorScratch[flat] = 13;
                        }
                    }
                }
            }

            // ── 2단계: GPU readback → 통과 타일 덮어쓰기 ─────────────────
            // GPU 인덱스 배열 레이아웃:
            //   [0  ~ highCount-1] : 고해상도 타일 (_travHighTileCoords 순서)
            //   [highCount ~ ...]  : 저해상도 타일 (_travLowTileCoords 타입0~4 순서)
            int visibleCount = _gpuCuller._zDEBUG_ReadBackVisibleIndices(out uint[] visibleIndices);

            for (int vi = 0; vi < visibleCount; vi++)
            {
                int gpuIdx = (int)visibleIndices[vi];
                bool isHigh = gpuIdx < _travHighTileCount;
                TerrainTileCoord coord = _gpuUploadedTiles[gpuIdx];
                int flat = ToFlat(coord.x, coord.y, originX, originY, n);
                if (flat >= 0 && flat < totalCells) _cellColorScratch[flat] = isHigh ? 14 : 14; // 하늘/초록
            }

            // ── 3단계: 셰이더로 격자 렌더링 ──────────────────────────────
            _tileGridDebugShader.Bind();
            _tileGridDebugShader.LoadGrid(startX, startY, n * cellPx, n * cellPx, n);
            _tileGridDebugShader.LoadCellColors(_cellColorScratch, totalCells);

            Gl.Disable(EnableCap.DepthTest);
            Gl.Enable(EnableCap.Blend);
            Gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

            Gl.BindVertexArray(_debugQuadVao);
            Gl.DrawElements(PrimitiveType.Triangles, 6,
                DrawElementsType.UnsignedInt, IntPtr.Zero);
            Gl.BindVertexArray(0);

            Gl.Disable(EnableCap.Blend);
            Gl.Enable(EnableCap.DepthTest);

            _tileGridDebugShader.Unbind();
        }

        /// <summary>
        /// 저해상도 타일의 선형 인덱스(타입 0~4 연결 순서)를
        /// TerrainTileCoord로 변환합니다.
        /// UpdateTileTravCoords()가 먼저 실행된 상태여야 합니다.
        /// </summary>
        private TerrainTileCoord ResolveLowTileCoord(int lowLinear)
        {
            for (int typeIdx = 0; typeIdx < 5; typeIdx++)
            {
                int count = _travLowTileCounts[typeIdx];
                if (lowLinear < count)
                    return _travLowTileCoords[typeIdx][lowLinear];
                lowLinear -= count;
            }

            // 범위 초과 시 빈 좌표 반환 (이론상 도달 불가)
            return default;
        }

        /// <summary>
        /// 타일 좌표를 격자로 시각화합니다. (디버그용)
        /// </summary>
        private void RenderTileGrid(int w, int h)
        {
            int originX = _streamingManager.CurrentTileX;
            int originY = _streamingManager.CurrentTileY;
            int n = _streamingManager.LowTileRadius * 2 + 1;

            float size = 0.1f;
            float cellPx = w * size / n;
            float widthPx = cellPx * n;
            float halfWidthPx = widthPx / 2;
            float startX = w * 0.5f - halfWidthPx;
            float startY = h * 0.5f - halfWidthPx;

            if (_cellColorScratch == null)
                _cellColorScratch = new int[256];

            int totalCells = n * n;
            for (int i = 0; i < totalCells; i++)
                _cellColorScratch[i] = 0;

            // ── 1단계: 후보 전체를 "컬링 제거" 색으로 먼저 채움 ──────────
            for (int i = 0; i < _travHighTileCount; i++)
            {
                ref TerrainTileCoord c = ref _travHighTileCoords[i];
                int flat = ToFlat(c.x, c.y, originX, originY, n);
                if (flat >= 0 && flat < totalCells)
                    _cellColorScratch[flat] = 7; // 고해상도 컬링 제거
            }

            for (int typeIdx = 0; typeIdx < 5; typeIdx++)
            {
                int count = _travLowTileCounts[typeIdx];
                for (int i = 0; i < count; i++)
                {
                    ref TerrainTileCoord c = ref _travLowTileCoords[typeIdx][i];
                    int flat = ToFlat(c.x, c.y, originX, originY, n);
                    if (flat >= 0 && flat < totalCells)
                        _cellColorScratch[flat] = typeIdx + 8; // 저해상도 타입별 컬링 제거
                }
            }

            // ── 2단계: 컬링 통과한 것을 덮어씀 ─────────────────────────
            for (int i = 0; i < _renderHighTileCount; i++)
            {
                ref TerrainTileCoord c = ref _renderHighCoords[i];
                int flat = ToFlat(c.x, c.y, originX, originY, n);
                if (flat >= 0 && flat < totalCells)
                    _cellColorScratch[flat] = 1; // 고해상도 통과
            }

            for (int typeIdx = 0; typeIdx < 5; typeIdx++)
            {
                int count = _renderLowTileCounts[typeIdx];
                for (int i = 0; i < count; i++)
                {
                    ref TerrainTileCoord c = ref _renderLowCoords[typeIdx][i];
                    int flat = ToFlat(c.x, c.y, originX, originY, n);
                    if (flat >= 0 && flat < totalCells)
                        _cellColorScratch[flat] = typeIdx + 2; // 저해상도 타입별 통과
                }
            }

            _tileGridDebugShader.Bind();
            _tileGridDebugShader.LoadGrid(startX, startY, n * cellPx, n * cellPx, n);
            _tileGridDebugShader.LoadCellColors(_cellColorScratch, totalCells);

            Gl.Disable(EnableCap.DepthTest);
            Gl.Enable(EnableCap.Blend);
            Gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

            Gl.BindVertexArray(_debugQuadVao);
            Gl.DrawElements(PrimitiveType.Triangles, 6,
                DrawElementsType.UnsignedInt, IntPtr.Zero);
            Gl.BindVertexArray(0);

            Gl.Disable(EnableCap.Blend);
            Gl.Enable(EnableCap.DepthTest);

            _tileGridDebugShader.Unbind();
        }

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static int ToFlat(int cx, int cy, int originX, int originY, int n)
        {
            int col = cx - (originX - n / 2);
            int row = cy - (originY - n / 2);
            return row * n + col;
        }

    }
}
