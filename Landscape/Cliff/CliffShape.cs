using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Structures;

namespace Landscape
{
    /// <summary>
    /// # 절벽의 모양 (CliffShape)
    /// 땅의 높이에서 절벽을 찾아, 갈라진 돌기둥과 층이 진 바위가 튀어나온 모습을 식으로 만든다. 어느 점이 바위 속인지 답한다 (`GetDepth`)
    ///
    /// ## 모양을 만드는 법
    /// 1. **찾기**: 가파르고 높이 차가 큰 곳에만 만든다. 나머지는 땅속에 묻힌다 (`_steep`). 가파른지는 둘레의 평균으로 본다 -> 거친 비탈의 턱 하나에 기둥이 서지 않는다
    ///    - 손으로 세운 절벽(`Crag`)은 그 자리의 땅이 솟은 것으로 보고 같은 식으로 만든다 (`_solid`). 땅은 그대로 있고 메시만 솟는다
    /// 2. **덩이와 기둥**: 땅을 위에서 보아 큰 칸(덩이)과 작은 칸(기둥)으로 나눈다. 칸의 경계는 세로 틈이 된다
    /// 3. **들고 남**: 칸마다 절벽의 면을 앞으로 옮긴다. 덩이는 크게, 기둥은 작게 들고 난다
    /// 4. **가로 틈**: 기둥을 높이로 다시 나눈다. 토막마다 조금씩 어긋나 쌓아 올린 돌처럼 보인다
    /// 5. **머리**: 덩이마다 윗면을 자르고 기둥마다 조금씩 더 자른다. 낮은 덩이는 벽 앞의 턱이 되고, 높은 덩이는 꼭대기까지 간다
    /// 6. **촛대바위**: 벽 앞이나 벽 위의 기둥을 땅보다 높이 세운다. 위로 갈수록 가늘고 토막마다 굵기가 다르다. 몰려나는 곳에서는 여럿이 붙어 뾰족한 봉우리가 된다
    /// 7. 길과 집, 논밭 둘레로는 기둥이 나오지 않는다 (`keep`)
    /// 8. 기둥 사이로 원래의 땅이 보이지 않게 얇은 벽(`Back`)을 받친다. 끝으로 비바람에 파인 굴곡을 더한다
    ///
    /// ---
    /// > 난수는 월드 자리에서 나온다. 어느 존에서 구해도 같은 모양이라 존 경계에서 이어지고, 저장하지 않아도 된다
    /// > 만든 뒤에는 바꾸지 않으므로 여러 스레드에서 함께 읽어도 된다
    /// > 배열 하나가 0.4 MB 이고 존마다 스무 장쯤 쓴다. 그때마다 새로 받으면 메모리를 치우느라 화면이 멈칫하므로 돌려 쓴다 (`Rent`, `Release`)
    /// </summary>
    internal sealed class CliffShape
    {
        public const int MARGIN = 34;               // 존 밖으로 더 읽는 땅 (m). 옆 존의 기둥이 넘어오는 거리보다 커야 한다
        public const float OUTSIDE = -4.0f;         // 바위가 없는 곳의 값. 표면에서 이보다 멀면 모두 이 값이다

        private const float COLUMN = 6.6f;          // 기둥의 평균 너비 (m)
        private const float MASS = 18.0f;           // 덩이의 평균 너비 (m)
        private const float SLOPE_RANGE = 0.65f;    // 절벽으로 보기 시작하는 기울기에서 온전한 절벽까지의 차이 (1 m 에 오르는 높이)
        private const float RELIEF_REACH = 7.5f;    // 절벽으로 보기 시작하는 높이 차 = 기울기 x 이 거리 (둘레 5 m 안에서 잰다, m)
        private const float RELIEF_RANGE = 5.0f;    // 절벽으로 보기 시작하는 높이 차에서 온전한 절벽까지의 차이 (m)
        private const float CRAG_RISE = 1.6f;       // 손으로 세운 절벽의 가장자리에서 이 폭 안에 든 기둥은 덜 솟는다 (m)
        private const float CRAG_LOWEST = 1.5f;     // 손으로 세운 절벽에서 이보다 낮은 기둥은 만들지 않는다 (m). 땅에 얇은 판이 깔리지 않게 한다
        private const float CRAG_STEP = 0.20f;      // 손으로 세운 절벽에서 기둥마다 높이가 다른 정도 (절벽의 높이 대비)
        private const int CORE_INSET = 2;           // 솟은 바위의 속심이 겉면보다 작은 폭 (m)
        private const float CORE_DROP = 0.8f;       // 솟은 바위의 속심이 윗면보다 낮은 정도 (m)
        private const float CRAG_REACH = 8.0f;      // 손으로 세운 절벽 둘레의 이 거리 안에 있는 기둥은 조금만 나온다 (m)
        private const float MAX_PUSH = 10.0f;       // 기둥이 앞으로 나오는 가장 먼 거리 (m)
        private const float BACK_PUSH = 0.7f;       // 받치는 벽이 앞으로 나오는 거리 (m)
        private const float ROUND = 0.45f;          // 모서리를 둥글리는 폭 (m)
        private const float SPIRE_CHANCE = 0.55f;   // 촛대바위가 몰려나는 곳에서 기둥이 촛대바위가 될 확률
        private const float SPIRE_PATCH = 70.0f;    // 촛대바위가 몰려나는 얼룩의 크기 (m)
        private const int SEED = 9176;              // 난수의 씨앗
        private const int AROUND = (int)MAX_PUSH + 4;       // 자리가 든 기둥의 씨앗은 이 거리 안에 있다 (m)
        private const int MAX_FREE = 48;            // 돌려 쓰려고 남겨 두는 배열의 최대 수

