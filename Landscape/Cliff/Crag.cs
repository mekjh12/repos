using System;
using System.Globalization;
using Structures;

namespace Landscape
{
    /// <summary>손으로 세우는 절벽의 종류. 파일에 이름으로 적으므로 이름을 바꾸지 않는다</summary>
    public enum CragKind : byte
    {
        Wall = 1,       // 바위벽. 길게 늘어서고 양 끝이 낮다
        Peak = 2,       // 봉우리. 가운데가 가장 높고 층층이 낮아진다
        Pillars = 3,    // 돌기둥. 낮은 바위 위에 촛대바위가 모여 선다
    }

    /// <summary>
    /// # 손으로 세운 절벽 (Crag)
    /// 땅 위에 솟은 바위 하나의 자리와 크기. 겉모습은 여기에 없다. `CliffShape` 가 이 자리의 땅을 솟은 것으로 보고 절벽을 만든다
    ///
    /// | 종류 | 크기 (100%, m) |
    /// |---|---|
    /// | 바위벽 | 30 × 10, 높이 13 |
    /// | 봉우리 | 20 × 17, 높이 19 |
    /// | 돌기둥 | 15 × 13, 높이 17 |
    ///
    /// - 높이는 세울 때 가운데의 땅에서 잰다 -> 비탈에 세우면 오르막 쪽은 산에 이어지고 내리막 쪽은 더 높아 보인다
    /// > 한 번 만들면 바뀌지 않는다. 여러 스레드에서 읽어도 된다
    /// </summary>
    public sealed class Crag
    {
        public const int SCALE_MIN = 50;            // 가장 작은 크기 (%)
        public const int SCALE_MAX = 200;           // 가장 큰 크기 (%)

        private const float WOBBLE = 0.13f;         // 둘레가 들고 나는 정도 (반지름 대비)

        private readonly float _cos;                // 방향의 코사인
        private readonly float _sin;                // 방향의 사인
        private readonly float _corner;             // 둘레의 모난 정도. 2 = 타원, 클수록 네모
        private readonly float _halfX;              // 긴 쪽의 절반 (m)
        private readonly float _halfY;              // 짧은 쪽의 절반 (m)

        /// <summary>종류</summary>
        public CragKind Kind { get; }

        /// <summary>가운데의 월드 X</summary>
        public float X { get; }

        /// <summary>가운데의 월드 Y</summary>
        public float Y { get; }

        /// <summary>세울 때 가운데의 땅 높이 (m)</summary>
        public float Base { get; }

        /// <summary>긴 쪽의 방향 (도, 위에서 볼 때 반시계 방향)</summary>
        public int YawDegree { get; }

        /// <summary>크기 (%)</summary>
        public int ScalePercent { get; }

        /// <summary>긴 쪽의 길이 (m)</summary>
        public float Width => _halfX * 2.0f;

        /// <summary>짧은 쪽의 길이 (m)</summary>
        public float Depth => _halfY * 2.0f;

        /// <summary>가운데의 땅에서 잰 높이 (m)</summary>
        public float Height { get; }

        /// <summary>가운데에서 가장 먼 곳까지의 거리 (m)</summary>
        public float Radius { get; }

        /// <summary>화면에 보일 이름</summary>
        public string Name => GetName(Kind);

        /// <summary>
        /// 생성자. 파일에 적는 값으로 맞추므로 저장하고 다시 읽어도 모양이 같다
        /// </summary>
        /// <param name="kind">종류</param>
        /// <param name="x">가운데의 월드 X</param>
        /// <param name="y">가운데의 월드 Y</param>
        /// <param name="ground">가운데의 땅 높이 (m)</param>
        /// <param name="yawDegree">긴 쪽의 방향 (도)</param>
        /// <param name="scalePercent">크기 (%)</param>
        public Crag(CragKind kind, float x, float y, float ground, int yawDegree, int scalePercent)
        {
            Kind = kind;
            X = (float)Math.Round(x, 1);
            Y = (float)Math.Round(y, 1);
            Base = (float)Math.Round(ground, 1);
            YawDegree = (yawDegree % 360 + 360) % 360;
            ScalePercent = Math.Max(SCALE_MIN, Math.Min(SCALE_MAX, scalePercent));

            float scale = ScalePercent * 0.01f;
            _halfX = (kind == CragKind.Wall ? 15.0f : kind == CragKind.Peak ? 10.0f : 7.5f) * scale;
            _halfY = (kind == CragKind.Wall ? 5.0f : kind == CragKind.Peak ? 8.5f : 6.5f) * scale;
            Height = (kind == CragKind.Wall ? 13.0f : kind == CragKind.Peak ? 19.0f : 17.0f) * scale;
            _corner = kind == CragKind.Wall ? 3.5f : 2.3f;
            Radius = (float)Math.Sqrt(_halfX * _halfX + _halfY * _halfY);
            _cos = (float)Math.Cos(YawDegree * Math.PI / 180.0);
            _sin = (float)Math.Sin(YawDegree * Math.PI / 180.0);
        }

