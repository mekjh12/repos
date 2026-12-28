using Camera3d;
using Common;
using Common.Abstractions;
using OpenGL;
using System;
using System.IO;
using Terrain.Farm;
using Terrain.Grass;
using Terrain.Loader2;
using Terrain.Streamer;

namespace Terrain
{
    /// <summary>
    /// 고해상도 존(Near) 지형 렌더링을 담당한다.
    /// 존 윈도우(7×7)를 가까운 존부터 순회하며 존마다 uniform 을 올리고 테셀레이션 패치를 드로우한다.
    /// 앞의 땅이 먼저 깊이를 채우므로 가려진 땅의 화소를 칠하지 않는다. 존 안의 셀도 카메라 쪽부터 그린다.
    /// <para>
    /// 같은 메시를 HiZ 에도 그린다 (<see cref="RenderHiZ"/>). 그래서 HiZ 의 땅과 화면의 땅이 같다.
    /// </para>
    /// <para>
    /// 공통 파라미터(높이 구간·경사·단층·법선 강도·디버그 모드·격자선)는
    /// <see cref="TerrainParamBlock"/> UBO 가 담당하므로 여기서 올리지 않는다.
    /// 디버그 모드 전환은 <c>TerrainParamBlock.SetDebugMode()</c> 를 사용한다.
    /// </para>
    /// <para>
    /// 피처(도로·수계)는 존 전용 피처맵 대신 존이 속한 mid 타일의 SDF 를 그대로 쓴다.
    /// (mid 타일 1024m / 1024px = 존 256m / 256px → 텍셀 밀도 동일)
    /// </para>
    /// </summary>
    public class NearTerrainRenderer
    {
        // ── 테셀레이션 파라미터 ──────────────────────────────────────
        // 셀 16m × 레벨 16 = 1m 간격 → 존 고도맵(257×257, 1m) 해상도와 일치
        public const float TESS_MIN = 1.0f;
        public const float TESS_MAX = 16.0f;
        public const float TESS_DIST_MIN = 20.0f;
        public const float TESS_DIST_MAX = 250.0f;

        // ── 윈도우 경계 블렌딩 폭 (m) ────────────────────────────────
        public const float OUTER_BLEND_WIDTH = 160.0f;

        private const float HEIGHT_MARGIN = 2.0f;               // 화면에 들어오는지 볼 때 존의 높이 범위에 두는 여유 (m)

        // ── 존 ↔ mid 타일 비율 (1024 / 256 = 4) ─────────────────────
        private const int ZONES_PER_TILE = Constants.TERRAIN_TILE_SIZE / Constants.TERRAIN_ZONE_SIZE;

        /// <summary>렌더링 존 윈도우의 반지름</summary>
        private const int R = ZoneStreamer.RADIUS_NORMAL;
        private const int MAX_ZONES = (2 * R + 1) * (2 * R + 1) * 2;    // 윈도우가 옮겨 가는 동안에는 두 윈도우의 존을 함께 그린다
        private const float TURF_FAR = 60.0f;                   // 풀 무늬가 사라지는 거리 (m). inc_grass_turf.glsl 의 TURF_FAR 와 같게

        /// <summary>이번에 그릴 존 하나</summary>
        private struct ZoneDraw
        {
            public int X;               // 존 번호 X
            public int Y;               // 존 번호 Y
            public bool IsBlended;      // 거친 높이가 섞이는 존인가 (RenderZone 참고)
            public float Distance;      // 카메라에서 존의 네모까지의 수평 거리 (m)
        }

        // ── 셰이더 ───────────────────────────────────────────────────
        private readonly TerrainZoneShader _zoneShader;
        private readonly TerrainZoneShader _zoneShadowShader;   // 깊이 전용 (섀도맵)
        private readonly TerrainZoneShader _zoneHiZShader;      // 깊이 전용 (HiZ)

        // ── 메시 ─────────────────────────────────────────────────────
        private readonly uint _quadVao;
        private readonly int _indexCount;

        // ── 외부 참조 ────────────────────────────────────────────────
        private readonly TerrainStreamingManager2 _streamingManager;
        private readonly BindlessTerrainTextures _bindlessTerrainTextures;
        private readonly GrassTurfTexture _turf;    // 가까운 땅의 풀 무늬
        private readonly FarmSoilTexture _farmSoil; // 논밭의 흙 무늬