        /// <summary>기둥 하나의 값. 자리(x, y)만으로 정해진다</summary>
        internal struct Column
        {
            public bool IsActive;       // 절벽 둘레인가. 아니면 아무것도 없다
            public float X;             // 살피는 자리 (월드)
            public float Y;             // 살피는 자리 (월드)
            public float Wall;          // 이 자리에 받치는 벽이 드러나는 정도 (0 ~ 1)
            public float Ground;        // 이 자리의 땅
            public float Back;          // 받치는 벽의 땅 높이
            public float BackSlope;     // 받치는 벽의 기울기
            public int IdX;             // 기둥의 칸 번호
            public int IdY;             // 기둥의 칸 번호
            public float Act;           // 기둥이 드러나는 정도 (0 ~ 1)
            public float Edge;          // 기둥의 옆면까지 (m, 안쪽이 +)
            public float Seam;          // 옆 기둥과의 세로 틈의 깊이 (m)
            public float UpX;           // 오르막 쪽
            public float UpY;           // 오르막 쪽
            public float Push;          // 앞으로 나온 거리 (m)
            public float Cap;           // 머리의 높이
            public float JointStep;     // 가로 틈의 간격 (m)
            public float JointShift;    // 가로 틈의 시작 높이
            public float Spire;         // 촛대바위가 위로 갈수록 가늘어지는 정도 (1 m 에 줄어드는 폭, m). 0 이면 촛대바위가 아니다
            public float SpireBase;     // 촛대바위의 뿌리 높이
            public float SpireTop;      // 촛대바위의 꼭대기
            public float SpireLean;     // 꼭대기를 비스듬히 자를 때의 기준 자리
            public float Keep;          // 기둥이 나와도 되는 정도 (0 ~ 1)
            public float Tone;          // 기둥마다 다른 밝기 (배)
        }

        /// <summary>땅을 나눈 여러 모의 칸 하나</summary>
        private struct Cell
        {
            public int X;               // 칸 번호
            public int Y;               // 칸 번호
            public float SeedX;         // 씨앗의 자리 (월드)
            public float SeedY;         // 씨앗의 자리 (월드)
            public float Distance;      // 씨앗까지의 거리의 제곱
            public float Edge;          // 옆 칸과의 경계까지의 거리 (m)
            public float Core;          // 씨앗에서 경계까지의 거리 (m). 칸의 굵기이다
        }

        private static readonly ConcurrentBag<float[]> s_free = new ConcurrentBag<float[]>();      // 다시 쓸 배열

        private readonly int _originX;          // 자료의 첫 자리 (월드, m)
        private readonly int _originY;          // 자료의 첫 자리 (월드, m)
        private readonly int _side;             // 자료 한 변의 수 (1 m 간격)
        private readonly float _strength;       // 앞으로 나오는 정도 (배)
        private readonly IReadOnlyList<Crag> _crags;    // 손으로 세운 절벽. 없으면 null
        private readonly float[] _heights;      // 땅의 높이
        private readonly float[] _solid;        // 손으로 세운 절벽만큼 솟은 땅. 하나도 없으면 `_heights` 와 같은 배열이다
        private readonly float[] _backing;      // 받치는 벽이 되는 땅. 솟은 바위의 속심이라 `_solid` 보다 안쪽으로 작다. 세운 것이 없으면 `_heights` 와 같은 배열이다
        private readonly float[] _slopes;       // 솟은 땅의 기울기
        private readonly float[] _steep;        // 가파른 정도 (0 ~ 1)
        private readonly float[] _wall;         // 받치는 벽이 드러나는 정도 (0 ~ 1). 절벽의 발치까지 닿게 조금 넓다
        private readonly float[] _smooth;       // 넓게 고른 높이. 오르막 쪽을 구한다
        private readonly float[] _keep;         // 기둥이 나와도 되는 정도 (0 ~ 1)
        private readonly float[] _low;          // 둘레에서 가장 낮은 땅
        private readonly float[] _high;         // 둘레에서 가장 높은 땅
        private readonly float[] _around;       // 둘레 `AROUND` 안에서 가장 가파른 정도. 0 이면 어떤 기둥도 없다

