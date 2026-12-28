using Animate;
using Characters;
using Common;
using Common.Abstractions;
using OpenGL;
using System;
using System.Windows.Forms;
using ZetaExt;

namespace csgl3d
{
    /// <summary>
    /// # 발 배치 IK 테스트 (임시)
    ///
    /// 플레이어(`Human`)의 `FootPlacementIK` 를 폼에서 시험한다. 확인이 끝나면 이 파일만 지운다.
    ///
    /// ## 연결 위치
    /// 1. `UpdateFrame` -> `UpdateIkTest` 바로 뒤에서 `UpdateFootIkTest` (측정, HUD)
    /// 2. `BlitToScreen` -> `RenderIkTestMarkers` 바로 뒤에서 `RenderFootIkTestMarkers`
    /// 3. `KeyUpEvent` -> `HandleIkTestKey` 앞에서 `HandleFootIkTestKey`
    ///
    /// ## 키 (Ctrl + Shift + 숫자열)
    /// | 키 | 동작 |
    /// |---|---|
    /// | Ctrl+Shift+0 | 발 IK 켜기/끄기 |
    /// | Ctrl+Shift+1 | 지면 순환: 실제 지형 -> 가상 경사 10도 -> 20도 -> 30도 |
    /// | Ctrl+Shift+2 | 가상 경사 오르막 방향을 90도 돌리기 |
    /// | Ctrl+Shift+3 | 골반 내림 켜기/끄기 |
    /// | Ctrl+Shift+4 | 측정 최대값 초기화 |
    /// | Ctrl+Shift+. | 마커 켜기/끄기 |
    ///
    /// ## 가상 경사
    /// - 캐릭터 위치를 지나는 기울어진 평면을 지면으로 쓴다. 캐릭터를 따라다니므로 늘 경사 위에 서 있다
    /// - 오르막 방향은 경사를 고른 순간의 캐릭터 정면이다 -> 그 방향으로 걸으면 오르막, 반대는 내리막, 옆은 옆경사
    /// ! 보이는 지형은 평면이 아니다. 발은 회색 점 격자(가상 평면)에 맞는지 본다
    ///
    /// > IK 자체는 `Human.UpdateSeconds` 안에서 돈다. 이 파일은 켜고 끄기, 지면 함수, 측정, 표시만 한다
    /// > `FormTerrain2.IkTest.cs` 의 `RenderIkTestSegment`, `GetIkTestAxes`, `HasNaN` 을 함께 쓴다
    /// </summary>
    public partial class FormTerrain2
    {
        // ── 상수 ─────────────────────────────────────────────────────
        private const float FOOT_IK_TEST_HUD_INTERVAL = 0.2f;     // HUD 문구 갱신 주기 (초)
        private const float FOOT_IK_TEST_GRID_STEP = 0.2f;        // 가상 평면 격자 간격 (m)
        private const int FOOT_IK_TEST_GRID_HALF = 5;             // 가상 평면 격자 반쪽 칸 수 (11 x 11 점)
        private const float FOOT_IK_TEST_GRID_DOT_SIZE = 0.008f;  // 가상 평면 격자 점 크기 (m)
        private const float FOOT_IK_TEST_NORMAL_LENGTH = 0.15f;   // 법선 선 길이 (m)
        private const float FOOT_IK_TEST_ERROR_LIMIT = 0.01f;     // 발목 오차 허용치 (m)
        private static readonly float[] FOOT_IK_TEST_SLOPES = { 0f, 10f, 20f, 30f };   // 지면 번호 -> 경사 (도). 0 = 실제 지형

