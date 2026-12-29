using Common;
using OpenGL;
using Renderer;
using System;

namespace Light
{
    /// <summary>
    /// 장면 조명 값. 태양 고도가 바뀔 때 <see cref="UpdateByElevation"/> 으로 갱신한다.
    ///
    /// 태양색·태양 강도·하늘 앰비언트·지면 반사 앰비언트·노출을 모두 하늘과 같은 대기 모델
    /// (<see cref="AtmosphereLighting"/>) 에서 뽑으므로 하늘과 지면의 색이 어긋나지 않는다.
    /// 단위는 하늘 LUT 와 같은 선형 HDR 이고, 디퍼드 셰이더가 같은 톤맵을 적용한다.
    ///
    /// 대기 상수를 바꿨다면(AtmosphereDataBuilder 속성 변경) <see cref="SetAtmosphere"/> 로 같은 값을 넘긴다.
    /// </summary>
    public class SceneLighting
    {
        // ── 태양 직사광 페이드 ───────────────────────────────
        // 그림자는 태양 고도가 MIN_SUN_ELEVATION_DEG(ShadowManager) 아래면 꺼진다. 그때 직사광이 남아 있으면
        // 그림자가 한꺼번에 사라지며 화면이 튄다. 그래서 직사광을 그 고도에서 0 으로 만든다.
        // ※ ShadowManager.MIN_SUN_ELEVATION_DEG 를 바꾸면 이 값도 같이 바꾼다 (황금시간대를 늘리려면 둘 다 낮춘다).
        public const float SUN_FADE_END_DEG = 2.0f;     // 이 고도 이하: 직사광 0
        public const float SUN_FADE_FULL_DEG = 3.0f;    // 이 고도 이상: 직사광 100%

        // ── 감마 변환 (IsGammaCorrected) ─────────────────────
        // 텍스처의 색을 2.2 제곱해 빛의 세기로 계산하고, 화면에 낼 때 되돌린다 (inc_sky_light.glsl 의 ToLinear, ToneMap).
        // 하늘과 구름, 공기 원근은 감마 없이 보고 맞춘 색이라 그대로 둔다. 땅의 빛만 아래 배율로 바꾸고, 노출도 바꾸지 않는다.
        public const float GAMMA = 2.2f;                // 화면의 감마
        public const double GAMMA_LIGHT_SCALE = 0.5;    // 땅의 빛 전체 배율. 낮(고도 30도)의 햇빛 받는 중간색 땅이 감마 변환을 끈 것과 같은 밝기가 된다
        public const double GAMMA_AMBIENT_SCALE = 1.65; // 하늘 앰비언트 추가 배율. 그늘 밝기가 기본값일 때의 값이다. 1 이면 물리 단위 그대로이고 그늘이 조금 어둡다
        private const double GAMMA_DUSK_AMBIENT = 0.36; // 해가 진 뒤 추가 배율에서 남기는 비율. 그대로 두면 땅거미가 질 때 땅이 하늘보다 밝다 (감마는 어두운 빛일수록 많이 끌어올린다)
        private const double GAMMA_DUSK_DEG = -8.0;     // 이 고도 이하: GAMMA_DUSK_AMBIENT 만 남긴다
        private const double GAMMA_DAY_DEG = 14.0;      // 이 고도 이상: 추가 배율을 모두 쓴다
        private const double NIGHT_MATCH_ALBEDO = 0.35; // 밤 바닥값을 맞추는 기준 색. 이 색의 땅이 밤에 감마 변환을 끈 것과 같은 밝기가 된다

