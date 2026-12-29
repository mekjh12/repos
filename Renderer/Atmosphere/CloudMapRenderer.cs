using Common;
using Common.Abstractions;
using OpenGL;
using Shader;
using System;

namespace Renderer
{
    /// <summary>
    /// # 구름 지도 렌더러
    /// 구름을 화면이 아니라 **하늘의 방향**에 굽는다. 디퍼드가 하늘 LUT 와 함께 읽는다.
    ///
    /// ## 순서
    /// 1. `Update`: 프레임마다 타일 하나(128 x 128)를 굽는다. 64 프레임이면 한 장이 끝난다
    /// 2. `Bind`: 다 구운 두 장을 디퍼드에 넘긴다. 다음 장을 굽는 동안 앞 장에서 뒤 장으로 서서히 넘어간다
    ///
    /// ## 지도 세 장
    /// | 이름 | 하는 일 |
    /// |---|---|
    /// | `_prev` | 사라지는 장 |
    /// | `_cur` | 나타나는 장 |
    /// | `_next` | 굽는 중인 장 |
    ///
    /// > 카메라를 돌려도 비용이 그대로다. 걷거나 바람이 불어 어긋나는 만큼은 디퍼드가 읽는 자리를 옮겨 맞춘다
    ///
    /// ! 카메라는 구름층 아래에 있어야 한다. `CLOUD_BOTTOM` 위로 올라가면 구름을 그리지 않는다
    /// </summary>
    public class CloudMapRenderer : IDisposable
    {
        private const int MAP_SIZE = 1024;              // 구름 지도 한 변의 텍셀 수
        private const int TILE_SIZE = 128;              // 한 프레임에 굽는 타일 한 변의 텍셀 수 (8 의 배수, MAP_SIZE 의 약수)
        private const int TILES_PER_SIDE = MAP_SIZE / TILE_SIZE;            // 한 변의 타일 수
        private const int TILE_COUNT = TILES_PER_SIDE * TILES_PER_SIDE;     // 한 장의 타일 수 (= 한 장을 굽는 프레임 수)
        private const int MAP_COUNT = 3;                // 지도 장수

        private const float EARTH_RADIUS = 6_356_000f;  // 지구 반지름 (m). inc_cloud.glsl 의 CLOUD_EARTH_RADIUS 와 같은 값
        internal const float CLOUD_BOTTOM = 3_000f;      // 구름층 하단 고도 (m). 가장 높은 산보다 높아야 한다
        internal const float CLOUD_TOP = 6_500f;         // 구름층 상단 고도 (m). 실제 구름은 층의 80% 높이까지만 생긴다
        private const float CLOUD_REF_ALTITUDE = 3_500f;    // 읽는 자리를 옮길 때 구름이 있다고 보는 고도 (m)
        private const float REBAKE_DISTANCE = 3_000f;   // 카메라가 이만큼 멀어지면 한 프레임에 통째로 다시 굽는다 (m, 순간이동)
        private const float REBAKE_SUN_COS = 0.99939f;  // 태양이 이보다 크게 움직이면 통째로 다시 굽는다 (cos 2도)

        /// <summary>
        /// 지도 한 장을 굽기 시작할 때의 상태. 다 구울 때까지 이 값을 쓴다.
        /// </summary>
        private struct Capture
        {
            public Vertex3f CameraPos;      // 카메라 위치 (월드)
            public Vertex3f SunDir;         // 표면 -> 태양
            public Vertex3f SunRadiance;    // 햇빛 (색 x 크기)
            public Vertex3f SkyAmbient;     // 하늘빛 (색 x 크기)
            public float Time;              // 경과 시간 (초)
        }

        private readonly CloudMapShader _shader;                    // 타일을 굽는 셰이더
        private readonly CloudNoiseGenerator _noise;                // 3D 노이즈 텍스처
        private readonly uint[] _maps = new uint[MAP_COUNT];        // 지도 텍스처
        private readonly Capture[] _captures = new Capture[MAP_COUNT];  // 지도마다의 굽기 상태
        private readonly Vertex3f _windDir = new Vertex3f(1f, 0f, 0f);  // 바람 방향 (정규화)