        /// <summary>절벽이 하나라도 있는가</summary>
        public bool HasCliff { get; }

        /// <summary>
        /// 생성자. 땅을 살펴 절벽을 찾는다. 어느 스레드에서나 부른다.
        /// </summary>
        /// <param name="heights">1 m 간격의 땅 높이 (side × side). `Rent` 로 받아 채운다. 넘긴 뒤에는 고치지 않는다</param>
        /// <param name="originX">첫 값의 월드 X (m)</param>
        /// <param name="originY">첫 값의 월드 Y (m)</param>
        /// <param name="side">한 변의 수</param>
        /// <param name="strength">앞으로 나오는 정도 (배). 테마가 정한다</param>
        /// <param name="steepness">절벽으로 보기 시작하는 기울기 (1 m 에 오르는 높이). 테마가 정한다</param>
        /// <param name="crags">자료에 닿는 손으로 세운 절벽. 없으면 null</param>
        /// <param name="keep">월드 (x, y) 에 기둥이 나와도 되는 정도 (0 = 비워 둘 곳, 1 = 된다). 절벽 둘레만 묻는다. 없으면 어디나 된다</param>
        public CliffShape(float[] heights, int originX, int originY, int side, float strength, float steepness, IReadOnlyList<Crag> crags, Func<float, float, float> keep = null)
        {
            _heights = heights ?? throw new ArgumentNullException(nameof(heights));
            _originX = originX;
            _originY = originY;
            _side = side;
            _strength = strength;

            _solid = _backing = heights;
            float[] natural = GetSlopes(heights, out float steepest), raised = null;
            _slopes = natural;
            if (strength <= 0.0f) return;
            if (crags != null && crags.Count > 0)
            {
                _crags = crags;
                _solid = Raise(keep, out raised);
                _slopes = GetSlopes(_solid, out _);

                // 속심이 겉으로 드러나면 기둥과 틈이 덮여 밋밋한 덩어리가 된다. 안으로 물린다
                _backing = Spread(_solid, CORE_INSET, false);
                for (int i = 0; i < _backing.Length; i++) _backing[i] = raised[i] > 0.0f ? Math.Max(heights[i], _backing[i] - CORE_DROP) : heights[i];
            }
            else if (steepest < steepness) return;

            // 절벽은 원래의 땅에서 찾는다. 손으로 세운 것의 옆면까지 보면 그 바깥의 평지에도 기둥이 선다
            float[] even = Blur(natural, 2), slope = Spread(even, 4, true);
            Return(even);
            float[] top = Spread(heights, 5, true), bottom = Spread(heights, 5, false);
            float[] steep = Rent(side * side);
            for (int i = 0; i < steep.Length; i++)
            {
                steep[i] = Ramp(steepness, steepness + SLOPE_RANGE, slope[i]) * Ramp(steepness * RELIEF_REACH, steepness * RELIEF_REACH + RELIEF_RANGE, top[i] - bottom[i]);
                if (raised != null) steep[i] = Math.Max(steep[i], Ramp(-1.0f, 0.5f, raised[i]));
                HasCliff |= steep[i] > 0.05f;
            }
            Return(slope);
            Return(top);
            Return(bottom);
            if (!HasCliff)
            {
                Return(steep);
                if (raised != null) Return(raised);
                if (_slopes != natural) Return(natural);
                return;
            }

            _steep = Blur(steep, 2);
            float[] steepNear = Spread(_steep, 5, true), slopeNear = Spread(natural, 2, true);
            if (_slopes != natural) Return(natural);
            for (int i = 0; i < steep.Length; i++)
            {
                steep[i] = Ramp(0.02f, 0.12f, steepNear[i]) * Ramp(0.55f, 0.95f, slopeNear[i]);
                if (raised != null && raised[i] > 0.0f) steep[i] = _backing[i] > heights[i] + 1.0f ? 1.0f : 0.0f;       // 솟은 바위의 속심. 땅에 붙은 곳까지 덮으면 얇은 판이 깔린다
            }
            if (raised != null) Return(raised);
            _wall = Blur(steep, 1);
            Return(steepNear);
            Return(slopeNear);

            _around = Spread(_steep, AROUND, true);
            for (int i = 0; i < steep.Length; i++) steep[i] = keep == null || _around[i] < 0.01f ? 1.0f : keep(originX + i % side, originY + i / side);
            _keep = Blur(steep, 1);
            Return(steep);
            float[] coarse = Blur(_solid, 4);
            _smooth = Blur(coarse, 4);
            Return(coarse);
            _low = Spread(_solid, 9, false);
            _high = Spread(_solid, 9, true);
        }

