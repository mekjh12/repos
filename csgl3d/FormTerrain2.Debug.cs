using Common.Abstractions;
using GlWindow;
using Occlusion;
using OpenGL;
using System;
using System.Windows.Forms;
using Terrain;

namespace csgl3d
{
    /// <summary>
    /// FormTerrain2 의 디버그 · 측정 기능.
    /// 렌더 결과를 바꾸는 시각화(HiZ 깊이 / G-버퍼 / 지형 디버그 모드 / 풀 디버그)와
    /// 성능 실험(렌더 해상도 배율)을 모았다. 키 입력은 <see cref="HandleDebugKey"/> 로 들어온다.
    /// <para>
    /// 키 목록
    /// X/C: HiZ 레벨 -/+, F2: HiZ 깊이 보기, F3·F5·F7·F8: G-버퍼 보기(4분할/알베도/법선/깊이),
    /// F4: G-버퍼 뷰포트 배율, F6: 그림자 캐스케이드 정보, F12: SDF 상태 덤프, D1~D6: 지형 디버그 모드,
    /// H: HiZ 컬링, J: 셀 컬링, Y: 풀 프러스텀 컬링, I: 풀 LOD 색, O: 풀밭 지면색, K: 풀 뎁스프리, L: 나무 LOD 색, P: 나무 LOD 강제
    /// </para>
    /// </summary>
    public partial class FormTerrain2
    {
        // ── 디버그 뷰 상태 ─────────────────────────────────────────
        private bool _isVisibleHiZDepthBuffer = false;          // HiZ 깊이 버퍼 가시화 여부
        private bool _isVisibleGbuffer = false;                 // G-버퍼 가시화 여부
        private int _shadowMapView = 0;                         // 0 끔, 1 4분할, 2~5 캐스케이드 0~3 전체 화면 (N 키)
        private int _shadowDebugMode = 0;                       // 0 끔, 1 캐스케이드 색, 2 그림자 값 (B 키)
        private GlControl3.GBufferDebugMode _gBufferDebugMode = GlControl3.GBufferDebugMode.Split4;   // G-버퍼 디버그 모드
        private int _hiZLevel = 0;                              // 보고 있는 HiZ 밉 레벨

        // ── G-버퍼 렌더 해상도 실험 (F4) ───────────────────────────
        // 창은 그대로 두고 G-버퍼 패스의 뷰포트만 줄인다.
        // 투영은 그대로라 "같은 장면 / 더 적은 픽셀" 이 되고,
        // HiZ·풀 생성·컬링은 전혀 영향받지 않는다.
        // → GBuffer_Terrain 시간이 픽셀 수에 비례해 줄면 프래그먼트/래스터 바운드,
        //   거의 안 줄면 버텍스·프리미티브 셋업·컴퓨트 바운드다.
        // ※ 켜면 화면 그림은 왼쪽 아래로 잘려 보인다 (측정 전용).
        private static readonly float[] RENDER_SCALES = { 1.0f, 0.707f, 0.5f, 0.25f };   // 픽셀 100 / 50 / 25 / 6 %
        private float _renderScale = 1.0f;                      // RenderFrame 의 G-버퍼 뷰포트 배율
        private int _renderScaleIndex = 0;

        // ── 디버그 뷰 렌더 (BlitToScreen 에서 호출) ───────────────

        /// <summary>
        /// 디버그 뷰가 켜져 있으면 그것을 화면에 그리고 true 를 돌려준다.
        /// false 면 호출자가 일반(디퍼드) 렌더를 한다.
        /// </summary>
        private bool TryRenderDebugView(Camera camera, int w, int h)
        {
            if (_isVisibleHiZDepthBuffer)
            {
                Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);
                _hiZ.Buffer.RenderDepthBuffer(_hiZ.DepthShader, camera, level: _hiZLevel);
                Gl.PolygonMode(MaterialFace.FrontAndBack, _glControl3.PolygonMode);
                return true;
            }

            if (_shadowMapView != 0 && _shadow != null)
            {
                int single = _shadowMapView == 1 ? -1 : _shadowMapView - 2;
                _shadowMapDebugShader.Draw(_shadow.Map.Texture, _shadow.Map.Layers, w, h, single);
                Gl.PolygonMode(MaterialFace.FrontAndBack, _glControl3.PolygonMode);
                return true;
            }

