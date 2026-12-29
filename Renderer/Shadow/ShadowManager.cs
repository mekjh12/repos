using Camera3d;
using Common.Abstractions;
using Geometry;
using OpenGL;
using Renderer;
using Shader;
using System;
using System.Collections.Generic;
using System.Text;
using ZetaExt;

namespace csgl3d
{
    /// <summary>
    /// 캐스케이드 섀도맵 전체를 맡는다. 캐스케이드 계산·UBO 갱신, 섀도맵 렌더, 디퍼드 연결을 한다.
    /// GL 컨텍스트가 현재일 때 만들어야 한다 (Init3d 이후).
    /// </summary>
    // 지형·나무 같은 캐스터는 이 클래스가 모른다. 폼이 AddCaster 로 등록한다.
    // 가장 가까운 캐스케이드는 매 프레임 다시 그린다. 먼 것은 그려 둔 섀도맵을 HOLD_FRAMES 까지 다시 쓴다.
    // 보이는 범위가 그려 둔 상자를 벗어나거나 해가 움직이면 바로 다시 그린다 (ShadowCascadeCalculator).
    // 설정은 아래 상수로 고정한다 (바꾸려면 상수를 고치고 다시 빌드).
    public sealed class ShadowManager : IDisposable
    {
        /// <summary>캐스케이드 하나의 섀도맵에 캐스터를 그린다. 캐스케이드마다 불린다.</summary>
        /// <param name="lightView">광원 view 행렬</param>
        /// <param name="lightProj">광원 직교 proj 행렬</param>
        /// <param name="cullPlanes">광원 상자 컬링 평면 6개 (월드)</param>
        /// <param name="cascadeIndex">이번 캐스케이드 번호 (0 = 가장 가까움, SPLITS 순서). 캐스터가 캐스케이드별로 품질을 낮추는 데 쓴다 (예: 먼 캐스케이드는 LOD 를 낮춤).</param>
        // 호출 전에 FBO·뷰포트·깊이 클리어와 렌더 상태(컬링 끔, 깊이 테스트 켬, DEPTH_CLAMP 켬)가 준비되어 있다.
        public delegate void CasterRenderer(Camera camera, CameraUBO cameraUbo,
            Matrix4x4f lightView, Matrix4x4f lightProj, Vertex4f[] cullPlanes, int cascadeIndex);

        // ── 설정 상수 ────────────────────────────────────────────────
        private static readonly float[] SPLITS = { 40f, 120f, 350f };   // 캐스케이드 끝 거리 bₖ (m), 오름차순 1~4개. 마지막 = 그림자 최대 거리. 350 m 밖에 그림자를 드리우는 캐스터는 없다
        private static readonly int[] HOLD_FRAMES = { 1, 2, 30 };     // 섀도맵을 다시 쓰는 가장 긴 프레임 수. 세 번째에는 움직이지 않는 구조물과 절벽만 있다
        private static readonly float[] HOLD_MARGINS = { 0f, 0.05f, 0.12f };   // 다시 쓰는 동안 카메라가 움직일 여유. 상자(와 텍셀)가 이 비율만큼 커진다
        private const float OVERLAP = 0.1f;                  // 인접 캐스케이드 겹침 비율
        private const int RESOLUTION = 2048;                 // 섀도맵 한 변 (2의 거듭제곱). 2048 → 1024: 잎 알파 테스트 겹침이 대부분이라 그림자 GPU 약 2ms 절감 (실측 3.94 → 1.85ms)
        private const int BORDER_TEXELS = 2;                 // 가장자리 여유 텍셀
        private const float CASTER_EXTENSION = 1000f;        // 태양 쪽 깊이 확장 (m). 프러스텀 밖 산·나무 그림자용
        private const float MIN_SUN_ELEVATION_DEG = 2f;      // 이 고도(도) 이하에서는 그림자 끔
        private const float NORMAL_OFFSET_TEXELS = 1.5f;     // 법선 방향 오프셋 (텍셀)
        private const float DEPTH_BIAS_TEXELS = 1.0f;        // 깊이 바이어스 (텍셀)
        private const float POLYGON_OFFSET_FACTOR = 0.0f;    // 기울기 비례 깊이 오프셋 배수 (8.3.4, 책은 3m). 0 이면 끔
        private const float POLYGON_OFFSET_UNITS = 0f;       // 상수 깊이 오프셋. 32비트 부동소수점 깊이라 단위가 값에 따라 달라져 0 으로 두고 DEPTH_BIAS_TEXELS 가 맡는다