        /// <summary>배열을 돌려준다. 그 뒤에는 이 절벽을 쓰지 않는다.</summary>
        public void Release()
        {
            foreach (float[] data in new[] { _heights, _slopes, _steep, _wall, _smooth, _keep, _low, _high, _around })
                if (data != null) Return(data);
            if (_solid == _heights) return;
            Return(_solid);
            Return(_backing);
        }

        /// <summary>그 자리의 땅 높이</summary>
        public float GetGround(float worldX, float worldY) => Sample(_heights, worldX, worldY);

        /// <summary>존의 자리 (x, y) 둘레에 절벽이 있는가. 높이를 살필 곳을 줄이는 데 쓴다</summary>
        public bool IsNearCliff(float worldX, float worldY) => HasCliff && (Sample(_steep, worldX, worldY) > 0.02f || Sample(_wall, worldX, worldY) > 0.02f);

        /// <summary>
        /// 그 점이 바위 속으로 들어간 깊이 (m). 0 이면 겉면, 음수이면 밖이다. 겉면 가까이에서만 거리와 비슷하다.
        /// </summary>
        public float GetDepth(float worldX, float worldY, float worldZ)
        {
            Column column = FindColumn(worldX, worldY);
            return GetDepth(ref column, worldZ);
        }

        /// <summary>그 자리에서 바위가 있을 수 있는 높이의 범위. 없으면 false.</summary>
        public bool TryGetRange(ref Column column, out float bottom, out float top)
        {
            bottom = top = 0.0f;
            if (!column.IsActive) return false;

            float reach = MAX_PUSH * _strength + 1.0f;
            bottom = column.Ground - 2.5f;
            top = Math.Max(column.Ground, Sample(_solid, column.X + column.UpX * reach, column.Y + column.UpY * reach)) + 2.0f;
            top = Math.Max(top, Sample(_high, column.X, column.Y) + 1.0f);
            if (column.Spire > 0.0f) top = Math.Max(top, column.SpireTop + 1.5f);
            return true;
        }