            if (_isVisibleGbuffer)
            {
                _glControl3.BlitDebugView(w, h, _renderDepthShader, _gBufferDebugMode);
                return true;
            }

            return false;
        }

        // ── 디버그 키 ──────────────────────────────────────────────

        /// <summary>HiZ 버퍼의 마지막 밉 레벨 (X/C 키 범위 제한용).</summary>
        private int HiZMaxLevel()
        {
            int size = Math.Max(1, Math.Max(_glControl3.Width, _glControl3.Height) >> HiZPass.DOWN_LEVEL);
            return (int)Math.Floor(Math.Log(size, 2));
        }

        /// <summary>디버그 키를 처리한다. 처리했으면 true, 디버그 키가 아니면 false.</summary>
        private bool HandleDebugKey(KeyEventArgs e)
        {
            switch (e.KeyCode)
            {
                // ── 컬링 ──
                case Keys.H:
                    _hudGroup.SetText("culled", $"HiZ 컬링 {_terrainRenderer.ToggleHiZCulling()}");
                    break;
                case Keys.J:
                    _hudGroup.SetText("culled", $"CellCulling 컬링 {_terrainRenderer.ToggleCellCulling()}");
                    break;

                // ── HiZ 레벨 / 깊이 보기 ──
                case Keys.X:
                    _hiZLevel = Math.Max(_hiZLevel - 1, 0);
                    Console.WriteLine("HiZ Level=" + _hiZLevel);
                    break;
                case Keys.C:
                    _hiZLevel = Math.Min(_hiZLevel + 1, HiZMaxLevel());
                    Console.WriteLine("HiZ Level=" + _hiZLevel);
                    break;
                case Keys.F2:
                    _isVisibleHiZDepthBuffer = !_isVisibleHiZDepthBuffer;
                    break;

                // ── G-버퍼 보기 ──
                case Keys.F3:
                    _gBufferDebugMode = GlControl3.GBufferDebugMode.Split4;
                    _isVisibleGbuffer = !_isVisibleGbuffer;
                    break;
                case Keys.F5:
                    _isVisibleGbuffer = !_isVisibleGbuffer;
                    _gBufferDebugMode = GlControl3.GBufferDebugMode.Albedo;
                    break;
                case Keys.F8:
                    _isVisibleGbuffer = !_isVisibleGbuffer;
                    _gBufferDebugMode = GlControl3.GBufferDebugMode.Depth;
                    break;

                // ── 측정 ──
                case Keys.F4:
                    CycleRenderScale();
                    break;
                case Keys.F6:
                    _hudGroup.SetText("culled", _shadow.DumpCascades(_sunLight.Elevation));
                    break;
                case Keys.N:
                    _shadowMapView = (_shadowMapView + 1) % 6;
                    _hudGroup.SetText("culled", _shadowMapView == 0 ? "섀도맵 보기 끔"
                        : _shadowMapView == 1 ? "섀도맵 4분할 (좌상 0, 우상 1, 좌하 2, 우하 3)"
                        : $"섀도맵 캐스케이드 {_shadowMapView - 2} 전체 화면");
                    break;
                case Keys.B:
                    {
                        _shadowDebugMode = (_shadowDebugMode + 1) % 4;
                        string[] names =
                        {
                            "그림자 디버그 끔",
                            "그림자 디버그: 캐스케이드 색 (빨강→초록→파랑→노랑, 자홍 = 꺼짐)",
                            "그림자 디버그: 그림자 값만 (흰색 = 빛)",
                            "그림자 디버그: 점검 (가까이 빨강 → 멀리 흰색이 정상)",
                        };
                        string state = _shadow.StateText;
                        _hudGroup.SetText("culled", $"{names[_shadowDebugMode]}  [CPU: {state}]");
                        Console.WriteLine($"[Shadow] 디버그 {_shadowDebugMode}, CPU 계산 상태: {state}, 태양 고도 {_sunLight.Elevation:F1}도");
                    }
                    break;
                case Keys.F12:
                    int cx = _terrainStreamer.FeatureSdfStreamer.CurrentTileX;
                    int cy = _terrainStreamer.FeatureSdfStreamer.CurrentTileY;
                    _terrainStreamer.FeatureSdfStreamer.DumpDebugState(cx, cy);
                    break;

                // ── 지형 디버그 모드 ──
                case Keys.D1:
                    _terrainRenderer.SetDebugMode(TerrainRenderShader.DebugMode.Normal);
                    _hudGroup.SetText("culled", "렌더링 Normal");
                    break;
                case Keys.D2:
                    _terrainRenderer.SetDebugMode(TerrainRenderShader.DebugMode.NormalWorld);
                    _hudGroup.SetText("culled", "디코딩된 월드 법선 — 평지가 푸르면 정상");
                    break;
                case Keys.D3:
                    _terrainRenderer.SetDebugMode(TerrainRenderShader.DebugMode.NormalRaw);
                    _hudGroup.SetText("culled", "법선맵 원본 RGB — 마젠타면 핸들 미장착");
                    break;
                case Keys.D4:
                    _terrainRenderer.SetDebugMode(TerrainRenderShader.DebugMode.FeatureMap);
                    _hudGroup.SetText("culled", "피처맵 디코딩 — 강=파랑, 도로=종류별 색");
                    break;
                case Keys.D5:
                    _terrainRenderer.SetDebugMode(TerrainRenderShader.DebugMode.Checker);
                    _hudGroup.SetText("culled", "체커보드 — 테셀레이션 UV 확인");
                    break;
                case Keys.D6:
                    _terrainRenderer.SetDebugMode(TerrainRenderShader.DebugMode.TileIndex);
                    _hudGroup.SetText("culled", "타일 인덱스 해시 색 — 타일 경계 확인");
                    break;

                // ── 풀 ──
                case Keys.Y:
                    _hudGroup.SetText("culled", $"풀 프러스텀 컬링 {_terrainRenderer.Grass.ToggleFrustumCull()}");
                    break;
                case Keys.I:
                    _hudGroup.SetText("culled", $"풀 LOD 보기 {_terrainRenderer.Grass.ToggleDebugLod()}");
                    break;
                case Keys.O:
                    _hudGroup.SetText("culled", $"풀밭 지면색 {_terrainRenderer.Grass.ToggleGroundTint()}");
                    break;
                case Keys.K:
                    _hudGroup.SetText("culled", $"풀 뎁스프리 {(_terrainRenderer.Grass.ToggleDepthPrepass() ? "ON" : "OFF")}");
                    break;

                // ── 나무 ──
                case Keys.L:   // 나무 LOD 색 보기
                    if (_forestPass != null)
                        _hudGroup.SetText("culled", _forestPass.ToggleLodColor());
                    break;
                case Keys.P:   // 나무 LOD 강제 (자동 → 0 → 1 → 2 → 3 임포스터 → 자동)
                    if (_forestPass != null)
                        _hudGroup.SetText("culled", _forestPass.CycleForcedLod());
                    break;

                default:
                    return false;
            }
            return true;
        }

        /// <summary>F4 : G-버퍼 패스 뷰포트 배율을 순환한다 (창 크기는 그대로).</summary>
        private void CycleRenderScale()
        {
            _renderScaleIndex = (_renderScaleIndex + 1) % RENDER_SCALES.Length;
            _renderScale = RENDER_SCALES[_renderScaleIndex];

            int rw = Math.Max(16, (int)(_glControl3.Width * _renderScale));
            int rh = Math.Max(16, (int)(_glControl3.Height * _renderScale));
            float px = _renderScale * _renderScale;

            _hudGroup.SetText("culled",
                $"G버퍼 뷰포트 {rw}×{rh}  (변 ×{_renderScale:0.###}, 픽셀 {px:P0})" +
                (_renderScale < 1f ? "  ※ 측정 모드 — 화면 잘림 정상" : ""));
            Console.WriteLine($"[Render] 뷰포트 {rw}×{rh}  변 ×{_renderScale:0.###}  픽셀 {px:P0}");
        }
    }
}