        // ── 감마 변환을 끈 때의 보정 ─────────────────────────
        // 텍스처의 색을 그대로 쓰면 빛의 세기보다 크다. 물리 단위 그대로 비추면 낮에 하얗게 날아가고 그늘이 너무 어둡다.
        // 자동 노출과 구름은 감마 변환을 켜도 이 배율로 잰 빛을 쓴다. 그래야 하늘의 밝기가 바뀌지 않는다.
        public const double GROUND_LIGHT_SCALE = 0.35;  // 지면 조명(직사광+앰비언트) 전체 배율
        public const double AMBIENT_BOOST = 4.0;        // 하늘 앰비언트 추가 배율 (그늘 밝기)
        public const float DEFAULT_SHADE_BRIGHTNESS = 1.6f;     // ShadeBrightness 의 기본값. 태양 고도 30도에서 그늘진 땅이 햇빛 받는 땅의 약 40% 밝기로 보인다 (1 이면 30%)
        private const double SHADE_FULL_DEG = 20.0;     // 이 고도 이상: 그늘 밝기를 모두 곱한다. 0도에서는 곱하지 않는다. 해가 낮으면 그늘과 햇빛의 차이가 이미 작아서, 곱하면 하늘보다 땅이 밝아진다
        private const double OVERCAST_SUN = 0.12;       // 온통 안개일 때 땅에 곧장 닿는 햇빛의 비율
        private const double OVERCAST_SPREAD = 0.45;    // 온통 안개에 막힌 햇빛 가운데 하늘빛이 되어 닿는 비율
        public const double AMBIENT_DESAT = 0.35;       // 하늘 앰비언트 채도를 줄이는 비율 (그늘이 너무 파랗지 않게)

        // 직사광만의 추가 배율. 햇빛 받는 면이 밝아 보이면 낮추고(그늘은 그대로), 어두워 보이면 올린다.
        // 낮추면 햇빛면과 그늘면의 대비가 줄어든다. (0.85: 정오 햇빛면 약 -7%, 그늘면 변화 없음)
        public const double SUN_LIGHT_SCALE = 0.85;

        // ── 밤 바닥값 (선형 복사휘도 계수) ───────────────────
        // 앰비언트/하늘이 이 값 아래로 내려가지 않게 제곱합으로 섞는다. 임계값이 없어서 낮에는 영향이 없고 밤에만 남는다.
        private static readonly double[] NIGHT_AMBIENT = { 0.0085, 0.0129, 0.0267 };
        private static readonly double[] NIGHT_SKY = { 0.0034, 0.0052, 0.0097 };

        // ── 지면 반사 ────────────────────────────────────────
        private static readonly double[] GROUND_ALBEDO = { 0.13, 0.12, 0.10 };

        // ── 자동 노출 ────────────────────────────────────────
        // 장면이 정오 밝기의 ADAPT_START_RATIO 아래로 어두워지면 노출을 올려 눈의 적응을 흉내 낸다.
        private const double ALBEDO_REF = 0.18;         // 장면 밝기를 재는 기준 알베도
        private const double ADAPT_START_RATIO = 0.35;
        private const double ADAPT_STRENGTH = 0.45;
        private const double MAX_BOOST = 6.0;

        // ── 공기 원근 (inc_aerial.glsl) ──────────────────────
        public const float DEFAULT_AIR_DENSITY = 0.00005f;      // AirDensity 의 기본값 (1/m)
        public const float DEFAULT_HAZE_THICKNESS = 500.0f;     // HazeThickness 의 기본값 (m)
        public const float DEFAULT_HAZE_BASE = 110.0f;          // HazeBase 의 기본값 (m). 구이린의 들판이 110 ~ 140 m 이다

        // ── 공개 값 (UBO 로 간다) ────────────────────────────

        /// <summary>
        /// 그늘 밝기. 낮의 하늘 앰비언트와 지면 반사에 곱한다. 해가 낮아질수록 덜 곱하고 지면 곱하지 않는다. 바꾸면 바로 다시 계산한다 (UBO 에 올리려면 LightingManager.SetDirty 를 부른다).
        /// 하늘과 구름의 색, 노출, 밤의 밝기는 바뀌지 않는다.
        /// </summary>
        public float ShadeBrightness
        {
            get { return _shadeBrightness; }
            set
            {
                if (_shadeBrightness == value) return;
                _shadeBrightness = value;
                _valid = false;
                UpdateByElevation(_lastElevation);
            }
        }

