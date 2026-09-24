using Common;
using Common.Abstractions;
using Model3d;
using OpenGL;
using System;

namespace Terrain
{
    public partial class TerrainRenderer : IDebugable
    {
        // --------------------------------------------------
        // 디버그
        // --------------------------------------------------
        TileGridDebugShader _tileGridDebugShader;
        int[] _cellColorScratch = new int[256];
        private uint _debugQuadVao = 0;

        public bool ShowNormals { get; set; } = false;
        public float NormalLength { get; set; } = 0.3f;


        public void InitializeDebug()
        {
            _debugQuadVao = CreateFullscreenQuadVao();
        }

        /// <summary>
        ///   0 = 체커보드        : 테셀레이션 UV 확인<br/>
        ///   1 = 패치 거칠기     : TCS subPatchCurvature<br/>
        ///   2 = 법선맵 원본 RGB : 마젠타면 핸들 미장착<br/>
        ///   3 = 법선맵 디코딩   : 평지가 푸르면(+Z) 정상<br/>
        ///   4 = 피처맵 디코딩   : 강=파랑, 도로=종류별 색<br/>
        ///   5 = 타일 인덱스     : 타일 경계 확인<br/>
        ///   6 = Lit            : 실제 법선 + 중간 회색 → 디퍼드 라이팅 검증<br/>
        ///   7 = Normal         : 실제 지형 렌더링 (기본값)<br/>
        /// </summary>
        /// <param name="setMode"></param>
        public void NextDebugMode(int setMode = -1)
        {
            int mode = ((((int)_gpuCuller.DebugMode) + 1) % 8);
            //   0 = 체커보드        : 테셀레이션 UV 확인
            //   1 = 패치 거칠기     : TCS subPatchCurvature
            //   2 = 법선맵 원본 RGB : 마젠타면 핸들 미장착
            //   3 = 법선맵 디코딩   : 평지가 푸르면(+Z) 정상
            //   4 = 피처맵 디코딩   : 강=파랑, 도로=종류별 색
            //   5 = 타일 인덱스     : 타일 경계 확인
            //   6 = Lit            : 실제 법선 + 중간 회색 → 디퍼드 라이팅 검증
            //   7 = Normal         : 실제 지형 렌더링 (기본값)

            if (setMode == 0) mode = ((int)_gpuCuller.DebugMode != 7) ? 7 : setMode;
            if (setMode == 1) mode = ((int)_gpuCuller.DebugMode != 7) ? 7 : setMode;
            if (setMode == 2) mode = ((int)_gpuCuller.DebugMode != 7) ? 7 : setMode;
            if (setMode == 3) mode = ((int)_gpuCuller.DebugMode != 7) ? 7 : setMode;
            if (setMode == 4) mode = ((int)_gpuCuller.DebugMode != 7) ? 7 : setMode;
            if (setMode == 5) mode = ((int)_gpuCuller.DebugMode != 7) ? 7 : setMode;
            if (setMode == 6) mode = ((int)_gpuCuller.DebugMode != 7) ? 7 : setMode;

            if (mode == 0) Console.WriteLine("체커보드        : 테셀레이션 UV 확인");
            if (mode == 1) Console.WriteLine("패치 거칠기     : TCS subPatchCurvature");
            if (mode == 2) Console.WriteLine("법선맵 원본 RGB : 마젠타면 핸들 미장착");
            if (mode == 3) Console.WriteLine("법선맵 디코딩   : 평지가 푸르면(+Z) 정상");
            if (mode == 4) Console.WriteLine("피처맵 디코딩   : 강=파랑, 도로=종류별 색");
            if (mode == 5) Console.WriteLine("타일 인덱스     : 타일 경계 확인");
            if (mode == 6) Console.WriteLine("Lit            : 실제 법선 + 중간 회색 → 디퍼드 라이팅 검증");
            if (mode == 7) Console.WriteLine("Normal         : 실제 지형 렌더링 (기본값)");
            _gpuCuller.DebugMode = (TerrainRenderShader.DebugMode)mode;
        }