        /// <summary>자리 (x, y) 의 기둥을 찾는다.</summary>
        public Column FindColumn(float x, float y)
        {
            Column c = new Column { X = x, Y = y };
            if (!HasCliff) return c;

            c.Wall = Sample(_wall, x, y);
            if (c.Wall < 0.02f && Sample(_around, x, y) < 0.02f) return c;      // 절벽에서 먼 자리. 거의 모든 자리가 여기서 끝난다
            c.Ground = Sample(_heights, x, y);

            // 칸의 경계가 곧지 않게 자리를 흔든다
            float wx = x + Noise(x * 0.21f, y * 0.21f, 0.5f, 31) * 0.9f, wy = y + Noise(x * 0.21f, y * 0.21f, 7.5f, 32) * 0.9f;
            Cell column = FindCell(wx, wy, COLUMN, 0);
            c.IdX = column.X;
            c.IdY = column.Y;
            c.Act = Sample(_steep, column.SeedX, column.SeedY);
            if (c.Act < 0.02f && c.Wall < 0.02f) return c;

            // 기둥은 제 씨앗이 든 덩이를 따른다. 그래서 덩이의 경계도 기둥의 모서리를 따라 꺾인다
            Cell mass = FindCell(column.SeedX, column.SeedY, MASS, 20);
            Cell here = FindCell(wx, wy, MASS, 20);
            float own = Hash(c.IdX, c.IdY, 4), heavy = Hash(mass.X, mass.Y, 24), tall = Hash(mass.X, mass.Y, 25);
            float cleft = 1.0f - here.Edge;         // 덩이 사이의 넓은 틈
            c.IsActive = true;
            c.Keep = Sample(_keep, x, y);
            c.Tone = 0.80f + 0.22f * Hash(c.IdX, c.IdY, 12) + 0.18f * Hash(mass.X, mass.Y, 26);
            c.Edge = column.Edge + 0.15f - 1.6f * Math.Max(0.0f, cleft);
            c.Seam = 0.35f + 0.55f * Hash(c.IdX, c.IdY, 3);

            float seedX = column.SeedX, seedY = column.SeedY;
            float dx = Sample(_smooth, seedX + 2.0f, seedY) - Sample(_smooth, seedX - 2.0f, seedY), dy = Sample(_smooth, seedX, seedY + 2.0f) - Sample(_smooth, seedX, seedY - 2.0f);
            float length = (float)Math.Sqrt(dx * dx + dy * dy);
            c.UpX = length > 1.0e-4f ? dx / length : 1.0f;
            c.UpY = length > 1.0e-4f ? dy / length : 0.0f;

            float low = Sample(_low, seedX, seedY), high = Sample(_high, seedX, seedY), ground = Sample(_solid, seedX, seedY);
            float push = 1.1f + 7.0f * heavy * heavy + 2.2f * own * own;
            Crag crag = FindCrag(seedX, seedY, out float inside);
            if (crag != null) push = 0.5f + 1.3f * own;     // 놓은 자리에서 크게 벗어나지 않게 한다
            c.Push = Math.Min(MAX_PUSH, push) * _strength * c.Act;

            // 머리: 앞으로 많이 나온 덩이일수록 낮은 것이 많다
            float massLow = Sample(_low, mass.SeedX, mass.SeedY), massHigh = Sample(_high, mass.SeedX, mass.SeedY);
            float level = tall > 0.58f ? 1.1f : 0.28f + 1.05f * tall;
            float face = Sample(_solid, seedX + c.UpX * c.Push, seedY + c.UpY * c.Push);
            c.Cap = Math.Min(massLow + (massHigh - massLow) * level, face + 7.0f) + 1.0f - Math.Min(6.0f, (high - low) * 0.22f) * Hash(c.IdX, c.IdY, 5);
            if (crag != null && inside > 0.0f)
            {
                c.Cap = ground + 0.3f;                          // 옆의 높은 기둥을 따라 솟지 않게 제 높이에서 자른다
                c.Edge += 1.2f * Math.Max(0.0f, cleft);         // 작은 바위가 덩이 사이의 넓은 틈으로 쪼개지지 않게 한다
            }
            c.JointStep = 2.6f + 4.2f * Hash(c.IdX, c.IdY, 6);
            c.JointShift = Hash(c.IdX, c.IdY, 7) * c.JointStep;

            // 촛대바위: 벽 앞에 선 것은 벽의 꼭대기 언저리까지, 벽 위에 선 것은 그보다 몇 m 더 솟는다
            if (crag != null && crag.Kind == CragKind.Pillars && inside > 0.3f)
            {
                // 손으로 세운 돌기둥: 안쪽의 기둥이 모두 촛대바위가 된다. 가운데가 높다
                float middle = Math.Min(1.0f, inside / (Math.Min(crag.Width, crag.Depth) * 0.35f));
                c.Spire = 0.022f + 0.022f * Hash(c.IdX, c.IdY, 9);
                c.SpireBase = ground;
                c.SpireLean = seedX * c.UpX + seedY * c.UpY;
                c.SpireTop = Math.Min(crag.Base + crag.Height * (0.45f + 0.30f * middle + 0.25f * Hash(c.IdX, c.IdY, 10)), ground + (column.Core - 1.6f) / c.Spire);
                if (c.SpireTop < ground + 2.0f) c.Spire = 0.0f;
            }

            float rise = high - low, patch = Ramp(0.05f, 0.45f, Noise(seedX / SPIRE_PATCH, seedY / SPIRE_PATCH, 3.3f, 41));
            if (crag == null && rise > 8.0f && c.Act > 0.3f && Hash(c.IdX, c.IdY, 8) < SPIRE_CHANCE * (0.14f + 1.3f * patch))
            {
                bool isOnTop = ground > low + rise * 0.72f;
                float size = Hash(c.IdX, c.IdY, 10);
                c.Spire = 0.035f + 0.075f * Hash(c.IdX, c.IdY, 9);
                c.SpireBase = ground;
                c.SpireLean = seedX * c.UpX + seedY * c.UpY;
                c.SpireTop = isOnTop ? high + 1.0f + (3.0f + 11.0f * patch) * size : low + rise * (0.35f + 0.85f * size);
                c.SpireTop = Math.Min(c.SpireTop, ground + (column.Core - 1.15f) / c.Spire);     // 끝이 바늘처럼 가늘어지기 전에 자른다
                if (c.SpireTop < ground + 3.0f) c.Spire = 0.0f;
            }

            float back = BACK_PUSH * _strength;
            c.Back = Sample(_backing, x + c.UpX * back, y + c.UpY * back);
            c.BackSlope = Sample(_slopes, x + c.UpX * back, y + c.UpY * back);
            return c;
        }