        private readonly ShadowSettings _settings;
        private readonly ShadowCascadeCalculator _calculator;
        private readonly ShadowUbo _ubo;
        private readonly CascadeShadowMap _map;
        private readonly List<CasterRenderer> _casters = new List<CasterRenderer>();

        private bool _disposed;

        // ── 공개 ─────────────────────────────────────────────────────

        /// <summary>그림자 설정.</summary>
        public ShadowSettings Settings => _settings;

        /// <summary>그림자 사용 여부 (메뉴). false 면 계산과 렌더를 건너뛰고 디퍼드가 그림자 없이 그린다.</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>이번 프레임의 캐스케이드 계산 결과.</summary>
        public ShadowCascadeSet Cascades => _calculator.Result;

        /// <summary>섀도맵 깊이 Texture2DArray (디버그 뷰용).</summary>
        public CascadeShadowMap Map => _map;

        public ShadowManager()
        {
            _settings = CreateSettings();
            _calculator = new ShadowCascadeCalculator(_settings);
            _ubo = new ShadowUbo();
            _map = new CascadeShadowMap(_settings.Resolution, _settings.CascadeCount);
        }

        /// <summary>캐스터를 등록한다. 등록한 순서대로 불린다.</summary>
        public void AddCaster(CasterRenderer caster)
        {
            if (caster == null) throw new ArgumentNullException(nameof(caster));
            _casters.Add(caster);
        }

        /// <summary>그려 둔 섀도맵을 버리고 다음 프레임에 모두 다시 그린다. 그림자를 드리우는 것을 켜고 끌 때 부른다.</summary>
        public void Invalidate() => _calculator.Invalidate();

        private static ShadowSettings CreateSettings()
        {
            var s = new ShadowSettings
            {
                Splits = (float[])SPLITS.Clone(),
                Overlap = OVERLAP,
                Resolution = RESOLUTION,
                BorderTexels = BORDER_TEXELS,
                CasterExtension = CASTER_EXTENSION,
                MinSunElevationDegrees = MIN_SUN_ELEVATION_DEG,
                NormalOffsetTexels = NORMAL_OFFSET_TEXELS,
                DepthBiasTexels = DEPTH_BIAS_TEXELS,
                HoldFrames = (int[])HOLD_FRAMES.Clone(),
                HoldMargins = (float[])HOLD_MARGINS.Clone(),
            };
            s.Validate();   // 상수를 잘못 고치면 시작할 때 예외가 난다
            return s;
        }

        /// <summary>캐스케이드를 다시 계산하고 UBO 에 올린다. 카메라 위치와 태양 방향이 확정된 뒤 프레임당 한 번 부른다.</summary>
        /// <param name="sunDirection">SunLight.Direction (지표 → 태양)</param>
        public void Update(Camera camera, Vertex3f sunDirection)
        {
            if (!Enabled || !TryBuildFrustum(camera, out CameraFrustum frustum))
            {
                _calculator.Disable();
                _ubo.Update(null, _settings);
                return;
            }
            _calculator.Update(frustum, -sunDirection);
            _ubo.Update(_calculator.Result, _settings);
        }

        private static bool TryBuildFrustum(Camera camera, out CameraFrustum frustum)
        {
            frustum = default(CameraFrustum);
            if (camera.AspectRatio < 1e-3f) return false;

            // 컬링용 ViewFrustum 은 FOV 를 키워 쓰므로 그림자에는 실제 FOV 를 쓴다.
            // MathFast.Tan 은 근사일 수 있어 Math.Tan 을 쓴다.
            float g = 1.0f / (float)Math.Tan(camera.FOV * 0.5 * Math.PI / 180.0);
            frustum = new CameraFrustum(camera.Position, camera.Right, camera.Up, camera.Forward,
                                        focalLength: g, aspect: camera.AspectRatio);
            return true;
        }