        /// <summary>종류의 이름</summary>
        public static string GetName(CragKind kind) => kind == CragKind.Wall ? "바위벽" : kind == CragKind.Peak ? "봉우리" : "돌기둥";

        /// <summary>둘레의 점. 미리보기에 쓴다</summary>
        /// <param name="turn">둘레를 도는 정도 (0 ~ 1)</param>
        public void GetOutline(float turn, out float worldX, out float worldY)
        {
            double angle = turn * Math.PI * 2.0;
            float u = (float)Math.Cos(angle), v = (float)Math.Sin(angle), size = GetRing(u, v);
            u *= _halfX / size;
            v *= _halfY / size;
            worldX = X + u * _cos - v * _sin;
            worldY = Y + u * _sin + v * _cos;
        }

        /// <summary>둘레에서 안쪽으로 들어온 거리 (m, 밖은 음수). 어림이다. 둘레가 들고 나는 것은 넣지 않는다</summary>
        public float GetInside(float worldX, float worldY)
        {
            ToLocal(worldX, worldY, out float u, out float v);
            return (1.0f - GetRing(u, v)) * Math.Min(_halfX, _halfY);
        }

        /// <summary>파일에 적을 한 줄</summary>
        internal string ToLine() => string.Format(CultureInfo.InvariantCulture, "{0} {1:F1} {2:F1} {3:F1} {4} {5}", Kind, X, Y, Base, YawDegree, ScalePercent);

        /// <summary>그 자리에서 바위의 윗면이 솟은 높이를 구한다. 바위 밖이면 false.</summary>
        /// <param name="inside">둘레에서 안쪽으로 들어온 거리 (m)</param>
        /// <param name="top">윗면의 높이 (월드)</param>
        internal bool TryGetTop(float worldX, float worldY, out float inside, out float top)
        {
            top = inside = 0.0f;
            ToLocal(worldX, worldY, out float u, out float v);
            float ring = GetRing(u, v);
            if (ring > 1.0f + WOBBLE) return false;

            ring += WOBBLE * CliffShape.Noise(worldX * 0.11f, worldY * 0.11f, 0.5f, 51);
            if (ring >= 1.0f) return false;

            inside = (1.0f - ring) * Math.Min(_halfX, _halfY);
            float rough = CliffShape.Noise(worldX * 0.16f, worldY * 0.16f, 3.5f, 52), rise;
            if (Kind == CragKind.Wall)
            {
                float end = Math.Max(0.0f, Math.Abs(u) - 0.4f) / 0.6f;
                rise = 0.92f - 0.45f * end * end + 0.10f * rough;
            }
            else if (Kind == CragKind.Peak) rise = 1.0f - 0.62f * Math.Max(0.0f, ring) + 0.07f * rough;
            else rise = 0.34f - 0.12f * Math.Max(0.0f, ring) + 0.05f * rough;
            top = Base + Height * rise;
            return true;
        }

        /// <summary>한 줄을 읽는다. 잘못된 줄이면 null.</summary>
        internal static Crag Parse(string line)
        {
            string[] words = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            CultureInfo culture = CultureInfo.InvariantCulture;
            if (words.Length != 6 || !Enum.TryParse(words[0], out CragKind kind) || !Enum.IsDefined(typeof(CragKind), kind)
                || !float.TryParse(words[1], NumberStyles.Float, culture, out float x) || !float.TryParse(words[2], NumberStyles.Float, culture, out float y)
                || !float.TryParse(words[3], NumberStyles.Float, culture, out float ground)
                || !int.TryParse(words[4], out int yaw) || !int.TryParse(words[5], out int scale)) return null;
            return new Crag(kind, x, y, ground, yaw, scale);
        }

        /// <summary>가운데를 0, 둘레를 1 로 센 자리</summary>
        private void ToLocal(float worldX, float worldY, out float u, out float v)
        {
            float dx = worldX - X, dy = worldY - Y;
            u = (dx * _cos + dy * _sin) / _halfX;
            v = (-dx * _sin + dy * _cos) / _halfY;
        }

        /// <summary>가운데 0, 둘레 1 인 고리의 값</summary>
        private float GetRing(float u, float v) => (float)Math.Pow(Math.Pow(Math.Abs(u), _corner) + Math.Pow(Math.Abs(v), _corner), 1.0 / _corner);
    }
}