        /// <summary>기둥이 정해진 자리에서 높이 z 의 깊이를 구한다. 같은 자리의 여러 높이를 이어서 물을 때 빠르다.</summary>
        public float GetDepth(ref Column c, float z)
        {
            if (!c.IsActive) return OUTSIDE;

            float back = GetFaceDepth(c.Back, c.BackSlope, z) - (1.0f - c.Wall) * 2.5f;     // 받치는 벽
            float depth = OUTSIDE;
            if (c.Act > 0.02f)
            {
                // 가로 틈으로 나눈 토막. 틈은 조금 기울어 있다
                float level = z + c.JointShift + 0.14f * (c.X * c.UpY - c.Y * c.UpX);
                int block = (int)Math.Floor(level / c.JointStep);
                float joint = level - block * c.JointStep;
                joint = Math.Min(joint, c.JointStep - joint);                                // 가장 가까운 가로 틈까지
                float groove = 0.75f * Math.Max(0.0f, 1.0f - joint / 0.75f) * Ramp(0.0f, 1.1f, c.Edge);     // 모서리에서는 얕다. 틈과 틈이 만나 구멍이 뚫리지 않게 한다
                float slip = Hash(c.IdX * 31 + block, c.IdY * 17 - block, 11) - 0.5f;

                float push = c.Push + slip * 2.6f * c.Act * _strength;
                float faceX = c.X + c.UpX * push, faceY = c.Y + c.UpY * push;
                float face = GetFaceDepth(Sample(_solid, faceX, faceY), Sample(_slopes, faceX, faceY), z);
                float side = c.Edge + (slip - 0.5f) * 0.3f;
                float column = SmoothMin(SmoothMin(face, side), c.Cap - z) - groove - c.Seam * Math.Max(0.0f, 1.0f - (c.Edge - 0.15f) / 0.6f);

                if (c.Spire > 0.0f)
                {
                    float above = Math.Max(0.0f, z - c.SpireBase);
                    float width = c.Edge - 0.20f + 0.55f * (slip - 0.5f) - c.Spire * above;
                    column = Math.Max(column, SmoothMin(width, c.SpireTop - z - 0.35f * (c.X * c.UpX + c.Y * c.UpY - c.SpireLean)) - groove * 0.8f);
                }
                column -= (1.0f - Ramp(0.0f, 0.5f, c.Act)) * 4.0f + (1.0f - c.Keep) * 6.0f;       // 절벽이 끝나는 곳에서는 땅속으로 들어간다
                depth = column;
            }
            if (Math.Max(depth, back) <= OUTSIDE + 1.2f) return OUTSIDE;

            // 비바람에 파인 굴곡. 가로로 길게 파이고, 잔 굴곡이 얹힌다
            float hollow = Noise(c.X * 0.13f, c.Y * 0.13f, z * 0.34f, 21);
            float rough = Noise(c.X * 0.45f, c.Y * 0.45f, z * 0.55f, 22);
            depth += 0.30f * rough - 0.85f * Math.Max(0.0f, hollow - 0.12f);
            return Math.Min(4.0f, Math.Max(depth, back + 0.15f * rough));      // 받치는 벽까지 파이면 뒤의 땅이 드러난다
        }

        /// <summary>그 자리를 덮거나 바로 곁에 있는, 손으로 세운 절벽. 없으면 null.</summary>
        /// <param name="inside">둘레에서 안쪽으로 들어온 거리 (m, 밖은 음수)</param>
        private Crag FindCrag(float x, float y, out float inside)
        {
            Crag best = null;
            inside = -CRAG_REACH;
            for (int i = 0; _crags != null && i < _crags.Count; i++)
            {
                float depth = _crags[i].GetInside(x, y);
                if (depth <= inside) continue;
                inside = depth;
                best = _crags[i];
            }
            return best;
        }

        /// <summary>자리가 든 기둥의 칸. 칸의 경계가 곧지 않게 자리를 흔들어 찾는다</summary>
        private static Cell FindColumnCell(float x, float y)
        {
            return FindCell(x + Noise(x * 0.21f, y * 0.21f, 0.5f, 31) * 0.9f, y + Noise(x * 0.21f, y * 0.21f, 7.5f, 32) * 0.9f, COLUMN, 0);
        }