        private int _prev = 0;                      // 사라지는 장의 번호
        private int _cur = 0;                       // 나타나는 장의 번호
        private int _next = 1;                      // 굽는 중인 장의 번호
        private int _tile = 0;                      // 다음에 구울 타일 번호
        private bool _isReady = false;              // 읽을 수 있는 지도가 있는가
        private bool _paramDirty = true;            // 구름 파라미터가 바뀌었는가
        private float _elapsedTime = 0f;            // 경과 시간 (초, 바람)
        private Vertex3f _cameraPos;                // 이번 프레임의 카메라 위치
        private bool _disposed;                     // 해제했는가

        private float _cloudCoverage = 0.8f;        // 구름의 양 (0 = 맑음, 1 = 흐림)
        private float _cloudSpeed = 10f;            // 구름이 흐르는 속도 (m/s)
        private float _cloudScale = 0.0001f;        // 노이즈 스케일 (작을수록 덩어리가 크다)
        private float _eccentricity = 0.6f;         // 앞쪽 산란의 비대칭 계수
        private int _sampleCountMin = 16;           // 최소 샘플 수 (머리 위)
        private int _sampleCountMax = 64;           // 최대 샘플 수 (지평선 쪽은 두 배까지 쓴다)

        /// <summary>구름을 그리는가.</summary>
        public bool IsEnabled { get; set; } = true;

        /// <summary>지금 하늘에 구름이 보이는가. 켜져 있어도 카메라가 구름층 위에 있으면 아니다.</summary>
        public bool IsVisible => _isReady;

        /// <summary>구름이 지금까지 바람에 흘러간 거리 (무늬 한 변의 비율, 0 이상 1 미만). 구름의 그림자가 함께 흐른다.</summary>
        public Vertex2f WindShift
        {
            get
            {
                double moved = (double)_cloudSpeed * _elapsedTime * _cloudScale;
                double x = _windDir.x * moved, y = _windDir.y * moved;
                return new Vertex2f((float)(x - Math.Floor(x)), (float)(y - Math.Floor(y)));
            }
        }

        /// <summary>구름의 양 (0 = 맑음, 1 = 흐림).</summary>
        public float CloudCoverage
        {
            get => _cloudCoverage;
            set { if (_cloudCoverage != value) { _cloudCoverage = value; _paramDirty = true; } }
        }

        /// <summary>구름이 흐르는 속도 (m/s).</summary>
        public float CloudSpeed
        {
            get => _cloudSpeed;
            set { if (_cloudSpeed != value) { _cloudSpeed = value; _paramDirty = true; } }
        }

        /// <summary>노이즈 스케일. 작을수록 구름 덩어리가 크다.</summary>
        public float CloudScale
        {
            get => _cloudScale;
            set { if (_cloudScale != value) { _cloudScale = value; _paramDirty = true; } }
        }

        /// <summary>앞쪽 산란의 비대칭 계수. 클수록 태양 둘레의 구름이 밝다.</summary>
        public float Eccentricity
        {
            get => _eccentricity;
            set { if (_eccentricity != value) { _eccentricity = value; _paramDirty = true; } }
        }

        /// <summary>최소 샘플 수 (머리 위).</summary>
        public int SampleCountMin
        {
            get => _sampleCountMin;
            set { if (_sampleCountMin != value) { _sampleCountMin = value; _paramDirty = true; } }
        }

        /// <summary>최대 샘플 수. 지평선 쪽은 이 값의 두 배까지 쓴다.</summary>
        public int SampleCountMax
        {
            get => _sampleCountMax;
            set { if (_sampleCountMax != value) { _sampleCountMax = value; _paramDirty = true; } }
        }

        public CloudMapRenderer(string projectPath, CloudNoiseGenerator noise)
        {
            _shader = new CloudMapShader(projectPath);
            _noise = noise;

            for (int i = 0; i < MAP_COUNT; i++)
                _maps[i] = CreateMapTexture();
        }