        // ── 멤버 ─────────────────────────────────────────────────────
        private bool _isFootIkTestMarkers = true;                 // 마커 표시 여부
        private bool _isFootIkTestHudReady = false;               // HUD 문구를 만들었는가
        private int _footIkTestGround = 0;                        // 지면 번호 (0 = 실제 지형)
        private Vertex3f _footIkTestUphill = Vertex3f.UnitY;      // 가상 경사 오르막 방향 (수평 단위벡터)
        private float _footIkTestSlopeTan = 0f;                   // 가상 경사 기울기 (tan)
        private float _footIkTestHudTimer = 0f;                   // HUD 갱신 주기 제한
        private float _footIkTestError = 0f;                      // 마지막 발목 오차 (m, 두 발 중 큰 값)
        private float _footIkTestMaxError = 0f;                   // 발목 오차 최대값 (m)
        private int _footIkTestNanCount = 0;                      // NaN 이 나온 횟수
        private bool _isFootIkTestErrorLogged = false;            // 오차 초과를 콘솔에 남겼는가
        private Func<float, float, float?> _footIkTestTerrainQuery;   // 실제 지형 높이 함수 (한 번 만들어 둔다)
        private Func<float, float, float?> _footIkTestPlaneQuery;     // 가상 경사 높이 함수 (한 번 만들어 둔다)

        // ── 공개 함수 ────────────────────────────────────────────────