        // ── 프레임 상태 ──────────────────────────────────────────────
        private bool _enableCellCulling = true;
        private readonly ZoneDraw[] _draws = new ZoneDraw[MAX_ZONES];   // 그릴 존 (재사용)
        private int _drawCount;                                 // 그릴 존의 수
        private Vertex3f _eye;                                  // 카메라의 자리
        private Vertex3f _forward;                              // 카메라가 보는 쪽
        private ulong _loadedTurf;                              // 지금 셰이더에 올라가 있는 풀 무늬

        // ── mid 타일 uniform 캐시 (같은 타일 존끼리 재업로드 생략) ──
        private bool _lowTileValid;
        private int _lowTileX, _lowTileY;
        private ulong _lowElev, _lowNormal, _lowSdf;

        // ── 생성자 ───────────────────────────────────────────────────
        public NearTerrainRenderer(
            TerrainStreamingManager2 streamingManager,
            BindlessTerrainTextures bindlessTerrainTextures,
            uint quadVao,
            int indexCount)
        {
            _streamingManager = streamingManager;
            _bindlessTerrainTextures = bindlessTerrainTextures;
            _quadVao = quadVao;
            _indexCount = indexCount;

            _zoneShader = new TerrainZoneShader(StrRes.PROJECT_PATH);
            _zoneShadowShader = new TerrainZoneShader(StrRes.PROJECT_PATH, TerrainZoneTarget.Shadow);
            _zoneHiZShader = new TerrainZoneShader(StrRes.PROJECT_PATH, TerrainZoneTarget.HiZ);
            _turf = new GrassTurfTexture(Path.Combine(StrRes.PROJECT_PATH, "Res", "Grass"));
            _farmSoil = new FarmSoilTexture();
        }

        // ── 공개 메서드 / 속성 ───────────────────────────────────────
        /// <summary>셀 단위 프러스텀 컬링 (TCS). 구멍이 보이면 끈다.</summary>
        public bool EnableCellCulling
        {
            get => _enableCellCulling;
            set => _enableCellCulling = value;
        }

        /// <summary>먼 땅의 쓰임새. 거친 땅으로 바뀌는 가장자리에서 읽는다</summary>
        public LandUseMap LandUse { get; set; }

        /// <summary>논밭의 흙 무늬의 핸들. 중거리 지형도 읽는다</summary>
        public ulong FarmSoilHandle => _farmSoil.Handle;

        /// <summary>때. 논의 땅색이 이 절기의 벼를 따른다. null 이면 처음의 절기(`WorldClock.DEFAULT_TERM`)이다</summary>
        public WorldClock Clock { get; set; }

        /// <summary>가까운 땅에 풀 무늬를 깔 것인가</summary>
        public bool IsTurfShown { get; set; } = true;

        public bool ToggleCellCulling()
        {
            _enableCellCulling = !_enableCellCulling;
            return _enableCellCulling;
        }

        // ── 렌더 ─────────────────────────────────────────────────────
        public void Render(Camera camera, CameraUBO cameraUBO)
        {
            _bindlessTerrainTextures.BindUBO();
            SetEye(camera);
            DrawZones(_zoneShader, _enableCellCulling, null, _enableCellCulling ? camera.VPMatrix : (Matrix4x4f?)null);
            _bindlessTerrainTextures.UnbindUBO();
        }

        /// <summary>
        /// 묶여 있는 HiZ 의 깊이 버퍼에 화면과 같은 땅을 그린다. 카메라 UBO 에 이번 프레임의 카메라가 올라가 있어야 한다.
        /// </summary>
        public void RenderHiZ(Camera camera)
        {
            SetEye(camera);
            DrawZones(_zoneHiZShader, _enableCellCulling, null, _enableCellCulling ? camera.VPMatrix : (Matrix4x4f?)null);
        }

        /// <summary>
        /// 섀도맵 캐스케이드 하나에 근거리 존을 깊이만 그린다.
        /// 카메라 UBO 에 광원 view/proj 가 이미 올라가 있어야 한다 (카메라 위치는 그대로 → 테셀레이션 LOD 가 화면과 같다).
        /// </summary>
        /// <param name="lightCullPlanes">광원 상자 평면 6개 (안쪽이 양수). 존 단위 CPU 컬링에 쓴다.</param>
        public void RenderShadow(Vertex4f[] lightCullPlanes)
        {
            // 그리는 순서는 화면을 그릴 때의 카메라를 그대로 쓴다. 깊이만 그리므로 순서가 결과를 바꾸지 않는다
            // TCS 셀 컬링은 camera.view/vp(= 광원 행렬)로 판정하므로 그림자 패스에서는 끈다.
            DrawZones(_zoneShadowShader, false, lightCullPlanes, null);
        }

