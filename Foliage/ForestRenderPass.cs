using Common;
using Common.Abstractions;
using Common.Theme;
using OpenGL;
using System;
using System.Collections.Generic;
using Terrain.Streamer;

namespace Foliage
{
    /// <summary>
    /// 숲을 한 프레임에 갱신·렌더하는 파사드.
    /// 불러오기는 <see cref="ForestLoader"/>, HUD 문장은 <see cref="ForestHud"/>,
    /// 통계 로그는 <see cref="ForestStatsLogger"/> 가 맡고, 이 클래스는 그것들을 묶어
    /// 투영 클립 교체 · 바람 · 시간 · 디버그 토글을 처리한다.
    /// 불러온 객체(렌더러·바인더·베이커)의 수명은 이 클래스가 소유하며 <see cref="Dispose"/> 로 정리한다.
    /// </summary>
    public sealed class ForestRenderPass : IDisposable
    {
        // 나무는 near 패스 지형과 같은 클립(Camera.CloseNear ~ CLOSE_FAR)으로 그린다. 그래야 깊이가 맞는다.
        // 알려진 한계: camera.Distance >= 1000 이면 mid 패스가 500~100km 클립을 쓰므로
        // mid 지형 위의 나무는 깊이 테스트가 틀릴 수 있다.

        /// <summary>바람. 풀과 같은 것을 넘긴다</summary>
        public Wind Wind { get; set; } = new Wind();

        /// <summary>바람을 받는 LOD 마스크 (비트 n = LOD n). 기본 3 = LOD 0, 1 만 흔들린다.</summary>
        public int WindLodMask
        {
            get => _forest.WindLodMask;
            set => _forest.WindLodMask = value;
        }

        /// <summary>
        /// 그림자 캐시 무효화용 표식. 숲 내용(타일·LOD 전환 거리), LOD 강제, 바람 LOD 마스크가 바뀌면 값이 달라진다.
        /// </summary>
        public int CacheStamp
        {
            get
            {
                return unchecked(((_forest.ContentVersion * 397) ^ _forest.ForcedLod) * 397 ^ _forest.WindLodMask);
            }
        }

        /// <summary>true 면 1초마다 [ForestStat] 를 콘솔에 찍는다.</summary>
        public bool StatsLog
        {
            get => _stats.Enabled;
            set => _stats.Enabled = value;
        }

        /// <summary>
        /// 나무 통계 수집 (보이는 나무 수 · LOD별 개수). 기본 false (꺼짐, T 키로 켬).
        /// 꺼진 동안은 컬링 컴퓨트의 통계 원자 연산과 GPU 리드백을 건너뛴다 — 이 리드백이 CPU-GPU 를 직렬화해
        /// 프레임을 크게 깎기 때문에(실측 약 20fps) 기본을 꺼짐으로 둔다. 꺼진 동안 HUD·통계 로그의 나무 수는 0 이다.
        /// </summary>
        public bool StatsEnabled
        {
            get => _forest.StatsEnabled;
            set => _forest.StatsEnabled = value;
        }

        /// <summary>구조물처럼 나무를 빼야 할 자리를 알려 주는 것 (null = 빼지 않음).</summary>
        public IGroundCover GroundCover
        {
            get => _binder.GroundCover;
            set => _binder.GroundCover = value;
        }

        /// <summary>논밭처럼 숲을 비워 둘 땅 (null = 없음).</summary>
        public IReservedLand ReservedLand
        {
            get => _binder.ReservedLand;
            set => _binder.ReservedLand = value;
        }

        /// <summary>[데이터 수종 번호] = 불러오지 못해 다른 나무로 대신 그리는 `.ftree` 의 이름. 제대로 불러왔으면 null</summary>
        public IReadOnlyList<string> MissingFiles => _loaded.MissingFiles;

        private readonly ForestLoadResult _loaded;
        private readonly TreeForestRenderer _forest;
        private readonly ForestTileBinder _binder;
        private readonly ForestHud _hud;
        private readonly ForestStatsLogger _stats;

        private float _time;
        public bool IsReady => _forest.IsReady;