        /// <summary>
        /// 감마 변환을 하는가. 끄면 텍스처의 색에 빛을 바로 곱하던 예전 계산으로 돌아간다. 하늘과 구름의 색은 어느 쪽이나 같다.
        /// 바꾸면 바로 다시 계산한다. UBO 에 올리려면 LightingManager.SetDirty 를 부른다.
        /// </summary>
        public bool IsGammaCorrected
        {
            get { return _isGammaCorrected; }
            set
            {
                if (_isGammaCorrected == value) return;
                _isGammaCorrected = value;
                _valid = false;
                UpdateByElevation(_lastElevation);
            }
        }

        /// <summary>
        /// 하늘이 흐린 정도 (0 = 맑음, 1 = 온통 안개). 땅에 닿는 햇빛이 줄어 그림자가 옅어지고, 줄어든 만큼 하늘빛이 는다. 하늘과 구름의 색은 바뀌지 않는다.
        /// 바꾸면 바로 다시 계산한다. UBO 에 올리려면 LightingManager.SetDirty 를 부른다.
        /// </summary>
        public float Overcast
        {
            get { return _overcast; }
            set
            {
                if (_overcast == value) return;
                _overcast = value;
                _valid = false;
                UpdateByElevation(_lastElevation);
            }
        }

        /// <summary>그늘 밝기와 감마 변환을 넣지 않은 하늘빛 (선형 HDR, 크기 포함). 구름이 쓴다.</summary>
        public Vertex3f SkyAmbient { get; private set; }

        /// <summary>감마 변환을 넣지 않은 햇빛 (선형 HDR, 크기와 페이드 포함). 구름이 쓴다.</summary>
        public Vertex3f SkySunlight { get; private set; }

        /// <summary>하늘 앰비언트 색 (최대 채널 1 로 정규화). 크기는 <see cref="AmbientIntensity"/>.</summary>
        public Vertex3f AmbientColor { get; set; }

        /// <summary>하늘 앰비언트 크기 (선형 HDR 복사휘도 계수. 알베도에 곱한다).</summary>
        public float AmbientIntensity { get; set; } = 1.0f;

        /// <summary>
        /// 지표로부터 태양으로 향하는 단위벡터
        /// </summary>
        public Vertex3f SunDirection { get; set; }

        /// <summary>태양빛 색 (대기 투과율, 최대 채널 1 로 정규화). 크기는 <see cref="SunIntensity"/>.</summary>
        public Vertex3f SunColor { get; set; }

        /// <summary>
        /// 태양빛 크기 (선형 HDR. ESun × 투과율 / π × 보정 × 지평선 페이드). 알베도 × cosθ 에 곱한다.
        /// 지평선 근처에서는 0 이 된다.
        /// </summary>
        public float SunIntensity { get; set; }

        /// <summary>지면 반사 앰비언트 (아래를 향한 면이 받는 빛, 선형 HDR 복사휘도 계수).</summary>
        public Vertex3f GroundAmbient { get; private set; }

        /// <summary>밤하늘 바닥 복사휘도 (하늘 픽셀에 제곱합으로 섞는다).</summary>
        public Vertex3f NightSky { get; private set; }

        /// <summary>하늘과 지면에 공통으로 쓰는 노출 (자동 조절됨).</summary>
        public float Exposure { get; private set; }

        /// <summary>공기의 짙기 (1/m, 바닥 높이에서). 클수록 먼 산이 뿌옇다. 0 이면 공기 원근을 끈다. 바꾼 뒤에는 LightingManager.SetDirty 를 부른다.</summary>
        public float AirDensity { get; set; } = DEFAULT_AIR_DENSITY;

        /// <summary>안개의 두께 (m). 바닥에서 이만큼 올라갈 때마다 약 0.37배로 옅어진다. 작을수록 골짜기에만 깔린다.</summary>
        public float HazeThickness { get; set; } = DEFAULT_HAZE_THICKNESS;

        /// <summary>안개가 깔린 바닥의 높이 (월드 z, m). 이보다 낮은 곳은 모두 같은 짙기이다.</summary>
        public float HazeBase { get; set; } = DEFAULT_HAZE_BASE;

        /// <summary>직사광 페이드 (0~1).</summary>
        public float SunFade { get; private set; }

        /// <summary>
        /// 앰비언트·투과율 계산에 쓰는 카메라 고도 (m). 10 m 이상 바뀐 뒤 다음 <see cref="UpdateByElevation"/> 에 반영된다.
        /// </summary>
        public float CameraAltitude { get; set; } = 100.0f;