        /// <summary>창 안의 존을 그린다. `viewProj` 를 주면 화면 밖의 존을, `lightPlanes` 를 주면 광원 상자 밖의 존을 건너뛴다.</summary>
        private void DrawZones(TerrainZoneShader shader, bool cellCulling, Vertex4f[] lightPlanes, Matrix4x4f? viewProj)
        {
            int cx = _streamingManager.CurrentZoneX;
            int cy = _streamingManager.CurrentZoneY;

            var streamer = _streamingManager.NearZoneStreamer;
            int px = streamer.PrevZoneX;
            int py = streamer.PrevZoneY;
            float rawT = streamer.WindowLerp;
            float t = rawT * rawT * (3f - 2f * rawT);  // smoothstep 이징

            shader.Bind();

            // ── 프레임 공통 ──────────────────────────────────────────
            shader.LoadTessParams(TESS_MIN, TESS_MAX, TESS_DIST_MIN, TESS_DIST_MAX);
            shader.LoadCellCulling(cellCulling);

            float zs = Constants.TERRAIN_ZONE_SIZE;
            shader.LoadWindowBounds(
                (cx - R) * zs, (cy - R) * zs,
                (cx + R + 1) * zs, (cy + R + 1) * zs);
            shader.LoadPrevWindowBounds(
                (px - R) * zs, (py - R) * zs,
                (px + R + 1) * zs, (py + R + 1) * zs);
            shader.LoadWindowLerp(t);
            shader.LoadOuterBlendWidth(OUTER_BLEND_WIDTH);
            _loadedTurf = 0;
            shader.LoadTurf(0);         // 가까운 존에서만 올린다 (RenderZone)
            shader.LoadFarmSoil(_farmSoil.Handle);
            shader.LoadLandUse(LandUse?.Handle ?? 0);
            shader.LoadCropTerm(Clock?.TermTime ?? WorldClock.DEFAULT_TERM);

            _lowTileValid = false;  // 패스마다 mid 타일 캐시 무효화 (셰이더 프로그램이 다르다)

            Gl.PatchParameter(PatchParameterName.PatchVertices, 4);
            Gl.BindVertexArray(_quadVao);

            // ── 현재 윈도우 ──────────────────────────────────────────
            _drawCount = 0;
            for (int dy = -R; dy <= R; dy++)
                for (int dx = -R; dx <= R; dx++)
                    AddZone(cx + dx, cy + dy, rawT < 1f || Math.Max(Math.Abs(dx), Math.Abs(dy)) == R);

            // ── 이전 윈도우에만 속한 존 (전환 중에만) ────────────────
            if (rawT < 1f)
            {
                for (int dy = -R; dy <= R; dy++)
                    for (int dx = -R; dx <= R; dx++)
                    {
                        int zx = px + dx;
                        int zy = py + dy;
                        if (Math.Max(Math.Abs(zx - cx), Math.Abs(zy - cy)) <= R) continue;
                        AddZone(zx, zy, true);
                    }
            }

            for (int i = 0; i < _drawCount; i++) RenderZone(shader, _draws[i], lightPlanes, viewProj);

            Gl.BindVertexArray(0);
            shader.Unbind();
        }

        // ── 내부 ─────────────────────────────────────────────────────
        private void SetEye(Camera camera)
        {
            _eye = camera.Position;
            _forward = camera.Forward;
        }

        /// <summary>그릴 존을 가까운 차례에 끼워 넣는다.</summary>
        /// <param name="isBlended">창의 가장자리라 거친 높이가 섞이는 존인가</param>
        private void AddZone(int zx, int zy, bool isBlended)
        {
            const float SIZE = Constants.TERRAIN_ZONE_SIZE;
            float dx = Math.Max(0.0f, Math.Max(zx * SIZE - _eye.x, _eye.x - (zx + 1) * SIZE));
            float dy = Math.Max(0.0f, Math.Max(zy * SIZE - _eye.y, _eye.y - (zy + 1) * SIZE));
            float distance = (float)Math.Sqrt(dx * dx + dy * dy);

            int at = _drawCount++;
            while (at > 0 && _draws[at - 1].Distance > distance)
            {
                _draws[at] = _draws[at - 1];
                at--;
            }
            _draws[at] = new ZoneDraw { X = zx, Y = zy, IsBlended = isBlended, Distance = distance };
        }