        /// <summary>손으로 세운 절벽만큼 솟은 땅을 만든다.</summary>
        /// <param name="keep">바위가 솟아도 되는 정도. 길과 집, 논밭에 걸린 곳은 솟지 않는다</param>
        /// <param name="raised">둘레에서 안쪽으로 들어온 거리 (m). 밖은 -2</param>
        private float[] Raise(Func<float, float, float> keep, out float[] raised)
        {
            float[] solid = Rent(_side * _side);
            raised = Rent(_side * _side);
            Array.Copy(_heights, solid, solid.Length);
            for (int i = 0; i < raised.Length; i++) raised[i] = -2.0f;
            foreach (Crag crag in _crags)
            {
                int reach = (int)Math.Ceiling(crag.Radius * 1.15f), centerX = (int)Math.Round(crag.X) - _originX, centerY = (int)Math.Round(crag.Y) - _originY;
                for (int y = Math.Max(0, centerY - reach); y <= Math.Min(_side - 1, centerY + reach); y++)
                {
                    for (int x = Math.Max(0, centerX - reach); x <= Math.Min(_side - 1, centerX + reach); x++)
                    {
                        int i = y * _side + x;

                        // 기둥 하나는 높이가 하나이다. 그래서 둘레가 기둥의 모서리를 따라 꺾이고 윗면이 계단처럼 어긋난다
                        Cell cell = FindColumnCell(_originX + x, _originY + y);
                        if (!crag.TryGetTop(cell.SeedX, cell.SeedY, out float inside, out float top)) continue;
                        top += crag.Height * CRAG_STEP * (Hash(cell.X, cell.Y, 13) - 0.6f);
                        if (top <= _heights[i]) continue;
                        float allowed = keep?.Invoke(_originX + x, _originY + y) ?? 1.0f;
                        if (allowed <= 0.0f) continue;
                        float rise = (top - _heights[i]) * Ramp(0.0f, CRAG_RISE, inside) * allowed;
                        if (rise < CRAG_LOWEST) continue;
                        solid[i] = Math.Max(solid[i], _heights[i] + rise);
                        raised[i] = Math.Max(raised[i], inside);
                    }
                }
            }
            return solid;
        }

        /// <summary>땅의 기울기 (1 m 에 오르는 높이)</summary>
        /// <param name="steepest">가장 가파른 기울기</param>
        private float[] GetSlopes(float[] heights, out float steepest)
        {
            float[] slopes = Rent(_side * _side);
            Array.Clear(slopes, 0, slopes.Length);      // 가장자리 한 줄은 아래에서 채우지 않는다
            steepest = 0.0f;
            for (int y = 1; y < _side - 1; y++)
            {
                for (int x = 1; x < _side - 1; x++)
                {
                    int i = y * _side + x;
                    float dx = (heights[i + 1] - heights[i - 1]) * 0.5f, dy = (heights[i + _side] - heights[i - _side]) * 0.5f;
                    slopes[i] = (float)Math.Sqrt(dx * dx + dy * dy);
                    steepest = Math.Max(steepest, slopes[i]);
                }
            }
            return slopes;
        }

        /// <summary>자리가 든 칸을 찾는다. 가장 가까운 씨앗의 칸이다</summary>
        /// <param name="size">칸의 평균 너비 (m)</param>
        /// <param name="channel">난수의 갈래</param>
        private static Cell FindCell(float x, float y, float size, int channel)
        {
            int cx = (int)Math.Floor(x / size), cy = (int)Math.Floor(y / size);
            Cell cell = new Cell { Distance = float.MaxValue, Edge = float.MaxValue, Core = float.MaxValue };
            for (int k = 0; k < 9; k++)
            {
                GetSeed(cx + k % 3 - 1, cy + k / 3 - 1, size, channel, out float sx, out float sy);
                float distance = (sx - x) * (sx - x) + (sy - y) * (sy - y);
                if (distance >= cell.Distance) continue;
                cell.X = cx + k % 3 - 1;
                cell.Y = cy + k / 3 - 1;
                cell.SeedX = sx;
                cell.SeedY = sy;
                cell.Distance = distance;
            }

            // 이웃한 씨앗과의 수직이등분선 가운데 가장 가까운 것이 경계이다
            for (int k = 0; k < 25; k++)
            {
                if (k == 12) continue;
                GetSeed(cell.X + k % 5 - 2, cell.Y + k / 5 - 2, size, channel, out float sx, out float sy);
                float dx = sx - cell.SeedX, dy = sy - cell.SeedY, between = (float)Math.Sqrt(dx * dx + dy * dy);
                cell.Core = Math.Min(cell.Core, between * 0.5f);
                cell.Edge = Math.Min(cell.Edge, between * 0.5f - ((x - cell.SeedX) * dx + (y - cell.SeedY) * dy) / between);
            }
            return cell;
        }

        private static void GetSeed(int cellX, int cellY, float size, int channel, out float x, out float y)
        {
            x = (cellX + 0.12f + 0.76f * Hash(cellX, cellY, channel + 1)) * size;
            y = (cellY + 0.12f + 0.76f * Hash(cellX, cellY, channel + 2)) * size;
        }

        /// <summary>비탈진 면에서 잰 깊이. 세로로 잰 차이를 기울기로 눕힌다</summary>
        private static float GetFaceDepth(float height, float slope, float z)
        {
            return (height - z) / (float)Math.Sqrt(1.0f + slope * slope);
        }

        /// <summary>둘 가운데 작은 값. 비슷할 때는 둥글게 잇는다</summary>
        private static float SmoothMin(float a, float b)
        {
            float t = Math.Max(0.0f, ROUND - Math.Abs(a - b)) / ROUND;
            return Math.Min(a, b) - t * t * ROUND * 0.25f;
        }