        private uint CreateFullscreenQuadVao()
        {
            // NDC 좌표 (-1~1) 풀스크린 쿼드
            // position(xy) + texCoord(uv)
            float[] vertices = {
                // position      // texCoord
                -1f, -1f,        0f, 0f,   // 좌하단
                 1f, -1f,        1f, 0f,   // 우하단
                 1f,  1f,        1f, 1f,   // 우상단
                -1f,  1f,        0f, 1f,   // 좌상단
            };

            uint[] indices = { 0, 1, 2, 2, 3, 0 };

            uint vao, vbo, ibo;
            vao = Gl.GenVertexArray();
            vbo = Gl.GenBuffer();
            ibo = Gl.GenBuffer();

            Gl.BindVertexArray(vao);

            // VBO
            Gl.BindBuffer(BufferTarget.ArrayBuffer, vbo);
            Gl.BufferData(BufferTarget.ArrayBuffer,
                (uint)(vertices.Length * sizeof(float)),
                vertices, BufferUsage.StaticDraw);

            // IBO
            Gl.BindBuffer(BufferTarget.ElementArrayBuffer, ibo);
            Gl.BufferData(BufferTarget.ElementArrayBuffer,
                (uint)(indices.Length * sizeof(uint)),
                indices, BufferUsage.StaticDraw);

            // layout(location = 0) position : vec2
            Gl.EnableVertexAttribArray(0);
            Gl.VertexAttribPointer(0, 2, VertexAttribType.Float, false,
                4 * sizeof(float), IntPtr.Zero);

            // layout(location = 1) texCoord : vec2
            Gl.EnableVertexAttribArray(1);
            Gl.VertexAttribPointer(1, 2, VertexAttribType.Float, false,
                4 * sizeof(float), (IntPtr)(2 * sizeof(float)));

            Gl.BindVertexArray(0);
            return vao;
        }