        /// <summary>다시 그려야 하는 캐스케이드마다 캐스터를 광원 시점의 깊이로 섀도맵에 그린다. G-버퍼 패스보다 먼저 부른다.</summary>
        // 끝나면 프레임버퍼 0 으로 되돌린다 (뷰포트는 호출 측이 다시 잡는다).
        public void RenderDepth(Camera camera, CameraUBO cameraUbo)
        {
            ShadowCascadeSet set = _calculator.Result;
            if (_disposed || !Enabled || set == null || !set.Enabled || _casters.Count == 0) return;

            Gl.Disable(EnableCap.Blend);
            Gl.Disable(EnableCap.CullFace);       // 광원 공간이 왼손계라 감김이 뒤집힌다
            Gl.Disable(EnableCap.StencilTest);
            Gl.Enable(EnableCap.DepthTest);
            Gl.DepthMask(true);
            Gl.PolygonMode(MaterialFace.FrontAndBack, PolygonMode.Fill);
            Gl.Enable((EnableCap)Gl.DEPTH_CLAMP); // 상자 앞쪽(태양 쪽)에 있는 캐스터가 잘리지 않도록

            // 기울기 비례 깊이 오프셋 (식 8.85): 빛과 비스듬한 면일수록 더 멀리 민다.
            // 캐스터 셰이더가 gl_FragDepth 를 쓰면 적용되지 않는다.
            bool polygonOffset = POLYGON_OFFSET_FACTOR != 0f || POLYGON_OFFSET_UNITS != 0f;
            if (polygonOffset)
            {
                Gl.Enable(EnableCap.PolygonOffsetFill);
                Gl.PolygonOffset(POLYGON_OFFSET_FACTOR, POLYGON_OFFSET_UNITS);
            }

            for (int k = 0; k < set.Count; k++)
            {
                ShadowCascade c = set.Cascades[k];
                if (!c.IsRenderNeeded) continue;        // 그려 둔 것을 다시 쓴다
                c.IsRenderNeeded = false;

                // 레이어 바인딩 → 깊이 클리어 → 캐스터 순서대로 그리기
                _map.BindRenderTarget(k);
                Gl.ClearDepth(1.0);
                Gl.Clear(ClearBufferMask.DepthBufferBit);
                for (int i = 0; i < _casters.Count; i++)
                    _casters[i](camera, cameraUbo, c.LightView, c.LightProj, c.CullPlanes, k);
            }

            if (polygonOffset) Gl.Disable(EnableCap.PolygonOffsetFill);
            Gl.Disable((EnableCap)Gl.DEPTH_CLAMP);

            Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        }

        /// <summary>디퍼드 셰이더에 섀도맵과 디버그 모드를 올리고 UBO 를 다시 바인딩한다. 셰이더가 Bind 된 상태에서 부른다.</summary>
        // 다른 패스가 UBO 바인딩 포인트를 덮었을 수 있어 매 프레임 다시 잡는다.
        public void Bind(DeferredShadingShader shader, int debugMode)
        {
            shader.LoadCascadeShadowMap(_map.Texture);
            shader.LoadShadowDebug(debugMode);
            _ubo.Rebind();
        }

        // ── 해제 ─────────────────────────────────────────────────────

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _casters.Clear();
            _map.Dispose();
            _ubo.Dispose();
        }

        #region 디버그

        /// <summary>캐스케이드 정보를 콘솔에 출력하고 HUD 에 쓸 한 줄을 돌려준다 (F6).</summary>
        public string DumpCascades(float sunElevationDeg)
        {
            ShadowCascadeSet set = _calculator.Result;
            if (set == null) return "그림자 미초기화";
            if (!Enabled) return "그림자 꺼짐 (메뉴에서 켜기)";

            if (!set.Enabled)
            {
                Console.WriteLine("[Shadow] 비활성: 태양이 너무 낮거나 지평선 아래");
                return $"그림자 꺼짐 (태양 고도 {sunElevationDeg:F1}도, 최소 {_settings.MinSunElevationDegrees}도)";
            }

            var sb = new StringBuilder();
            sb.AppendLine($"[Shadow] 캐스케이드 {set.Count}개, 해상도 {_settings.Resolution}²");
            for (int k = 0; k < set.Count; k++)
            {
                ShadowCascade c = set.Cascades[k];
                sb.AppendLine(
                    $"  #{k}  {c.Near,7:F1} ~ {c.Far,7:F1} m   한 변 {c.Diameter,6:F0} m   텍셀 {c.TexelSize * 100f,6:F1} cm   깊이 {c.ZRange,7:F0} m");
            }
            Console.Write(sb.ToString());

            ShadowCascade c0 = set.Cascades[0], cl = set.Cascades[set.Count - 1];
            return $"그림자 {set.Count}단  텍셀 {c0.TexelSize * 100f:F1}cm ~ {cl.TexelSize * 100f:F1}cm";
        }