        /// <summary>자료를 월드 자리에서 부드럽게 읽는다. 자료 밖은 가장자리의 값이다</summary>
        private float Sample(float[] data, float worldX, float worldY)
        {
            float x = Math.Max(0.0f, Math.Min(_side - 1.001f, worldX - _originX)), y = Math.Max(0.0f, Math.Min(_side - 1.001f, worldY - _originY));
            int ix = (int)x, iy = (int)y, i = iy * _side + ix;
            float s = x - ix, t = y - iy;
            return (data[i] * (1.0f - s) + data[i + 1] * s) * (1.0f - t) + (data[i + _side] * (1.0f - s) + data[i + _side + 1] * s) * t;
        }

        /// <summary>둘레 radius 안에서 가장 큰 값(또는 작은 값)</summary>
        private float[] Spread(float[] data, int radius, bool isMax)
        {
            return FilterTwice(data, radius, isMax ? 1 : -1);
        }

        /// <summary>둘레 radius 안의 평균</summary>
        private float[] Blur(float[] data, int radius)
        {
            return FilterTwice(data, radius, 0);
        }

        /// <summary>가로로 훑고 세로로 한 번 더 훑는다.</summary>
        private float[] FilterTwice(float[] data, int radius, int mode)
        {
            float[] once = Filter(data, radius, 1, mode), twice = Filter(once, radius, _side, mode);
            Return(once);
            return twice;
        }

        /// <summary>한 방향으로 훑는다. step 은 이웃까지의 칸 수 (1 = 가로, side = 세로), mode 는 1 최대, -1 최소, 0 평균</summary>
        private float[] Filter(float[] data, int radius, int step, int mode)
        {
            float[] output = Rent(data.Length);
            int line = step == 1 ? _side : 1;
            for (int k = 0; k < _side; k++)
            {
                for (int i = 0; i < _side; i++)
                {
                    int from = Math.Max(0, i - radius), to = Math.Min(_side - 1, i + radius);
                    float value = mode == 0 ? 0.0f : data[k * line + from * step];
                    for (int n = from; n <= to; n++)
                    {
                        float other = data[k * line + n * step];
                        value = mode == 0 ? value + other : mode > 0 ? (other > value ? other : value) : (other < value ? other : value);
                    }
                    output[k * line + i * step] = mode == 0 ? value / (to - from + 1) : value;
                }
            }
            return output;
        }

        /// <summary>쓰던 배열을 받는다. 값은 지워져 있지 않다.</summary>
        internal static float[] Rent(int length)
        {
            while (s_free.TryTake(out float[] data))
                if (data.Length == length) return data;     // 크기가 다른 것은 버린다
            return new float[length];
        }

        /// <summary>쓰던 배열을 돌려준다.</summary>
        internal static void Return(float[] data)
        {
            if (s_free.Count < MAX_FREE) s_free.Add(data);
        }

        private static float Hash(int x, int y, int channel) => RockPlanner.Hash(x, y, channel, SEED);

        /// <summary>격자마다의 난수를 부드럽게 이은 값 (-1 ~ 1)</summary>
        internal static float Noise(float x, float y, float z, int channel)
        {
            int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y), iz = (int)Math.Floor(z);
            float s = x - ix, t = y - iy, u = z - iz;
            s = s * s * (3.0f - 2.0f * s);
            t = t * t * (3.0f - 2.0f * t);
            u = u * u * (3.0f - 2.0f * u);
            int seed = SEED + channel;
            float a = RockPlanner.Hash(ix, iy, iz, seed) * (1.0f - s) + RockPlanner.Hash(ix + 1, iy, iz, seed) * s;
            float b = RockPlanner.Hash(ix, iy + 1, iz, seed) * (1.0f - s) + RockPlanner.Hash(ix + 1, iy + 1, iz, seed) * s;
            float c = RockPlanner.Hash(ix, iy, iz + 1, seed) * (1.0f - s) + RockPlanner.Hash(ix + 1, iy, iz + 1, seed) * s;
            float d = RockPlanner.Hash(ix, iy + 1, iz + 1, seed) * (1.0f - s) + RockPlanner.Hash(ix + 1, iy + 1, iz + 1, seed) * s;
            return ((a * (1.0f - t) + b * t) * (1.0f - u) + (c * (1.0f - t) + d * t) * u) * 2.0f - 1.0f;
        }

        private static float Ramp(float from, float to, float value)
        {
            float t = Math.Max(0.0f, Math.Min(1.0f, (value - from) / (to - from)));
            return t * t * (3.0f - 2.0f * t);
        }
    }
}