        // ── 내부 상태 ────────────────────────────────────────
        private sealed class Solution
        {
            public readonly double[] T = new double[3];         // 태양 투과율
            public readonly double[] SkyRaw = new double[3];    // 하늘 적분 원본
            public readonly double[] SkyD = new double[3];      // 보정(채도·배율) 후
            public readonly double[] SkyAmb = new double[3];    // + 밤 바닥
            public readonly double[] SunRad = new double[3];    // 태양 복사휘도 계수 (페이드 전)
            public readonly double[] GroundD = new double[3];   // 지면 반사 (밤 바닥 전)
            public readonly double[] Sun = new double[3];       // 땅에 쓰는 햇빛 (페이드 전)
            public readonly double[] Ambient = new double[3];   // 땅에 쓰는 하늘 앰비언트
            public readonly double[] Bounce = new double[3];    // 땅에 쓰는 지면 반사
            public double Fade;
            public double Luminance;                            // 장면 밝기 (알베도 ALBEDO_REF 수평면)
        }

        private AtmosphereLighting _atmo;
        private readonly Solution _sol = new Solution();
        private double _yRef;                                   // 정오 장면 밝기
        private float _shadeBrightness = DEFAULT_SHADE_BRIGHTNESS;  // 그늘 밝기 (ShadeBrightness)
        private bool _isGammaCorrected;                         // 감마 변환을 하는가 (IsGammaCorrected). 처음에는 끔
        private float _overcast;                                // 하늘이 흐린 정도 (Overcast)
        private bool _valid;
        private float _lastElevation = 6.0f;
        private float _lastAltitude;

        public SceneLighting()
            : this(AtmosphereDataBuilder.CreateDefault())
        {
        }

        public SceneLighting(AtmosphereData atmosphere)
        {
            SunDirection = new Vertex3f(1.0f, 0.0f, 0.1f).Normalized;
            NightSky = new Vertex3f((float)NIGHT_SKY[0], (float)NIGHT_SKY[1], (float)NIGHT_SKY[2]);
            SetAtmosphere(atmosphere);                          // 기본값: 고도 6도 (일출 직후) 로 계산한다
        }

        /// <summary>
        /// 하늘에 쓰는 것과 같은 대기 상수를 지정하고 현재 고도로 다시 계산한다.
        /// </summary>
        public void SetAtmosphere(AtmosphereData atmosphere)
        {
            _atmo = new AtmosphereLighting(atmosphere);

            // 정오 기준 밝기 (노출 적응의 기준)
            Solve(90.0, CameraAltitude, _sol);
            _yRef = _sol.Luminance;

            _valid = false;
            UpdateByElevation(_lastElevation);
        }