        private void zDEBUG_RenderLowRegionAABB(Camera camera)
        {
            int[] prevPolygonMode = new int[2];
            Gl.GetInteger(GetPName.PolygonMode, 0, out prevPolygonMode[0]);
            Gl.GetInteger(GetPName.PolygonMode, 1, out prevPolygonMode[1]);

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
        public void zDEBUG_RenderShadowMap(Vertex3f sunDirection, float heightScale = 200.0f, bool isClearBuffer = false)
        {
            Vertex3f terrainCenter = new Vertex3f(0, 0, 0);
            float terrainSize = 1024.0f;
            _shadowmap.Update(sunDirection, terrainCenter, terrainSize);

            _shadowmap.Bind();

            if (isClearBuffer) _shadowmap.Clear();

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
            float heightScale = 200.0f)
        {
            if (terrainEntity is null) return;
            if (terrainEntity.Model == null) return;

            Gl.Disable(EnableCap.CullFace);

            normalShader.Bind();

            normalShader.LoadHeightScale(heightScale);
            normalShader.LoadNormalLength(normalLength);

            foreach (RawModel3d rawModel in terrainEntity.Model)
            {
                Gl.BindVertexArray(rawModel.VAO);
                Gl.EnableVertexAttribArray(0);
                Gl.EnableVertexAttribArray(1);

                TexturedModel modelTextured = rawModel as TexturedModel;

                normalShader.SetInt("gHeightMap", 0);
                Gl.ActiveTexture(TextureUnit.Texture0);
                Gl.BindTexture(TextureTarget.Texture2d, modelTextured.Texture.TextureID);
                Gl.TexParameteri(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, Gl.LINEAR);
                Gl.TexParameteri(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, Gl.LINEAR);
                Gl.TexParameteri(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, Gl.CLAMP_TO_EDGE);
                Gl.TexParameteri(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, Gl.CLAMP_TO_EDGE);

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

        // ── 디버그 리드백 캐시 ────────────────────────────────────
        // GPU readback 은 파이프라인 동기화 스톨을 유발하므로
        // 매 프레임이 아니라 N프레임에 1회만 수행하고 결과를 재사용한다.
        private int _debugReadbackFrame = 0;
        private const int DEBUG_READBACK_INTERVAL = 10;
        private uint[] _cachedVisibleIndices;
        private int _cachedVisibleCount = 0;

        /// <summary>
        /// GPU 컬링 결과를 타일 격자로 시각화합니다. (디버그용)
        /// </summary>
        public void zDEBUG_RenderGpuCulledTileGrid(int w, int h)
        {
            if (_gpuCuller == null) return;

            int originX = _streamingManager.CurrentTileX;
            int originY = _streamingManager.CurrentTileY;
            int n = _streamingManager.LowTileRadius * 2 + 1;

            if (_cellColorScratch == null || _cellColorScratch.Length < n * n)
                _cellColorScratch = new int[n * n];

            int totalCells = n * n;

            // ── 0단계: 전체 초기화 ──
            Array.Clear(_cellColorScratch, 0, totalCells);

            // ── 1단계: 순회 후보 전체를 "컬링 전" 색으로 표시 ──
            for (int i = 0; i < _travHighTileCount; i++)
            {
                ref TerrainTileCoord c = ref _travHighTileCoords[i];
                int flat = ToFlat(c.x, c.y, originX, originY, n);
                if (flat >= 0 && flat < totalCells)
                {
                    _cellColorScratch[flat] = !_streamingManager.IsTileReady(c.x, c.y) ? 15 : 13;
                }
            }

            for (int typeIdx = 0; typeIdx < 5; typeIdx++)
            {
                int count = _travLowTileCounts[typeIdx];
                for (int i = 0; i < count; i++)
                {
                    ref TerrainTileCoord c = ref _travLowTileCoords[typeIdx][i];
                    int flat = ToFlat(c.x, c.y, originX, originY, n);
                    if (flat >= 0 && flat < totalCells)
                    {
                        _cellColorScratch[flat] = !_streamingManager.IsTileReady(c.x, c.y) ? 15 : 13;
                    }
                }
            }

            // ── 2단계: GPU readback → 통과 타일 덮어쓰기 ──
            // 리드백은 N프레임마다 1회만. 나머지 프레임은 캐시를 재사용한다.
            if (++_debugReadbackFrame >= DEBUG_READBACK_INTERVAL)
            {
                _debugReadbackFrame = 0;
                _cachedVisibleCount = _gpuCuller._zDEBUG_ReadBackVisibleIndices(out _cachedVisibleIndices);
            }

            if (_cachedVisibleIndices != null && _gpuUploadedTiles != null)
            {
                for (int vi = 0; vi < _cachedVisibleCount; vi++)
                {
                    int gpuIdx = (int)_cachedVisibleIndices[vi];

                    // 타일 이동 직후 캐시가 이전 인덱스를 가리킬 수 있으므로 방어
                    if (!_gpuUploadedTiles.TryGetValue(gpuIdx, out TerrainTileCoord coord)) continue;

                    int flat = ToFlat(coord.x, coord.y, originX, originY, n);
                    if (flat >= 0 && flat < totalCells) _cellColorScratch[flat] = 14;
                }
            }

            // ── 3단계: 셰이더로 격자 렌더링 ──
            float size = 0.05f;
            float cellPx = w * size / n;
            float widthPx = cellPx * n;
            float halfWidthPx = widthPx / 2;
            float startX = w * 0.94f - halfWidthPx;
            float startY = h * 0.94f - halfWidthPx;

            _tileGridDebugShader.Bind();
            _tileGridDebugShader.LoadGrid(startX, startY, n * cellPx, n * cellPx, n);
            _tileGridDebugShader.LoadCellColors(_cellColorScratch, totalCells);

            Gl.Disable(EnableCap.DepthTest);
            Gl.Enable(EnableCap.Blend);
            Gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

            Gl.BindVertexArray(_debugQuadVao);
            Gl.DrawElements(PrimitiveType.Triangles, 6, DrawElementsType.UnsignedInt, IntPtr.Zero);
            Gl.BindVertexArray(0);

            Gl.Disable(EnableCap.Blend);
            Gl.Enable(EnableCap.DepthTest);

            _tileGridDebugShader.Unbind();
        }

        /// <summary>
        /// 저해상도 타일의 선형 인덱스를 TerrainTileCoord로 변환합니다.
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

            // ── 1단계: 후보 전체를 "컬링 제거" 색으로 먼저 채움 ──
            for (int i = 0; i < _travHighTileCount; i++)
            {
                ref TerrainTileCoord c = ref _travHighTileCoords[i];
                int flat = ToFlat(c.x, c.y, originX, originY, n);
                if (flat >= 0 && flat < totalCells)
                    _cellColorScratch[flat] = 7;
            }

            for (int typeIdx = 0; typeIdx < 5; typeIdx++)
            {
                int count = _travLowTileCounts[typeIdx];
                for (int i = 0; i < count; i++)
                {
                    ref TerrainTileCoord c = ref _travLowTileCoords[typeIdx][i];
                    int flat = ToFlat(c.x, c.y, originX, originY, n);
                    if (flat >= 0 && flat < totalCells)
                        _cellColorScratch[flat] = typeIdx + 8;
                }
            }

            // ── 2단계: 컬링 통과한 것을 덮어씀 ──
            for (int i = 0; i < _renderHighTileCount; i++)
            {
                ref TerrainTileCoord c = ref _renderHighCoords[i];
                int flat = ToFlat(c.x, c.y, originX, originY, n);
                if (flat >= 0 && flat < totalCells)
                    _cellColorScratch[flat] = 1;
            }

            for (int typeIdx = 0; typeIdx < 5; typeIdx++)
            {
                int count = _renderLowTileCounts[typeIdx];
                for (int i = 0; i < count; i++)
                {
                    ref TerrainTileCoord c = ref _renderLowCoords[typeIdx][i];
                    int flat = ToFlat(c.x, c.y, originX, originY, n);
                    if (flat >= 0 && flat < totalCells)
                        _cellColorScratch[flat] = typeIdx + 2;
                }
            }

            _tileGridDebugShader.Bind();
            _tileGridDebugShader.LoadGrid(startX, startY, n * cellPx, n * cellPx, n);
            _tileGridDebugShader.LoadCellColors(_cellColorScratch, totalCells);

            Gl.Disable(EnableCap.DepthTest);
            Gl.Enable(EnableCap.Blend);
            Gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

            Gl.BindVertexArray(_debugQuadVao);
            Gl.DrawElements(PrimitiveType.Triangles, 6, DrawElementsType.UnsignedInt, IntPtr.Zero);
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