        private ForestRenderPass(ForestLoadResult loaded)
        {
            _loaded = loaded;
            _forest = loaded.Forest;
            _binder = loaded.Binder;
            _hud = new ForestHud(_forest, _binder);
            _stats = new ForestStatsLogger(_forest, _binder);
        }

        /// <summary>
        /// 숲을 불러와 렌더 패스를 만든다. 불러올 수 없으면 null (숲 없이 계속 진행).
        /// 인자의 뜻은 <see cref="ForestLoader.Load"/> 참고.
        /// </summary>
        public static ForestRenderPass Create(
            string projectPath, string foliageDir, string impostorDir,
            ForestSpeciesEntry[] catalog, int[] dataSpeciesToCatalog,
            TerrainStreamingManager2 terrain, int viewportWidth, int viewportHeight)
        {
            ForestLoadResult loaded = ForestLoader.Load(projectPath, foliageDir, impostorDir,
                catalog, dataSpeciesToCatalog, terrain, viewportWidth, viewportHeight);
            return loaded == null ? null : new ForestRenderPass(loaded);
        }

        /// <summary>
        /// 테마의 나무로 숲을 불러온다.
        /// </summary>
        /// <param name="theme">테마</param>
        public static ForestRenderPass CreateDefault(
            string projectPath, ThemeProfile theme,
            TerrainStreamingManager2 terrain, int viewportWidth, int viewportHeight)
        {
            ForestCatalog catalog = new ForestCatalog(theme);
            return Create(projectPath,
                ProjectFolder.Themes, ProjectFolder.ImpostorCache,
                catalog.Species, catalog.DataSpeciesToCatalog,
                terrain, viewportWidth, viewportHeight);
        }

        // ── 프레임 ─────────────────────────────────────────────

        /// <summary>바람 시간 누적 + 나무 타일 → 슬롯 갱신 (높이가 준비된 타일부터 굽기).</summary>
        /// <param name="treesVisible">나무를 그리는 중인지 (통계 로그의 LOD 줄에 쓴다)</param>
        public void Update(float deltaSeconds, bool treesVisible)
        {
            _time += deltaSeconds;
            _binder.Update();
            _stats.Update(deltaSeconds, treesVisible);
        }

        /// <summary>
        /// 이번 프레임의 HiZ 를 넘긴다. Render 앞에서 매 프레임 부른다. 가려진 나무를 그리지 않는 데 쓴다 (그림자는 그대로).
        /// </summary>
        /// <param name="texture">밉마다 가장 먼 깊이를 담은 텍스처 하나 (HierarchyZBuffer.MipChain)</param>
        /// <param name="levels">밉의 수</param>
        public void SetHiZ(uint texture, int levels) => _forest.SetHiZ(texture, levels);

        /// <param name="fallbackViewportHeight">camera.Height 가 0 이하일 때 쓸 높이 (컨트롤 높이)</param>
        public void Render(Camera camera, Vertex3f sunDirection, int fallbackViewportHeight)
        {
            if (!_forest.IsReady) return;

            // 나무는 near 패스 지형과 같은 클립으로 그린다
            float oldNear = camera.NEAR, oldFar = camera.FAR;
            Matrix4x4f vp, view;
            try
            {
                camera.NEAR = camera.CloseNear;
                camera.FAR = Camera.CLOSE_FAR;
                vp = camera.VPMatrix;
                view = camera.ViewMatrix;
                _forest.ClipDepth = camera.ClipDepth;
            }
            finally
            {
                camera.NEAR = oldNear;
                camera.FAR = oldFar;
                _ = camera.VPMatrix;   // 캐시된 역 VP 를 원래 클립으로 갱신 (TerrainRenderer3.SetClip 과 같은 패턴)
            }

            int viewportHeight = camera.Height > 0 ? (int)camera.Height : fallbackViewportHeight;
            _forest.SetViewport(camera.FocalLength, viewportHeight);
            _forest.Render(vp, view, camera.Position, _time,
                Wind.Flow, Wind.TreeStrength, sunDirection);

            Gl.Enable(EnableCap.CullFace);   // 숲 렌더가 끈 컬링 복구
        }