        /// <summary>존 안의 셀을 카메라 쪽부터 그리는 순서. 카메라가 존의 옆이면 그쪽부터, 존의 안이면 보는 쪽을 따라간다.</summary>
        private int GetCellOrder(int zx, int zy)
        {
            const float SIZE = Constants.TERRAIN_ZONE_SIZE;
            bool isXDescending = _eye.x > (zx + 1) * SIZE || (_eye.x >= zx * SIZE && _forward.x < 0.0f);
            bool isYDescending = _eye.y > (zy + 1) * SIZE || (_eye.y >= zy * SIZE && _forward.y < 0.0f);
            return TerrainPatchMeshFactory.GetQuadOrder(isXDescending, isYDescending);
        }

        /// <summary>존 하나를 그린다. 거친 높이가 섞이는 존은 높이 범위를 mid 타일까지 넓힌다.</summary>
        /// <param name="lightPlanes">광원 상자의 평면. 화면을 그릴 때는 null</param>
        /// <param name="viewProj">화면의 투영 x 뷰 행렬. 화면 밖의 존을 거르지 않으면 null</param>
        private void RenderZone(TerrainZoneShader shader, ZoneDraw draw, Vertex4f[] lightPlanes, Matrix4x4f? viewProj)
        {
            int zx = draw.X, zy = draw.Y;
            ulong elevHandle = _streamingManager.GetZoneElevHandle(zx, zy);
            if (elevHandle == 0) return;

            float blendFactor = _streamingManager.GetZoneBlendFactor(zx, zy);
            if (blendFactor <= 0f) return;

            // 높이 범위. 셀을 거르는 셰이더(terrain_zone.tcs)도 이 범위를 쓴다. 넓게 잡으면 하늘만 볼 때도 땅을 쪼갠다
            AABB3f aabb = _streamingManager.GetZoneAABB(zx, zy);
            if (draw.IsBlended || blendFactor < 1f)
            {
                AABB3f low = _streamingManager.GetTileAABB(FloorDiv(zx, ZONES_PER_TILE), FloorDiv(zy, ZONES_PER_TILE));
                aabb.Min.z = Math.Min(aabb.Min.z, low.Min.z);
                aabb.Max.z = Math.Max(aabb.Max.z, low.Max.z);
            }
            aabb.Min.z -= HEIGHT_MARGIN;
            aabb.Max.z += HEIGHT_MARGIN;
            if (lightPlanes != null)        // 섀도맵: 해 쪽으로 높이 솟은 땅이 빠지지 않게 넉넉히 잡는다
            {
                aabb.Min.z = 0;
                aabb.Max.z = 8000;
            }

            // 화면 밖의 존은 건너뛴다
            if (viewProj.HasValue && !IsBoxInView(aabb, viewProj.Value)) return;

            // 섀도맵: 광원 상자 밖의 존은 건너뛴다
            if (lightPlanes != null && !IsBoxInsidePlanes(aabb, lightPlanes)) return;

            // ── 존 ───────────────────────────────────────────────────
            shader.LoadWorldBounds(
                aabb.Min.x, aabb.Min.y, aabb.Min.z,
                aabb.Max.x, aabb.Max.y, aabb.Max.z);
            shader.LoadHeightHandle(elevHandle);
            shader.LoadNormalHandle(_streamingManager.GetZoneNormalHandle(zx, zy));
            shader.LoadZoneFeatureHandle(_streamingManager.NearZoneStreamer.GetFeatureHandle(zx, zy));
            shader.LoadCurvHandle(_streamingManager.NearZoneStreamer.GetErrorMapHandle(zx, zy));
            shader.LoadEdgeHandle(_streamingManager.NearZoneStreamer.GetEdgeLevelHandle(zx, zy));
            shader.LoadEditMaskHandle(_streamingManager.NearZoneStreamer.GetEditMaskHandle(zx, zy));
            shader.LoadYardMaskHandle(_streamingManager.NearZoneStreamer.GetYardMaskHandle(zx, zy));
            shader.LoadFarmHandle(_streamingManager.NearZoneStreamer.GetFarmHandle(zx, zy));
            shader.LoadBlendFactor(blendFactor);

            // 풀 무늬는 60 m 안에서만 보인다. 먼 존은 읽지 않게 한다
            float rise = Math.Max(0.0f, Math.Max(aabb.Min.z - _eye.z, _eye.z - aabb.Max.z));
            ulong turf = IsTurfShown && draw.Distance * draw.Distance + rise * rise < TURF_FAR * TURF_FAR ? _turf.Handle : 0;
            if (turf != _loadedTurf)
            {
                shader.LoadTurf(turf);
                _loadedTurf = turf;
            }

            // ── 존이 속한 mid 타일 ───────────────────────────────────
            UploadLowTile(shader, FloorDiv(zx, ZONES_PER_TILE), FloorDiv(zy, ZONES_PER_TILE));

            Gl.DrawElements(PrimitiveType.Patches, _indexCount,
                DrawElementsType.UnsignedInt, (IntPtr)(GetCellOrder(zx, zy) * _indexCount * sizeof(uint)));
        }