        /// <summary>
        /// 태양 고도각(도)에 따라 태양색·강도·앰비언트·노출을 갱신한다.
        /// 태양 방향이 바뀔 때마다 호출한다 (LightingManager.SetSunDirection 이 대신 불러 준다).
        /// 고도 변화가 0.01° 미만이고 카메라 고도 변화가 10 m 미만이면 건너뛴다.
        /// 앰비언트는 방위각과 무관하므로 고도만 받는다.
        /// </summary>
        public void UpdateByElevation(float elevationDeg)
        {
            if (elevationDeg < -90.0f) elevationDeg = -90.0f;
            if (elevationDeg > 90.0f) elevationDeg = 90.0f;

            if (_valid
                && Math.Abs(elevationDeg - _lastElevation) < 0.01f
                && Math.Abs(CameraAltitude - _lastAltitude) < 10.0f)
                return;

            _lastElevation = elevationDeg;
            _lastAltitude = CameraAltitude;
            _valid = true;

            Solution s = _sol;
            Solve(elevationDeg, CameraAltitude, s);

            // 자동 노출: 그늘 밝기와 감마 변환을 넣지 않고 잰다. 넣으면 그늘을 밝힐 때 하늘까지 어두워진다
            // 정오보다 충분히 어두워지면 올린다 (나이트 바닥값 덕분에 MAX_BOOST 에서 멈춘다)
            double y0 = _yRef * ADAPT_START_RATIO;
            double boost = Clamp(Math.Pow(y0 / Math.Max(s.Luminance, 1e-9), ADAPT_STRENGTH), 1.0, MAX_BOOST);
            Exposure = (float)(_atmo.BaseExposure * boost);

            // 구름이 쓰는 빛: 하늘과 함께 보고 맞춘 값이라 바꾸지 않는다
            SkyAmbient = ToVertex(s.SkyAmb, 1.0);
            SkySunlight = ToVertex(s.SunRad, s.Fade);

            // 땅과 물체가 받는 빛의 배율
            double shadeWeight = SmoothStep(0.0, SHADE_FULL_DEG, elevationDeg);
            double shade = 1.0 + (_shadeBrightness - 1.0) * shadeWeight;
            double sunScale = 1.0;
            double skyScale = shade;
            if (_isGammaCorrected)
            {
                double defaultShade = 1.0 + (DEFAULT_SHADE_BRIGHTNESS - 1.0) * shadeWeight;
                sunScale = GAMMA_LIGHT_SCALE / (GROUND_LIGHT_SCALE * SUN_LIGHT_SCALE);
                double dusk = GAMMA_DUSK_AMBIENT + (1.0 - GAMMA_DUSK_AMBIENT) * SmoothStep(GAMMA_DUSK_DEG, GAMMA_DAY_DEG, elevationDeg);
                skyScale = GAMMA_LIGHT_SCALE * GAMMA_AMBIENT_SCALE * dusk / (GROUND_LIGHT_SCALE * AMBIENT_BOOST) * shade / defaultShade;
            }

            // 태양, 하늘 앰비언트(밤 바닥과 섞음), 지면 반사(처마 밑과 벽이 받는 빛)
            double sunH = Math.Max(Math.Sin(elevationDeg * Math.PI / 180.0), 0.0) * s.Fade;
            for (int c = 0; c < 3; c++)
            {
                double night = _isGammaCorrected ? GetLinearNight(NIGHT_AMBIENT[c]) : NIGHT_AMBIENT[c];
                double sun = s.SunRad[c] * sunScale;
                double sky = s.SkyD[c] * skyScale;
                double lost = sun * (1.0 - OVERCAST_SUN) * _overcast;       // 안개에 막힌 햇빛
                sun -= lost;
                sky += lost * sunH * OVERCAST_SPREAD;
                double bounce = _isGammaCorrected ? GROUND_ALBEDO[c] * (sun * sunH + sky) : s.GroundD[c] * shade;
                s.Sun[c] = sun;
                s.Ambient[c] = Quad(sky, night);
                s.Bounce[c] = Quad(bounce, night);
            }

            // 색(최대 채널 1 로 정규화) + 크기
            double sunMax = Math.Max(MaxChannel(s.Sun), 1e-12);
            SunColor = ToVertex(s.Sun, 1.0 / sunMax);
            SunIntensity = (float)(sunMax * s.Fade);
            SunFade = (float)s.Fade;

            double ambMax = Math.Max(MaxChannel(s.Ambient), 1e-12);
            AmbientColor = ToVertex(s.Ambient, 1.0 / ambMax);
            AmbientIntensity = (float)ambMax;

            GroundAmbient = ToVertex(s.Bounce, 1.0);
        }