        /// <summary>HUD 용 상태 문자열.</summary>
        public string StateText
        {
            get
            {
                ShadowCascadeSet set = _calculator.Result;
                if (set == null) return "미초기화";
                if (!Enabled) return "메뉴에서 꺼짐";
                if (!set.Enabled) return "꺼짐";

                return $"켜짐 {set.Count}단";
            }
        }

        #endregion

        #region Obsolete (사용 안 함)

        // 예전 방식. 컬링 프러스텀은 FOV 를 키워 쓰므로 지금은 실제 FOV 로 만드는 TryBuildFrustum(camera, out frustum) 을 쓴다.
        private bool _frustumWarned;

        // 시야 프러스텀 꼭짓점에서 카메라 정보를 역산한다.
        //  F = 눈에서 각 꼭짓점으로 향하는 벡터의 합 (대칭 프러스텀이면 시선 축)
        //  R = F × (0,0,1),  U = R × F
        //  g, s = 꼭짓점의 (x/깊이, y/깊이) 최댓값
        private bool TryBuildFrustum(Camera camera, Polyhedron poly, out CameraFrustum frustum)
        {
            frustum = default(CameraFrustum);

            if (poly == null || poly.VertexCount < 8) return false;

            Vertex3f eye = camera.Position;
            Vertex3f[] v = poly.Vertices;
            int count = poly.VertexCount;

            double sx = 0, sy = 0, sz = 0;
            for (int i = 0; i < count; i++)
            {
                sx += v[i].x - eye.x;
                sy += v[i].y - eye.y;
                sz += v[i].z - eye.z;
            }
            double fl = Math.Sqrt(sx * sx + sy * sy + sz * sz);
            if (fl < 1e-9) return false;
            double fx = sx / fl, fy = sy / fl, fz = sz / fl;

            double rx = fy, ry = -fx;
            double rl = Math.Sqrt(rx * rx + ry * ry);
            if (rl < 1e-6) { rx = 1; ry = 0; rl = 1; }   // 거의 수직으로 보는 경우
            rx /= rl; ry /= rl;
            double ux = ry * fz, uy = -rx * fz, uz = rx * fy - ry * fx;

            double ax = 0, ay = 0, minX = double.MaxValue, maxX = double.MinValue;
            for (int i = 0; i < count; i++)
            {
                double dx = v[i].x - eye.x, dy = v[i].y - eye.y, dz = v[i].z - eye.z;
                double depth = dx * fx + dy * fy + dz * fz;
                if (depth < 1e-6) continue;

                double x = (dx * rx + dy * ry) / depth;
                double y = (dx * ux + dy * uy + dz * uz) / depth;
                if (Math.Abs(x) > ax) ax = Math.Abs(x);
                if (Math.Abs(y) > ay) ay = Math.Abs(y);
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
            }
            if (ax < 1e-6 || ay < 1e-6) return false;

            if (!_frustumWarned && Math.Abs(minX + maxX) > 1e-3 * ax)
            {
                _frustumWarned = true;
                Console.WriteLine("[Shadow] 경고: 시야 프러스텀이 camera.Position 기준 대칭이 아닙니다. 눈 위치/프러스텀 생성 기준을 확인하세요.");
            }

            frustum = new CameraFrustum(
                eye,
                new Vertex3f((float)rx, (float)ry, 0f),
                new Vertex3f((float)ux, (float)uy, (float)uz),
                new Vertex3f((float)fx, (float)fy, (float)fz),
                focalLength: (float)(1.0 / ay),
                aspect: (float)(ax / ay));
            return true;
        }

        #endregion
    }
}