        /// <summary>
        /// Ctrl+Shift+숫자열로 발 IK 테스트를 조작한다. 처리했으면 true.
        /// </summary>
        private bool HandleFootIkTestKey(KeyEventArgs e)
        {
            if (!e.Control || !e.Shift || e.Alt) return false;
            if (_human == null) return false;

            switch (e.KeyCode)
            {
                case Keys.D0: SetFootIkTestOn(!_human.IsFootIKEnabled); return true;
                case Keys.D1: CycleFootIkTestGround(); return true;
                case Keys.D2: RotateFootIkTestUphill(); return true;
                case Keys.D3: ToggleFootIkTestPelvis(); return true;
                case Keys.D4:
                    ResetFootIkTestStats();
                    _hudGroup.SetText("culled", "발 IK 측정 초기화");
                    return true;
                case Keys.OemPeriod:
                    _isFootIkTestMarkers = !_isFootIkTestMarkers;
                    _hudGroup.SetText("culled", $"발 IK 마커 {(_isFootIkTestMarkers ? "ON" : "OFF")}");
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 매 프레임: 발목 오차, NaN 을 재고 HUD 를 갱신한다.
        /// `PrepareCharacters` 가 포즈(와 발 IK)를 새로 만든 직후에 불러야 한다.
        /// </summary>
        private void UpdateFootIkTest(float duration)
        {
            if (_human == null || !_human.IsFootIKEnabled) return;

            FootPlacementIK foot = _human.FootIK;
            if (!foot.IsApplied) return;

            MeasureFootIkTest(foot);
            UpdateFootIkTestHud(foot, duration);
        }

        /// <summary>
        /// 가상 평면 격자, 발별 지면점, 법선, 목표, 실제 발목, 무릎을 그린다. 깊이 테스트 없이 그린다.
        /// 디퍼드 합성 뒤, 2D UI 앞에서 부른다.
        /// </summary>
        private void RenderFootIkTestMarkers(Camera camera)
        {
            if (_human == null || !_human.IsFootIKEnabled || !_isFootIkTestMarkers || _colorShader == null) return;

            Gl.Disable(EnableCap.DepthTest);
            Gl.Disable(EnableCap.CullFace);
            Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);

            Vertex4f red = new Vertex4f(1f, 0f, 0f, 1f);
            Vertex4f green = new Vertex4f(0f, 1f, 0f, 1f);
            Vertex4f yellow = new Vertex4f(1f, 1f, 0f, 1f);
            Vertex4f white = new Vertex4f(1f, 1f, 1f, 1f);
            Vertex4f gray = new Vertex4f(0.6f, 0.6f, 0.6f, 1f);
            Vertex4f blue = new Vertex4f(0.3f, 0.5f, 1f, 1f);

            if (_footIkTestGround != 0) RenderFootIkTestPlane(camera, gray);

            FootPlacementIK foot = _human.FootIK;
            if (!foot.IsApplied) return;

            for (int side = 0; side < 2; side++)
            {
                bool isLeft = side == 0;
                if (!foot.HasGround(isLeft)) continue;

                Vertex3f ground = foot.GroundPoint(isLeft);
                RenderIkTestSegment(camera, ground, ground + foot.GroundNormal(isLeft) * FOOT_IK_TEST_NORMAL_LENGTH, blue);
                Renderer.Renderer3d.RenderPoint(_colorShader, ground, camera, white, 0.02f);
                Renderer.Renderer3d.RenderPoint(_colorShader, foot.FootTarget(isLeft), camera, red, 0.025f);
                Renderer.Renderer3d.RenderPoint(_colorShader, foot.FootResult(isLeft), camera, green, 0.02f);

                if (foot.IsSolved(isLeft))
                    Renderer.Renderer3d.RenderPoint(_colorShader, foot.LegIK(isLeft).NewMidWorld, camera, yellow, 0.02f);
            }
        }

        // ── 비공개 함수 ──────────────────────────────────────────────

        /// <summary>
        /// 발 IK 를 켜거나 끈다. 켤 때 현재 지면 번호의 높이 함수를 붙인다.
        /// </summary>
        private void SetFootIkTestOn(bool isOn)
        {
            if (isOn)
            {
                EnsureFootIkTestHud();
                ApplyFootIkTestGround();
                ResetFootIkTestStats();
            }

            _human.IsFootIKEnabled = isOn;
            if (!isOn) _hudGroup.SetText("footik", "발 IK OFF");
            _hudGroup.SetText("culled", $"발 IK {(isOn ? "ON (Ctrl+Shift+1: 지면)" : "OFF")}");
        }

        /// <summary>
        /// 지면을 실제 지형 -> 가상 경사 10, 20, 30도 순으로 바꾼다.
        /// 가상 경사로 들어갈 때 오르막 방향을 캐릭터 정면으로 정한다.
        /// </summary>
        private void CycleFootIkTestGround()
        {
            _footIkTestGround = (_footIkTestGround + 1) % FOOT_IK_TEST_SLOPES.Length;

            Character player = _characters?.Player;
            if (_footIkTestGround == 1 && player != null)
            {
                Vertex3f forward, right;
                GetIkTestAxes(player.Forward, out forward, out right);
                _footIkTestUphill = forward;
            }

            ApplyFootIkTestGround();
            ResetFootIkTestStats();
            _hudGroup.SetText("culled", $"발 IK 지면: {GetFootIkTestGroundName()}");
        }

        /// <summary>
        /// 가상 경사의 오르막 방향을 반시계로 90도 돌린다. (정면 -> 왼쪽 -> 뒤 -> 오른쪽)
        /// </summary>
        private void RotateFootIkTestUphill()
        {
            _footIkTestUphill = new Vertex3f(-_footIkTestUphill.y, _footIkTestUphill.x, 0f);
            ResetFootIkTestStats();
            _hudGroup.SetText("culled", $"발 IK 오르막 방향 ({_footIkTestUphill.x:F2}, {_footIkTestUphill.y:F2})");
        }

        /// <summary>
        /// 골반 내림을 켜거나 끈다. 끄면 다리 IK 만 한다 (아래쪽 발이 닿지 못할 수 있다).
        /// </summary>
        private void ToggleFootIkTestPelvis()
        {
            FootPlacementIK foot = _human.FootIK;
            foot.IsPelvisEnabled = !foot.IsPelvisEnabled;
            ResetFootIkTestStats();
            _hudGroup.SetText("culled", $"발 IK 골반 내림 {(foot.IsPelvisEnabled ? "ON" : "OFF")}");
        }

        /// <summary>
        /// 지면 번호에 맞는 높이 함수와 기울기를 캐릭터에 붙인다.
        /// </summary>
        private void ApplyFootIkTestGround()
        {
            if (_footIkTestTerrainQuery == null) _footIkTestTerrainQuery = QueryFootIkTestTerrain;
            if (_footIkTestPlaneQuery == null) _footIkTestPlaneQuery = QueryFootIkTestPlane;

            float degree = FOOT_IK_TEST_SLOPES[_footIkTestGround];
            _footIkTestSlopeTan = (float)Math.Tan(degree * Math.PI / 180.0);
            _human.GroundHeightQuery = _footIkTestGround == 0 ? _footIkTestTerrainQuery : _footIkTestPlaneQuery;
        }

        /// <summary>
        /// 측정 최대값, NaN 횟수, 로그 기록을 지운다.
        /// </summary>
        private void ResetFootIkTestStats()
        {
            _footIkTestError = 0f;
            _footIkTestMaxError = 0f;
            _footIkTestNanCount = 0;
            _isFootIkTestErrorLogged = false;
        }

        /// <summary>
        /// 풀린 다리마다 발목 오차(실제 - 목표)와 NaN 을 잰다. 오차가 처음 넘치면 콘솔에 남긴다.
        /// </summary>
        private void MeasureFootIkTest(FootPlacementIK foot)
        {
            float error = 0f;

            for (int side = 0; side < 2; side++)
            {
                bool isLeft = side == 0;
                if (!foot.IsSolved(isLeft)) continue;

                Vertex3f result = foot.FootResult(isLeft);
                if (HasNaN(result) || HasNaN(foot.LegIK(isLeft).NewMidWorld))
                {
                    _footIkTestNanCount++;
                    continue;
                }

                float e = (result - foot.FootTarget(isLeft)).Length();
                if (e > error) error = e;
            }

            _footIkTestError = error;
            if (error > _footIkTestMaxError) _footIkTestMaxError = error;

            if (error > FOOT_IK_TEST_ERROR_LIMIT && !_isFootIkTestErrorLogged)
            {
                _isFootIkTestErrorLogged = true;
                Console.WriteLine($"[발 IK 테스트] {GetFootIkTestGroundName()}: 발목 오차 {error * 100f:F1}cm, 골반 {foot.PelvisOffset * 100f:F1}cm");
            }
        }

        /// <summary>
        /// HUD 를 처음 한 번 만든다.
        /// </summary>
        private void EnsureFootIkTestHud()
        {
            if (_isFootIkTestHudReady) return;

            _hudGroup.AddText("footik", x: 0.01f, y: 0.85f, fontSize: 0.7f, maxChars: 200,
                color: new Vertex4f(0.5f, 1f, 0.5f, 1f), initialText: "발 IK");
            _hudGroup.AddText("footik2", x: 0.01f, y: 0.82f, fontSize: 0.6f, maxChars: 240,
                color: new Vertex4f(0.5f, 1f, 0.5f, 1f), initialText: "");
            _isFootIkTestHudReady = true;
        }

        /// <summary>
        /// HUD 한 줄을 일정 주기로만 갱신한다. (문자열 할당 때문에)
        /// </summary>
        private void UpdateFootIkTestHud(FootPlacementIK foot, float duration)
        {
            _footIkTestHudTimer += duration;
            if (_footIkTestHudTimer < FOOT_IK_TEST_HUD_INTERVAL) return;
            _footIkTestHudTimer = 0f;

            Vertex3f a = foot.AnimAnkle(true), g = foot.GroundPoint(true), t = foot.FootTarget(true), r = foot.FootResult(true), o = foot.RootPosition;
            _hudGroup.SetText("footik2",
                $"원점({o.x:F2},{o.y:F2},{o.z:F2}) 발목({a.x:F2},{a.y:F2},{a.z:F2}) 들림{foot.Lift(true):F2} " +
                $"지면({g.x:F2},{g.y:F2},{g.z:F2}) 목표({t.x:F2},{t.y:F2},{t.z:F2}) 결과({r.x:F2},{r.y:F2},{r.z:F2})");

            _hudGroup.SetText("footik",
                $"발IK[{GetFootIkTestGroundName()}] 골반{(foot.IsPelvisEnabled ? "O" : "X")} 요청 {foot.PelvisOffset * 100f:F1}cm 실제 {foot.PelvisApplied * 100f:F1}cm | " +
                $"L {FormatFootIkTestSide(foot, true)} R {FormatFootIkTestSide(foot, false)} | " +
                $"오차 {_footIkTestError * 100f:F1}cm(최대 {_footIkTestMaxError * 100f:F1}) NaN {_footIkTestNanCount}");
        }

        /// <summary>
        /// 가상 평면을 캐릭터 둘레의 점 격자로 그린다.
        /// </summary>
        private void RenderFootIkTestPlane(Camera camera, Vertex4f color)
        {
            Vertex3f root = _human.ModelMatrix.Position;

            for (int i = -FOOT_IK_TEST_GRID_HALF; i <= FOOT_IK_TEST_GRID_HALF; i++)
            {
                for (int j = -FOOT_IK_TEST_GRID_HALF; j <= FOOT_IK_TEST_GRID_HALF; j++)
                {
                    float x = root.x + i * FOOT_IK_TEST_GRID_STEP;
                    float y = root.y + j * FOOT_IK_TEST_GRID_STEP;
                    float z = PlaneHeightFootIkTest(root, x, y);
                    Renderer.Renderer3d.RenderPoint(_colorShader, new Vertex3f(x, y, z), camera, color, FOOT_IK_TEST_GRID_DOT_SIZE);
                }
            }
        }

        /// <summary>
        /// 실제 바닥 높이: 지형과 구조물 윗면 (타일이 아직 없으면 null)
        /// </summary>
        private float? QueryFootIkTestTerrain(float x, float y)
        {
            if (_terrainStreamer == null) return null;

            Character player = _characters?.Player;
            if (player != null && (!player.Motion.IsGrounded || player.Motion.IsFloating)) return null;   // 떨어지거나 물에 떠 있는 동안에는 발을 바닥에 끌어당기지 않는다

            return player == null ? _terrainStreamer.SampleHeight(x, y) : SampleCharacterGround(x, y, player.FootWorld.z);
        }

        /// <summary>
        /// 가상 경사 높이: 캐릭터 위치를 지나고 `_footIkTestUphill` 쪽으로 올라가는 평면
        /// </summary>
        private float? QueryFootIkTestPlane(float x, float y)
        {
            if (_human == null) return null;
            return PlaneHeightFootIkTest(_human.ModelMatrix.Position, x, y);
        }

        /// <summary>
        /// `root` 를 지나는 가상 평면의 x, y 높이
        /// </summary>
        private float PlaneHeightFootIkTest(Vertex3f root, float x, float y)
        {
            float along = (x - root.x) * _footIkTestUphill.x + (y - root.y) * _footIkTestUphill.y;
            return root.z + along * _footIkTestSlopeTan;
        }

        /// <summary>
        /// 지면 이름 (HUD, 로그용)
        /// </summary>
        private string GetFootIkTestGroundName()
        {
            return _footIkTestGround == 0 ? "지형" : $"경사{FOOT_IK_TEST_SLOPES[_footIkTestGround]:F0}도";
        }

        // ── 정적 함수 ────────────────────────────────────────────────

        /// <summary>
        /// 발 하나의 상태 문구: 지면 높이 차이(cm)와 IK 를 풀었는지 (* = 풂, - = 생략, ? = 지면 없음)
        /// </summary>
        private static string FormatFootIkTestSide(FootPlacementIK foot, bool isLeft)
        {
            if (!foot.HasGround(isLeft)) return "?";
            return $"{foot.HeightDelta(isLeft) * 100f:F1}cm{(foot.IsSolved(isLeft) ? "*" : "-")} 접지{foot.FootWeight(isLeft):F2} 기울{foot.FootTilt(isLeft):F0}도";
        }
    }
}