        /// <summary>
        /// 섀도맵 캐스케이드 한 장에 나무를 그린다 (FormTerrain2.RenderShadowMaps 의 루프 안에서 호출).
        /// 바람 시간은 화면 패스와 같아서 그림자가 나무와 같이 흔들린다.
        /// </summary>
        /// <param name="filter">All = 전부, StaticOnly = 바람 안 받는 LOD 만, DynamicOnly = 바람 받는 LOD 만</param>
        /// <param name="groupCount">DynamicOnly: 인스턴스를 나눌 묶음 수 (1 = 나누지 않음)</param>
        /// <param name="group">DynamicOnly: 이번에 그릴 묶음 번호</param>
        /// <param name="lodBias">거리로 고른 메시 LOD 에 더할 값 (0 = 추가 없음). 마지막 메시 LOD 에서 멈추므로 그림자가 빠지지는 않는다.</param>
        /// <param name="wind">false 면 이 캐스케이드의 그림자는 흔들리지 않는다 (바람 계산 생략, 먼 캐스케이드용)</param>
        /// <param name="sunDirection">해를 향하는 방향. 임포스터를 이쪽으로 세운다</param>
        /// <param name="impostorOnly">true 면 가까운 나무도 모두 임포스터로 그린다 (먼 캐스케이드용)</param>
        public void RenderShadow(in Matrix4x4f lightView, in Matrix4x4f lightProj, Camera camera, Vertex3f sunDirection,
            TreeShadowFilter filter = TreeShadowFilter.All, int groupCount = 1, int group = 0, int lodBias = 0,
            bool wind = true, bool impostorOnly = false)
        {
            if (!_forest.IsReady) return;
            Matrix4x4f lightVP = lightProj * lightView;
            _forest.RenderShadow(lightVP, camera.Position, sunDirection, _time, Wind.Flow, Wind.TreeStrength,
                filter, groupCount, group, lodBias, wind, impostorOnly);
        }

        // ── HUD ────────────────────────────────────────────────

        /// <summary>숲 현황 문장. 지난 호출과 값이 같으면 false (문자열을 만들지 않는다).</summary>
        public bool TryBuildHudText(out string text) => _hud.TryBuildText(out text);

        // ── 디버그 토글 (키 핸들러용: 돌려준 문장을 HUD 에 그대로 표시) ──

        /// <summary>나무 LOD 색 보기 토글.</summary>
        public string ToggleLodColor()
        {
            _forest.DebugLodColor = !_forest.DebugLodColor;
            return $"나무 LOD 색 {(_forest.DebugLodColor ? "ON" : "OFF")}";
        }

        /// <summary>가려진 나무를 HiZ 로 거르기 토글. 그린 수는 다음 Render 뒤에 DescribeDrawn 으로 읽는다.</summary>
        public void ToggleHiZ() => _forest.IsHiZCulled = !_forest.IsHiZCulled;

        /// <summary>마지막 Render 가 그린 나무와 삼각형의 수 (확인용). GPU 를 기다리므로 매 프레임 부르지 않는다.</summary>
        public string DescribeDrawn()
        {
            _forest.ReadDrawnCounts(out int trees, out long triangles);
            return $"나무 HiZ 거르기 {(_forest.IsHiZCulled ? "ON" : "OFF")}: 나무 {trees:N0}그루, 삼각형 {triangles:N0}개";
        }

        /// <summary>나무 통계 수집 토글 (보이는 나무 수 · LOD별 개수).</summary>
        public string ToggleStats()
        {
            StatsEnabled = !StatsEnabled;
            return $"나무 통계 {(StatsEnabled ? "ON" : "OFF")}";
        }

        /// <summary>나무 LOD 강제 순환 (자동 → 0 → 1 → 2 → 3 임포스터 → 자동).</summary>
        public string CycleForcedLod()
        {
            int next = _forest.ForcedLod + 1;
            _forest.ForcedLod = next > 3 ? -1 : next;
            string label = _forest.ForcedLod < 0 ? "자동"
                         : _forest.ForcedLod == 3 ? "3 (임포스터)"
                         : _forest.ForcedLod.ToString();
            return $"나무 LOD {label}";
        }

        public void Dispose() => _loaded.Dispose();
    }
}