        /// <summary>
        /// mid 타일 고도/법선/SDF/범위를 올린다.
        /// 직전에 올린 타일·핸들과 같으면 생략한다 (3×3 존은 보통 1~4개 타일에 걸친다).
        /// 핸들까지 비교하므로 SDF 가 늦게 도착해도 다음 존부터 반영된다.
        /// </summary>
        private void UploadLowTile(TerrainZoneShader shader, int tileX, int tileY)
        {
            ulong elev = _streamingManager.GetElevHandle(tileX, tileY);
            ulong normal = _streamingManager.GetNormalHandle(tileX, tileY);
            ulong sdf = _streamingManager.GetSdfHandle(tileX, tileY);

            if (_lowTileValid
                && _lowTileX == tileX && _lowTileY == tileY
                && _lowElev == elev && _lowNormal == normal && _lowSdf == sdf)
                return;

            AABB3f lowAabb = _streamingManager.GetTileAABB(tileX, tileY);
            shader.LoadLowTile(
                elev, normal, sdf,
                lowAabb.Min.x, lowAabb.Min.y,
                lowAabb.Max.x - lowAabb.Min.x,
                lowAabb.Max.y - lowAabb.Min.y);

            _lowTileValid = true;
            _lowTileX = tileX;
            _lowTileY = tileY;
            _lowElev = elev;
            _lowNormal = normal;
            _lowSdf = sdf;
        }

        /// <summary>AABB 가 평면 6개(안쪽 양수)가 만드는 상자와 겹칠 수 있는지. 한 평면 바깥에 전부 있으면 false.</summary>
        private static bool IsBoxInsidePlanes(AABB3f b, Vertex4f[] planes)
        {
            for (int i = 0; i < 6; i++)
            {
                var p = planes[i];
                // 평면 법선 방향으로 가장 먼 꼭짓점
                float x = p.x >= 0 ? b.Max.x : b.Min.x;
                float y = p.y >= 0 ? b.Max.y : b.Min.y;
                float z = p.z >= 0 ? b.Max.z : b.Min.z;
                if (p.x * x + p.y * y + p.z * z + p.w < 0f) return false;
            }
            return true;
        }

        /// <summary>상자가 화면에 들어올 수 있는가. 여덟 꼭짓점이 모두 한 면의 밖이면 아니다.</summary>
        private static bool IsBoxInView(AABB3f b, Matrix4x4f viewProj)
        {
            int left = 0, right = 0, below = 0, above = 0, behind = 0;
            for (int i = 0; i < 8; i++)
            {
                float x = (i & 1) != 0 ? b.Max.x : b.Min.x, y = (i & 2) != 0 ? b.Max.y : b.Min.y, z = (i & 4) != 0 ? b.Max.z : b.Min.z;
                float clipX = viewProj[0, 0] * x + viewProj[1, 0] * y + viewProj[2, 0] * z + viewProj[3, 0];
                float clipY = viewProj[0, 1] * x + viewProj[1, 1] * y + viewProj[2, 1] * z + viewProj[3, 1];
                float clipW = viewProj[0, 3] * x + viewProj[1, 3] * y + viewProj[2, 3] * z + viewProj[3, 3];
                if (clipX < -clipW) left++;
                if (clipX > clipW) right++;
                if (clipY < -clipW) below++;
                if (clipY > clipW) above++;
                if (clipW <= 0.0f) behind++;
            }
            return left < 8 && right < 8 && below < 8 && above < 8 && behind < 8;
        }

        /// <summary>음수에서도 내림하는 정수 나눗셈 (예: -1 / 4 = -1).</summary>
        private static int FloorDiv(int a, int b)
            => a >= 0 ? a / b : (a - b + 1) / b;

        // ── 해제 ─────────────────────────────────────────────────────
        public void Dispose()
        {
            _zoneShader?.Dispose();
            _zoneShadowShader?.Dispose();
            _zoneHiZShader?.Dispose();
            _turf?.Dispose();
            _farmSoil?.Dispose();
        }
    }
}