        /// <summary>
        /// 한 고도의 조명 값을 계산한다 (복사휘도 계수 단위. 알베도에 곱하면 반사 복사휘도).
        /// </summary>
        private void Solve(double elevationDeg, double altitude, Solution s)
        {
            double sinE = Math.Sin(elevationDeg * Math.PI / 180.0);

            // 태양: ESun × 투과율 / π
            _atmo.SunTransmittance(elevationDeg, altitude, s.T);
            s.Fade = SmoothStep(SUN_FADE_END_DEG, SUN_FADE_FULL_DEG, elevationDeg);
            for (int c = 0; c < 3; c++)
                s.SunRad[c] = _atmo.ESun * s.T[c] / Math.PI * GROUND_LIGHT_SCALE * SUN_LIGHT_SCALE;

            // 하늘 앰비언트: 채도를 줄이고 배율을 곱한 뒤 밤 바닥과 제곱합으로 섞는다
            _atmo.SkyAmbient(elevationDeg, altitude, s.SkyRaw);
            double yl = Luminance(s.SkyRaw);
            double boost = AMBIENT_BOOST * GROUND_LIGHT_SCALE;
            for (int c = 0; c < 3; c++)
            {
                s.SkyD[c] = (s.SkyRaw[c] + (yl - s.SkyRaw[c]) * AMBIENT_DESAT) * boost;
                s.SkyAmb[c] = Quad(s.SkyD[c], NIGHT_AMBIENT[c]);
            }

            // 지면 반사: 땅이 받은 (직사광 수평 성분 + 하늘빛) 을 알베도만큼 되돌려 보낸다
            double sunH = Math.Max(sinE, 0.0) * s.Fade;
            for (int c = 0; c < 3; c++)
                s.GroundD[c] = GROUND_ALBEDO[c] * (s.SunRad[c] * sunH + s.SkyD[c]);

            // 장면 밝기 (자동 노출용)
            s.Luminance = ALBEDO_REF * (Luminance(s.SunRad) * sunH + Luminance(s.SkyAmb));
        }

        /// <summary>감마 변환을 할 때의 밤 바닥값. NIGHT_MATCH_ALBEDO 색의 땅이 감마 변환을 끈 것과 같은 화면 값이 되게 한다. 노출을 먼저 정한 뒤에 부른다.</summary>
        private double GetLinearNight(double night)
        {
            double screen = 1.0 - Math.Exp(-Exposure * NIGHT_MATCH_ALBEDO * night);
            return -Math.Log(1.0 - Math.Pow(screen, GAMMA)) / (Exposure * Math.Pow(NIGHT_MATCH_ALBEDO, GAMMA));
        }

        // ── 헬퍼 ─────────────────────────────────────────────

        private static Vertex3f ToVertex(double[] rgb, double scale)
        {
            return new Vertex3f((float)(rgb[0] * scale), (float)(rgb[1] * scale), (float)(rgb[2] * scale));
        }

        private static double MaxChannel(double[] rgb)
        {
            return Math.Max(rgb[0], Math.Max(rgb[1], rgb[2]));
        }

        private static double Luminance(double[] rgb)
        {
            return 0.2126 * rgb[0] + 0.7152 * rgb[1] + 0.0722 * rgb[2];
        }

        private static double Quad(double a, double b)
        {
            return Math.Sqrt(a * a + b * b);
        }

        private static double Clamp(double v, double lo, double hi)
        {
            return v < lo ? lo : (v > hi ? hi : v);
        }

        private static double SmoothStep(double a, double b, double x)
        {
            double t = Clamp((x - a) / (b - a), 0.0, 1.0);
            return t * t * (3.0 - 2.0 * t);
        }

        // UBO 구조체로 변환
        public LightingUBO ToUBO()
        {
            return new LightingUBO
            {
                // 색과 강도를 따로 보낸다. 강도는 디퍼드 셰이더가 곱한다.
                AmbientData = new Vertex4f(
                    AmbientColor.x,
                    AmbientColor.y,
                    AmbientColor.z,
                    AmbientIntensity
                ),
                // 지표 → 태양 방향 (셰이더의 lightDir 과 같은 방향)
                SunLightDirection = new Vertex4f(
                    SunDirection.x,
                    SunDirection.y,
                    SunDirection.z,
                    0.0f                // 미사용
                ),
                SunLightColor = new Vertex4f(
                    SunColor.x,
                    SunColor.y,
                    SunColor.z,
                    SunIntensity
                ),
                GroundAmbient = new Vertex4f(
                    GroundAmbient.x,
                    GroundAmbient.y,
                    GroundAmbient.z,
                    0.0f
                ),
                SkyParams = new Vertex4f(
                    Exposure,
                    AirDensity,
                    1.0f / Math.Max(HazeThickness, 1.0f),
                    HazeBase
                ),
                NightSky = new Vertex4f(
                    NightSky.x,
                    NightSky.y,
                    NightSky.z,
                    _isGammaCorrected ? GAMMA : 1.0f
                )
            };
        }
    }
}