        /// <summary>
        /// 이번 프레임 몫의 타일을 굽는다. 디퍼드를 그리기 전에 부른다.
        /// </summary>
        /// <param name="deltaTime">지난 프레임 시간 (ms)</param>
        /// <param name="camera">카메라</param>
        /// <param name="sunDir">표면에서 태양으로 가는 방향 (정규화)</param>
        /// <param name="sunRadiance">햇빛 (색 x 크기)</param>
        /// <param name="skyAmbient">하늘빛 (색 x 크기)</param>
        public void Update(int deltaTime, Camera camera, Vertex3f sunDir, Vertex3f sunRadiance, Vertex3f skyAmbient)
        {
            _elapsedTime += deltaTime * 0.001f;
            _cameraPos = camera.Position;

            // 그리지 않은 동안의 지도는 낡았으므로 다시 켤 때 새로 굽는다
            if (!IsEnabled || _cameraPos.z >= CLOUD_BOTTOM)
            {
                _isReady = false;
                return;
            }

            Capture now = new Capture
            {
                CameraPos = _cameraPos,
                SunDir = sunDir,
                SunRadiance = sunRadiance,
                SkyAmbient = skyAmbient,
                Time = _elapsedTime,
            };

            _shader.Bind();
            _shader.BindCloudUBO();
            _shader.LoadNoise(_noise.LowFreqTextureId, _noise.HighFreqTextureId);

            if (!_isReady || _paramDirty || IsOutdated(now))
                BakeWhole(now);
            else
                BakeTile(now);

            _shader.UnbindTextures();
            _shader.Unbind();
        }

        /// <summary>
        /// 지도를 디퍼드 셰이더에 넘긴다. 셰이더가 `Bind` 된 상태에서 부른다. 구름이 꺼져 있으면 끈다.
        /// </summary>
        public void Bind(DeferredShadingShader shader)
        {
            if (!_isReady)
            {
                shader.DisableCloudMap();
                return;
            }

            CloudView view = GetView();
            shader.LoadCloudMap(view.PreviousMap, view.CurrentMap, view.Blend, view.PreviousOffset, view.CurrentOffset, view.Height);
        }

        /// <summary>이번 프레임의 구름. 디퍼드 밖에서 구름을 읽는 셰이더에 넘긴다. 구름이 없으면 `Height` 가 0 이다.</summary>
        public CloudView GetView()
        {
            if (!_isReady) return new CloudView();

            return new CloudView
            {
                PreviousMap = _maps[_prev],
                CurrentMap = _maps[_cur],
                Blend = (float)_tile / TILE_COUNT,
                PreviousOffset = GetOffset(_captures[_prev]),
                CurrentOffset = GetOffset(_captures[_cur]),
                Height = CLOUD_REF_ALTITUDE - _cameraPos.z,
            };
        }

        /// <summary>구름의 값(CloudBlock)을 묶고 저주파 노이즈 텍스처를 준다. 구름의 그림자를 구울 때 쓴다.</summary>
        internal uint BindShape()
        {
            _shader.BindCloudUBO();
            return _noise.LowFreqTextureId;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _isReady = false;

            _shader.Dispose();
            Gl.DeleteTextures(_maps);
        }

        /// <summary>한 장을 이번 프레임에 모두 굽고 바로 보여 준다 (처음, 순간이동, 태양이나 설정이 크게 바뀔 때).</summary>
        private void BakeWhole(Capture now)
        {
            BeginMap(now);
            LoadCapture(now);
            _shader.DispatchArea(_maps[_next], 0, 0, MAP_SIZE);
            FinishMap();
            _prev = _cur;       // 앞 장은 낡았으므로 섞지 않는다

            _isReady = true;
            BeginMap(now);
        }

        /// <summary>굽는 중인 장의 타일 하나를 굽는다. 마지막 타일이면 다음 장을 시작한다.</summary>
        private void BakeTile(Capture now)
        {
            LoadCapture(_captures[_next]);
            _shader.DispatchArea(_maps[_next],
                _tile % TILES_PER_SIDE * TILE_SIZE, _tile / TILES_PER_SIDE * TILE_SIZE, TILE_SIZE);

            _tile++;
            if (_tile < TILE_COUNT) return;

            FinishMap();
            BeginMap(now);
        }

