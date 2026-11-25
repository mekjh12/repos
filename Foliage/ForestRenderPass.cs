using Common.Abstractions;
using OpenGL;
using System;
using Terrain.Streamer;
// Camera, Matrix4x4f, Vertex3f 가 있는 네임스페이스 using 을 추가하세요 (Common / Geometry 등)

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
        // near 패스 지형 클립과 반드시 같아야 나무 깊이가 맞는다.
        // 알려진 한계: camera.Distance >= 1000 이면 mid 패스가 500~100km 클립을 쓰므로
        // mid 지형 위의 나무는 깊이 테스트가 틀릴 수 있다.
        public float ClipNear { get; set; } = 0.1f;
        public float ClipFar { get; set; } = 10_000f;

        public float WindDirX { get; set; } = 1f;
        public float WindDirY { get; set; } = 0f;
        public float WindStrength { get; set; } = 0.1f;

        /// <summary>true 면 1초마다 [ForestStat] 를 콘솔에 찍는다.</summary>
        public bool StatsLog
        {
            get => _stats.Enabled;
            set => _stats.Enabled = value;
        }

        private readonly ForestLoadResult _loaded;
        private readonly TreeForestRenderer _forest;
        private readonly ForestTileBinder _binder;
        private readonly ForestHud _hud;
        private readonly ForestStatsLogger _stats;

        private float _time;

        private ForestRenderPass(ForestLoadResult loaded)
        {
            _loaded = loaded;
            _forest = loaded.Forest;
            _binder = loaded.Binder;
            _hud = new ForestHud(_forest, _binder);
            _stats = new ForestStatsLogger(_forest, _binder);
        }

        public bool IsReady => _forest.IsReady;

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
        /// <see cref="ForestCatalog"/> 의 수종과 경로로 숲을 불러온다.
        /// </summary>
        /// <param name="exeDir">실행 파일 폴더 (Res\Foliage, Res\Impostor 의 기준)</param>
        public static ForestRenderPass CreateDefault(
            string projectPath, string exeDir,
            TerrainStreamingManager2 terrain, int viewportWidth, int viewportHeight)
        {
            return Create(projectPath,
                ForestCatalog.FoliageDir(exeDir), ForestCatalog.ImpostorDir(exeDir),
                ForestCatalog.Species, ForestCatalog.DataSpeciesToCatalog,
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

        /// <param name="fallbackViewportHeight">camera.Height 가 0 이하일 때 쓸 높이 (컨트롤 높이)</param>
        public void Render(Camera camera, Vertex3f sunDirection, int fallbackViewportHeight)
        {
            if (!_forest.IsReady) return;

            // 나무는 near 패스 지형과 같은 클립으로 그린다
            float oldNear = camera.NEAR, oldFar = camera.FAR;
            Matrix4x4f vp, view;
            try
            {
                camera.NEAR = ClipNear;
                camera.FAR = ClipFar;
                vp = camera.VPMatrix;
                view = camera.ViewMatrix;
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
                WindDirX, WindDirY, WindStrength, sunDirection);

            Gl.Enable(EnableCap.CullFace);   // 숲 렌더가 끈 컬링 복구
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