        /// <summary>새 장을 굽기 시작한다. 카메라, 시간, 빛을 붙잡아 두고 구름 파라미터를 올린다.</summary>
        private void BeginMap(Capture now)
        {
            _next = GetFreeMap();
            _captures[_next] = now;
            _tile = 0;
            _paramDirty = false;

            _shader.UploadCloudParam(new CloudMapShader.CloudParamData
            {
                EarthCenter = new Vertex4f(now.CameraPos.x, now.CameraPos.y, -EARTH_RADIUS, 0f),
                WindDir = new Vertex4f(_windDir.x, _windDir.y, _windDir.z, 0f),
                AtmosphereInnerRadius = EARTH_RADIUS + CLOUD_BOTTOM,
                AtmosphereOuterRadius = EARTH_RADIUS + CLOUD_TOP,
                CloudScale = _cloudScale,
                GlobalCoverage = _cloudCoverage * 1.1f,
                CloudSpeed = _cloudSpeed,
                Eccentricity = _eccentricity,
                PixelAngle = (float)Math.Sqrt(2.0 * Math.PI) / MAP_SIZE,   // 반구의 입체각 / 텍셀 수의 제곱근
                SampleCountMin = _sampleCountMin,
                SampleCountMax = _sampleCountMax,
            });
        }

        /// <summary>다 구운 장을 나타나는 장으로 올린다.</summary>
        private void FinishMap()
        {
            Gl.MemoryBarrier(MemoryBarrierMask.TextureFetchBarrierBit | MemoryBarrierMask.ShaderImageAccessBarrierBit);
            _prev = _cur;
            _cur = _next;
        }

        private void LoadCapture(Capture c)
            => _shader.LoadCapture(c.CameraPos, c.Time, c.SunDir, c.SunRadiance, c.SkyAmbient);

        /// <summary>보여 주는 데 쓰지 않는 장의 번호.</summary>
        private int GetFreeMap()
        {
            for (int i = 0; i < MAP_COUNT; i++)
                if (i != _prev && i != _cur) return i;
            return 0;
        }

        /// <summary>나타나는 장이 지금과 너무 달라 서서히 넘어갈 수 없는가 (순간이동, 태양을 크게 옮김).</summary>
        private bool IsOutdated(Capture now)
        {
            Capture shown = _captures[_cur];
            float dx = now.CameraPos.x - shown.CameraPos.x;
            float dy = now.CameraPos.y - shown.CameraPos.y;
            if (dx * dx + dy * dy > REBAKE_DISTANCE * REBAKE_DISTANCE) return true;

            float cos = now.SunDir.x * shown.SunDir.x + now.SunDir.y * shown.SunDir.y + now.SunDir.z * shown.SunDir.z;
            return cos < REBAKE_SUN_COS;
        }

        /// <summary>
        /// 지도를 구운 뒤 카메라와 구름이 움직인 거리.
        /// 지금 보이는 구름의 위치에 더하면 구울 때의 카메라에서 본 위치가 된다.
        /// </summary>
        private Vertex3f GetOffset(Capture c)
        {
            float wind = _cloudSpeed * (_elapsedTime - c.Time);
            return new Vertex3f(
                _cameraPos.x - c.CameraPos.x + _windDir.x * wind,
                _cameraPos.y - c.CameraPos.y + _windDir.y * wind,
                _cameraPos.z - c.CameraPos.z + _windDir.z * wind);
        }

        private static uint CreateMapTexture()
        {
            uint tex = Gl.GenTexture();
            Gl.BindTexture(TextureTarget.Texture2d, tex);
            Gl.TexImage2D(TextureTarget.Texture2d, 0, InternalFormat.Rgba16f, MAP_SIZE, MAP_SIZE, 0,
                PixelFormat.Rgba, PixelType.Float, IntPtr.Zero);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
            Gl.TexParameter(TextureTarget.Texture2d, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
            Gl.BindTexture(TextureTarget.Texture2d, 0);
            return tex;
        }
    }
}