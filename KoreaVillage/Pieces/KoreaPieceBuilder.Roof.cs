using Structures;
using OpenGL;
using System;

namespace KoreaVillage
{
    // 추녀가 있는 지붕(팔작, 모퉁이, 사모)의 메시. 기와지붕과 단면이 같아서 나란히 이으면 이음새가 맞는다
    //
    // 지붕을 위에서 보면 몇 개의 지붕면(Slope)으로 나뉜다. 지붕면마다 두 방향이 있다
    //   s : 용마루에서 처마로 흘러내린 수평 거리 (0 ~ ROOF_LENGTH). 높이는 s 만으로 정해진다 (RoofHeight)
    //   c : 처마를 따라가는 수평 거리
    // 두 지붕면은 s 가 같은 곳, 곧 45도 선에서 만난다. 볼록하면 추녀, 오목하면 회첨이다
    public sealed partial class KoreaPieceBuilder
    {
        private const float ROOF_LENGTH = KoreaPieces.KAN + EAVE;    // 용마루에서 처마 끝까지의 수평 거리 (m). 앞뒤 두 칸 지붕의 절반
        private const float CORNER_LIFT = 0.3f;                    // 추녀 끝이 처마보다 들리는 높이 (m)
        private const float GABLE_START = 1.2f;                    // 팔작지붕의 합각 밑변이 놓이는 s (m)
        private const float VERGE = 0.25f;                         // 합각 밖으로 내민 지붕의 길이 (m)
        private const float BEAM_HALF = 0.13f;                     // 대들보 두께의 절반 (m). 이웃한 지붕이 반쪽씩 그려 하나가 된다
        private const float MIDDLE_PURLIN = 1.2f;                  // 가운데에서 중도리까지의 거리 (m)
        private const float MIDDLE_PURLIN_Z = 0.48f;               // 기둥 윗면에서 중도리 밑까지 (m)
        private const float RIDGE_PURLIN_Z = 1.28f;                // 기둥 윗면에서 종도리(용마루 밑의 도리) 밑까지 (m)
        private const float MIN_SPAN = 1.0e-3f;                    // 이보다 짧은 토막은 만들지 않는다 (m)

        private static readonly float[] SLOPE_STEPS = { 0.6f, 1.2f, 2.4f, 100.0f };     // LOD 마다 지붕면을 처마 방향으로 나누는 간격 (m). 추녀의 들림을 나타낸다

        /// <summary>지붕면 하나. 자리(`Cuts`)마다 시작과 끝을 적고, 사이는 곧게 잇는다</summary>
        private struct Slope
        {
            public Vertex3f Origin;     // s = 0, c = 0 인 자리 (높이는 쓰지 않는다)
            public Vertex3f Flow;       // s 방향 (수평, 길이 1)
            public Vertex3f Along;      // c 방향 (수평, 길이 1)
            public float[] Cuts;        // 처마 방향 자리 c. 오름차순이고, 값이 같은 두 개는 시작 자리가 갑자기 바뀌는 곳이다
            public float[] Starts;      // 자리마다 시작하는 s
            public float[] Ends;        // 자리마다 끝나는 s. ROOF_LENGTH 이면 처마이다
        }

        private Func<float, float, float> _lift;       // 만드는 중인 지붕의 (x, y) 에서 처마가 들리는 높이

        /// <summary>팔작지붕의 끝 칸. +x 쪽이 바깥이다</summary>
        private void BuildHipRoof(PieceKind kind)
        {
            float half = kind.Width * 0.5f;
            float wall = kind.Depth * 0.5f;
            float support = -kind.Rise;
            float ridge = support + ROOF_RIDGE;
            float eave = half + EAVE;                   // 옆 처마 끝의 x
            float gable = eave - ROOF_LENGTH + GABLE_START;     // 합각이 서는 x
            float verge = gable + VERGE;                // 합각 위 지붕이 끝나는 x
            _lift = (x, y) => LiftCorner((x + half) / ROOF_LENGTH, Math.Abs(y) / ROOF_LENGTH, 2);

            for (int side = -1; side <= 1; side += 2)
            {
                // 앞뒤 지붕면: 합각까지는 용마루에서 시작하고, 그 밖은 추녀에서 시작한다
                BuildSlope(new Slope
                {
                    Flow = P(0.0f, side, 0.0f),
                    Along = AXIS_X,
                    Cuts = new[] { -half, verge, verge, eave },
                    Starts = new[] { 0.0f, 0.0f, verge + ROOF_LENGTH - eave, ROOF_LENGTH },
                    Ends = new[] { ROOF_LENGTH, ROOF_LENGTH, ROOF_LENGTH, ROOF_LENGTH }
                }, support);
                BuildGable(side, gable, verge, support);
                AddHipRidge(P(eave - ROOF_LENGTH, 0.0f, 0.0f), P(1.0f, side, 0.0f), GABLE_START, support);          // 추녀마루
                AddHipRafter(P(eave - ROOF_LENGTH, 0.0f, 0.0f), P(1.0f, side, 0.0f), GABLE_START, support);
                AddHipRidge(P(verge - 0.1f, 0.0f, 0.0f), P(0.0f, side, 0.0f), 0.1f, support, GABLE_START + 0.15f);  // 내림마루
            }

            // 옆 지붕면: 합각 밑에서 시작한다
            BuildSlope(new Slope
            {
                Origin = P(eave - ROOF_LENGTH, 0.0f, 0.0f),
                Flow = AXIS_X,
                Along = AXIS_Y,
                Cuts = new[] { -ROOF_LENGTH, -GABLE_START, GABLE_START, ROOF_LENGTH },
                Starts = new[] { ROOF_LENGTH, GABLE_START, GABLE_START, ROOF_LENGTH },
                Ends = new[] { ROOF_LENGTH, ROOF_LENGTH, ROOF_LENGTH, ROOF_LENGTH }
            }, support);

            AddMainRidge(-half, verge + 0.05f, false, ridge);
            AddRidgeEnd(verge - 0.02f, 0.0f, ridge);
            AddPurlin(-half, half, -wall, false, support);
            AddPurlin(-half, half, wall, false, support);
            AddPurlin(-wall, wall, half, true, support);
            AddPurlin(-half, gable, 0.0f, false, support + RIDGE_PURLIN_Z);
            AddPurlin(-half, gable, -MIDDLE_PURLIN, false, support + MIDDLE_PURLIN_Z);
            AddPurlin(-half, gable, MIDDLE_PURLIN, false, support + MIDDLE_PURLIN_Z);
            AddPurlin(-MIDDLE_PURLIN, MIDDLE_PURLIN, gable, true, support + MIDDLE_PURLIN_Z);       // 합각 밑
            AddFrame(-half, -half + BEAM_HALF, false, support);
        }

        /// <summary>ㄱ자 모퉁이의 지붕. -x 쪽과 -y 쪽에 지붕이 이어진다</summary>
        private void BuildCornerRoof(PieceKind kind)
        {
            float half = kind.Width * 0.5f;
            float support = -kind.Rise;
            float ridge = support + ROOF_RIDGE;
            _lift = (x, y) => LiftCorner((x + half) / (half + ROOF_LENGTH), (y + half) / (half + ROOF_LENGTH), 3);

            for (int i = 0; i < 2; i++)
            {
                // i = 0 은 y 로 흐르는 면(가로채), 1 은 x 로 흐르는 면(세로채). 대각선에 대해 서로 뒤집은 모양이다
                Vertex3f flow = i == 0 ? AXIS_Y : AXIS_X;
                Vertex3f along = i == 0 ? AXIS_X : AXIS_Y;

                // 바깥 면: 가운데부터는 추녀에서 시작한다
                BuildSlope(new Slope
                {
                    Flow = flow,
                    Along = along,
                    Cuts = new[] { -half, 0.0f, ROOF_LENGTH },
                    Starts = new[] { 0.0f, 0.0f, ROOF_LENGTH },
                    Ends = new[] { ROOF_LENGTH, ROOF_LENGTH, ROOF_LENGTH }
                }, support);

                // 안쪽 면: 회첨에서 끝난다
                BuildSlope(new Slope
                {
                    Flow = Scale(flow, -1.0f),
                    Along = along,
                    Cuts = new[] { -half, 0.0f },
                    Starts = new[] { 0.0f, 0.0f },
                    Ends = new[] { half, 0.0f }
                }, support);

                bool isAlongY = i == 1;
                AddMainRidge(-half, 0.17f, isAlongY, ridge);
                AddPurlin(-half, half, half, isAlongY, support);
                AddPurlin(-half, 0.1f, 0.0f, isAlongY, support + RIDGE_PURLIN_Z);
                AddPurlin(-half, MIDDLE_PURLIN, MIDDLE_PURLIN, isAlongY, support + MIDDLE_PURLIN_Z);
                AddPurlin(-half, -MIDDLE_PURLIN, -MIDDLE_PURLIN, isAlongY, support + MIDDLE_PURLIN_Z);
                AddFrame(-half, -half + BEAM_HALF, isAlongY, support);
                AddMainBeam(-BEAM_HALF, BEAM_HALF, isAlongY, support);
            }
            AddKingPost(support, RIDGE_PURLIN_Z);
            AddHipRidge(P(0.0f, 0.0f, 0.0f), P(1.0f, 1.0f, 0.0f), 0.1f, support);
            AddHipRafter(P(0.0f, 0.0f, 0.0f), P(1.0f, 1.0f, 0.0f), 0.0f, support);
            AddHipRafter(P(0.0f, 0.0f, 0.0f), P(-1.0f, -1.0f, 0.0f), 0.0f, support, half);     // 회첨 밑
        }

        /// <summary>정자의 사모지붕. 꼭대기에 절병통을 얹는다</summary>
        private void BuildPavilionRoof(PieceKind kind)
        {
            float half = kind.Width * 0.5f;
            float support = -kind.Rise;
            float ridge = support + ROOF_RIDGE;
            _lift = (x, y) => LiftCorner(Math.Abs(x) / ROOF_LENGTH, Math.Abs(y) / ROOF_LENGTH, 2);

            for (int i = 0; i < 4; i++)
            {
                float sign = i < 2 ? 1.0f : -1.0f;
                bool isAlongY = i % 2 == 0;
                BuildSlope(new Slope
                {
                    Flow = Scale(isAlongY ? AXIS_X : AXIS_Y, sign),
                    Along = isAlongY ? AXIS_Y : AXIS_X,
                    Cuts = new[] { -ROOF_LENGTH, 0.0f, ROOF_LENGTH },
                    Starts = new[] { ROOF_LENGTH, 0.0f, ROOF_LENGTH },
                    Ends = new[] { ROOF_LENGTH, ROOF_LENGTH, ROOF_LENGTH }
                }, support);
                AddPurlin(-half, half, sign * half, isAlongY, support);
                AddPurlin(-MIDDLE_PURLIN, MIDDLE_PURLIN, sign * MIDDLE_PURLIN, isAlongY, support + MIDDLE_PURLIN_Z);
                if (i < 2) AddMainBeam(-BEAM_HALF, BEAM_HALF, isAlongY, support);
                AddHipRidge(P(0.0f, 0.0f, 0.0f), P(sign, isAlongY ? sign : -sign, 0.0f), 0.28f, support);
                AddHipRafter(P(0.0f, 0.0f, 0.0f), P(sign, isAlongY ? sign : -sign, 0.0f), 0.0f, support);
            }

            AddKingPost(support, RIDGE_PURLIN_Z + 0.2f);

            // 절병통: 아래가 넓은 항아리 모양을 네모로 쌓는다
            if (_lod == 3)
            {
                AddPanel(-0.18f, 0.18f, 0.0f, ridge, ridge + 0.75f, RIDGE_FAR, LAYER_PLASTER);
                return;
            }
            AddBox(-0.24f, 0.24f, -0.24f, 0.24f, ridge - 0.15f, ridge + 0.2f, Shade(WHITE, 0.9f), LAYER_PLASTER, Faces.Sides | Faces.Top);
            AddBox(-0.18f, 0.18f, -0.18f, 0.18f, ridge + 0.2f, ridge + 0.5f, WHITE, LAYER_RIDGE_TILE, Faces.Sides | Faces.Top);
            AddBox(-0.1f, 0.1f, -0.1f, 0.1f, ridge + 0.5f, ridge + 0.8f, WHITE, LAYER_RIDGE_TILE, Faces.Sides | Faces.Top);
        }

        /// <summary>지붕면 하나: 기와면, 처마 밑, 처마 끝, 수키와, 서까래</summary>
        /// <param name="support">기둥 윗면의 높이</param>
        private void BuildSlope(Slope slope, float support)
        {
            const float RAFTER_STEP = 0.4f;
            int segments = ROOF_SEGMENTS[_lod];
            Vertex3f sheet = P(0.0f, 0.0f, -ROOF_SHEET);
            Vertex3f down = P(0.0f, 0.0f, -1.0f);

            for (int k = 0; k + 1 < slope.Cuts.Length; k++)
            {
                float span = slope.Cuts[k + 1] - slope.Cuts[k];
                if (span < MIN_SPAN) continue;

                int columns = Math.Max(1, (int)Math.Round(span / SLOPE_STEPS[_lod]));
                for (int column = 0; column < columns; column++)
                {
                    float t0 = column / (float)columns;
                    float t1 = (column + 1) / (float)columns;
                    float c0 = Mix(slope.Cuts[k], slope.Cuts[k + 1], t0), c1 = Mix(slope.Cuts[k], slope.Cuts[k + 1], t1);
                    float start0 = Mix(slope.Starts[k], slope.Starts[k + 1], t0), start1 = Mix(slope.Starts[k], slope.Starts[k + 1], t1);
                    float end0 = Mix(slope.Ends[k], slope.Ends[k + 1], t0), end1 = Mix(slope.Ends[k], slope.Ends[k + 1], t1);

                    for (int i = 0; i < segments; i++)
                    {
                        float s0 = Mix(start0, end0, i / (float)segments), s1 = Mix(start0, end0, (i + 1) / (float)segments);
                        float r0 = Mix(start1, end1, i / (float)segments), r1 = Mix(start1, end1, (i + 1) / (float)segments);
                        if (s1 - s0 < MIN_SPAN && r1 - r0 < MIN_SPAN) continue;

                        Vertex3f a = OnSlope(slope, c0, s0, support), b = OnSlope(slope, c1, r0, support);
                        Vertex3f c = OnSlope(slope, c1, r1, support), d = OnSlope(slope, c0, s1, support);
                        Vertex3f up = s1 - s0 > r1 - r0 ? Sub(a, d) : Sub(b, c);

                        AddSheet(a, b, c, d, WHITE, LAYER_ROOF_TILE, AXIS_Z, up, null, GetRun(s0));
                        if (_lod < 2) AddSheet(Add(a, sheet), Add(b, sheet), Add(c, sheet), Add(d, sheet), Shade(WHITE, 0.72f), LAYER_PLASTER, down, up, null, GetRun(s0));
                        if (_lod < 3 && i == segments - 1 && end0 > ROOF_LENGTH - MIN_SPAN && end1 > ROOF_LENGTH - MIN_SPAN)
                            AddSheet(d, c, Add(c, sheet), Add(d, sheet), WHITE, LAYER_RIDGE_TILE, slope.Flow, AXIS_Z);
                    }
                }
            }
            if (_lod > 0) return;

            // 수키와와 서까래는 이웃한 기와지붕과 줄이 맞도록 칸의 격자에 놓는다
            for (float c = FirstLine(slope.Cuts[0], TILE_PITCH); c < slope.Cuts[slope.Cuts.Length - 1]; c += TILE_PITCH)
            {
                if (!TryGetSpan(slope, c, out float start, out float end)) continue;
                for (int i = 0; i < segments; i++)
                {
                    float s0 = Mix(start, end, i / (float)segments), s1 = Mix(start, end, (i + 1) / (float)segments);
                    AddTileRow(OnSlope(slope, c, s0, support), OnSlope(slope, c, s1, support), slope.Along, 0.065f, 0.06f, c, GetRun(s0),
                        false, i == segments - 1 && end > ROOF_LENGTH - MIN_SPAN);
                }
            }
            for (float c = FirstLine(slope.Cuts[0], RAFTER_STEP); c < slope.Cuts[slope.Cuts.Length - 1]; c += RAFTER_STEP)
            {
                if (TryGetSpan(slope, c, out float start, out float end)) AddSlopeRafter(slope, c, start, Math.Min(end, ROOF_LENGTH - 0.06f), support);
            }
        }

        /// <summary>합각: 옆 지붕면 위에 선 세모난 벽의 반쪽과, 지붕 끝을 따라 내려오는 박공널</summary>
        /// <param name="side">앞(-1) 이나 뒤(1)</param>
        /// <param name="gable">합각이 서는 x</param>
        /// <param name="verge">합각 위 지붕이 끝나는 x</param>
        private void BuildGable(int side, float gable, float verge, float support)
        {
            const float BOARD = 0.3f;       // 박공널의 폭
            int segments = _lod < 2 ? 4 : 1;
            float bottom = support + RoofHeight(GABLE_START / ROOF_LENGTH) - ROOF_SHEET - 0.04f;     // 안에서 올려다볼 때 틈이 보이지 않게 지붕면 밑까지 내린다

            for (int i = 0; i < segments; i++)
            {
                float s0 = GABLE_START * i / segments;
                float s1 = GABLE_START * (i + 1) / segments;
                float top0 = support + RoofHeight(s0 / ROOF_LENGTH) - ROOF_SHEET * 0.5f;
                float top1 = Math.Max(bottom, support + RoofHeight(s1 / ROOF_LENGTH) - ROOF_SHEET * 0.5f);
                AddSheet(P(gable, side * s0, bottom), P(gable, side * s1, bottom), P(gable, side * s1, top1), P(gable, side * s0, top0),
                    _lod == 3 ? WALL_MERGED : WHITE, LAYER_PLASTER, AXIS_X, AXIS_Z);
                if (_lod == 3) continue;

                // 박공널은 밖으로 나온 지붕의 끝에 붙는다
                float edge = GABLE_START + VERGE;
                float e0 = edge * i / segments, e1 = edge * (i + 1) / segments;
                float z0 = support + RoofHeight(e0 / ROOF_LENGTH), z1 = support + RoofHeight(e1 / ROOF_LENGTH);
                AddSheet(P(verge, side * e0, z0), P(verge, side * e1, z1), P(verge, side * e1, z1 - BOARD), P(verge, side * e0, z0 - BOARD),
                    WOOD, LAYER_WOOD, AXIS_X, P(0.0f, -side, z0 - z1));
            }
        }

        /// <summary>용마루: 회줄 위에 적새를 쌓고 수키와로 덮는다</summary>
        /// <param name="from">시작하는 자리 (x, isAlongY 이면 y)</param>
        /// <param name="to">끝나는 자리</param>
        /// <param name="isAlongY">y 방향으로 뻗는가</param>
        /// <param name="ridge">기와면 꼭대기의 높이</param>
        private void AddMainRidge(float from, float to, bool isAlongY, float ridge)
        {
            Faces fronts = isAlongY ? Faces.Ends : Faces.Front | Faces.Back;
            if (_lod == 3)
            {
                AddRidgeBox(from, to, isAlongY, 0.15f, ridge - 0.1f, ridge + 0.32f, RIDGE_FAR, LAYER_PLASTER, fronts);
                return;
            }
            if (_lod > 0)
            {
                // 수키와의 둥근 등은 넓이가 같은 높이만큼 적새를 올려 대신한다
                AddRidgeBox(from, to, isAlongY, 0.14f, ridge - 0.1f, ridge + 0.1f, Shade(WHITE, 0.9f), LAYER_PLASTER, _lod == 1 ? Faces.Sides : fronts);
                AddRidgeBox(from, to, isAlongY, 0.17f, ridge + 0.1f, ridge + 0.32f, WHITE, LAYER_RIDGE_TILE, Faces.Sides | Faces.Top);
                return;
            }
            AddRidgeBox(from, to, isAlongY, 0.14f, ridge - 0.1f, ridge + 0.1f, Shade(WHITE, 0.9f), LAYER_PLASTER, Faces.All);
            AddRidgeBox(from, to, isAlongY, 0.17f, ridge + 0.1f, ridge + 0.27f, WHITE, LAYER_RIDGE_TILE, Faces.All);
            AddTileRow(isAlongY ? P(0.0f, from, ridge + 0.27f) : P(from, 0.0f, ridge + 0.27f), isAlongY ? P(0.0f, to, ridge + 0.27f) : P(to, 0.0f, ridge + 0.27f),
                isAlongY ? AXIS_X : AXIS_Y, 0.1f, -(ridge + 0.27f), TILE_PITCH * 0.5f, 0.0f, true, true);
        }

        private void AddRidgeBox(float from, float to, bool isAlongY, float width, float z0, float z1, Vertex3f color, float layer, Faces faces)
        {
            if (isAlongY) AddBox(-width, width, from, to, z0, z1, color, layer, faces);
            else AddBox(from, to, -width, width, z0, z1, color, layer, faces);
        }

        /// <summary>용마루 끝에 선 망와</summary>
        private void AddRidgeEnd(float x, float y, float ridge)
        {
            if (_lod >= 2) return;
            AddBox(x, x + 0.12f, y - 0.2f, y + 0.2f, ridge - 0.1f, ridge + 0.55f, WHITE, LAYER_RIDGE_TILE, Faces.All);
        }

        /// <summary>추녀마루나 내림마루: 지붕면을 따라 처마까지 내려가는 낮은 마루</summary>
        /// <param name="origin">s = 0 인 자리</param>
        /// <param name="direction">s 가 1 커질 때 옮겨 가는 거리 (수평). 추녀마루는 두 축으로 함께 간다</param>
        /// <param name="start">시작하는 s</param>
        /// <param name="end">끝나는 s. 주지 않으면 처마 끝까지</param>
        private void AddHipRidge(Vertex3f origin, Vertex3f direction, float start, float support, float end = ROOF_LENGTH - 0.05f)
        {
            const float WIDTH = 0.12f;
            const float BELOW = 0.12f;      // 지붕면 밑으로 묻는 깊이
            const float ABOVE = 0.2f;       // 지붕면 위로 나온 높이
            if (_lod == 3) return;          // 0.2 m 라 보이지 않는다

            int segments = ROOF_SEGMENTS[_lod];
            Vertex3f side = Normalize(P(direction.y, -direction.x, 0.0f));
            Vertex3f wide = Scale(side, WIDTH);
            Vertex3f low = P(0.0f, 0.0f, -BELOW);
            Vertex3f high = P(0.0f, 0.0f, ABOVE);

            for (int i = 0; i < segments; i++)
            {
                Vertex3f from = OnRidge(origin, direction, Mix(start, end, i / (float)segments), support);
                Vertex3f to = OnRidge(origin, direction, Mix(start, end, (i + 1) / (float)segments), support);
                Vertex3f up = Sub(from, to);
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    Vertex3f shift = Scale(wide, sign);
                    AddSheet(Add(Add(from, shift), high), Add(Add(to, shift), high), Add(Add(to, shift), low), Add(Add(from, shift), low),
                        WHITE, LAYER_RIDGE_TILE, shift, AXIS_Z);
                }
                if (_lod == 0) AddTileRow(Add(from, high), Add(to, high), side, 0.1f, 0.08f, TILE_PITCH * 0.5f, 0.0f, i == 0, i == segments - 1);
                else AddSheet(Sub(Add(from, high), wide), Add(Add(from, high), wide), Add(Add(to, high), wide), Sub(Add(to, high), wide), WHITE, LAYER_ROOF_TILE, AXIS_Z, up);

                if (i < segments - 1 || _lod == 2) continue;

                // 끝을 막고 조금 높여 망와처럼 보이게 한다
                Vertex3f tip = P(0.0f, 0.0f, ABOVE + 0.12f);
                AddSheet(Sub(Add(to, low), wide), Add(Add(to, low), wide), Add(Add(to, tip), wide), Sub(Add(to, tip), wide), WHITE, LAYER_RIDGE_TILE, Scale(up, -1.0f), AXIS_Z);
            }
        }

        /// <summary>추녀: 두 지붕면이 만나는 선 밑의 굵은 서까래</summary>
        private void AddHipRafter(Vertex3f origin, Vertex3f direction, float start, float support, float end = ROOF_LENGTH - 0.03f)
        {
            const float WIDTH = 0.09f;
            const float HEIGHT = 0.18f;
            if (_lod >= 2) return;

            int segments = ROOF_SEGMENTS[_lod];
            Vertex3f wide = Scale(Normalize(P(direction.y, -direction.x, 0.0f)), WIDTH);
            Vertex3f top = P(0.0f, 0.0f, -ROOF_SHEET * 0.5f);
            Vertex3f bottom = P(0.0f, 0.0f, -ROOF_SHEET - HEIGHT);

            for (int i = 0; i < segments; i++)
            {
                float s0 = Mix(start, end, i / (float)segments);
                Vertex3f from = OnRidge(origin, direction, s0, support);
                Vertex3f to = OnRidge(origin, direction, Mix(start, end, (i + 1) / (float)segments), support);
                Vertex3f up = Sub(from, to);
                float v = s0 * 1.5f;

                for (int sign = -1; sign <= 1; sign += 2)
                {
                    Vertex3f shift = Scale(wide, sign);
                    AddSheet(Add(Add(from, shift), top), Add(Add(from, shift), bottom), Add(Add(to, shift), bottom), Add(Add(to, shift), top), WOOD, LAYER_WOOD, shift, up, null, v);
                }
                AddSheet(Sub(Add(from, bottom), wide), Add(Add(from, bottom), wide), Add(Add(to, bottom), wide), Sub(Add(to, bottom), wide), WOOD, LAYER_WOOD, P(0.0f, 0.0f, -1.0f), up, null, v);
                if (i == segments - 1) AddSheet(Sub(Add(to, top), wide), Add(Add(to, top), wide), Add(Add(to, bottom), wide), Sub(Add(to, bottom), wide),
                    WOOD_LIGHT, LAYER_WOOD, Scale(up, -1.0f), AXIS_Z, null, v);
            }
        }

        /// <summary>
        /// 지붕을 가로지르는 뼈대 한 벌: 대들보, 그 위의 동자주 두 개, 종보, 종도리를 받치는 대공.
        /// </summary>
        /// <param name="from">용마루 방향으로 차지하는 자리의 시작 (x, isAlongY 이면 y)</param>
        /// <param name="to">그 끝</param>
        /// <param name="isAlongY">용마루가 y 방향인가</param>
        private void AddFrame(float from, float to, bool isAlongY, float support)
        {
            const float INSET = 0.02f;      // 위로 갈수록 가늘어지게 줄이는 두께
            if (_lod >= 2) return;          // 안에 있어서 멀리서는 보이지 않는다

            float thin0 = from + INSET, thin1 = to - INSET;
            AddMainBeam(from, to, isAlongY, support);
            for (int side = -1; side <= 1; side += 2)
                AddCrossWood(thin0, thin1, side * MIDDLE_PURLIN - 0.1f, side * MIDDLE_PURLIN + 0.1f, support + 0.13f, support + MIDDLE_PURLIN_Z, isAlongY);     // 동자주
            AddCrossWood(from, to, -MIDDLE_PURLIN - 0.18f, MIDDLE_PURLIN + 0.18f, support + 0.38f, support + 0.6f, isAlongY);       // 종보
            AddCrossWood(thin0, thin1, -0.22f, 0.22f, support + 0.6f, support + 0.95f, isAlongY);                                   // 대공 아래
            AddCrossWood(thin0, thin1, -0.12f, 0.12f, support + 0.95f, support + RIDGE_PURLIN_Z, isAlongY);                         // 대공 위
        }

        /// <summary>대들보. 앞 기둥에서 뒤 기둥까지 가로지른다. 지붕을 뚫지 않게 기둥 윗면보다 조금 아래에 건다</summary>
        private void AddMainBeam(float from, float to, bool isAlongY, float support)
        {
            if (_lod >= 2) return;
            AddCrossWood(from, to, -KoreaPieces.KAN - 0.12f, KoreaPieces.KAN + 0.12f, support - 0.2f, support + 0.13f, isAlongY);
        }

        /// <summary>대들보가 엇갈리는 가운데에서 꼭대기를 받치는 기둥</summary>
        private void AddKingPost(float support, float height)
        {
            if (_lod < 2) AddWood(-0.11f, 0.11f, -0.11f, 0.11f, support + 0.13f, support + height, WOOD);
        }

        /// <summary>용마루와 직각으로 놓인 나무</summary>
        /// <param name="from">용마루 방향의 시작</param>
        /// <param name="to">용마루 방향의 끝</param>
        /// <param name="a0">가로지르는 방향의 시작</param>
        /// <param name="a1">가로지르는 방향의 끝</param>
        private void AddCrossWood(float from, float to, float a0, float a1, float z0, float z1, bool isAlongY)
        {
            if (isAlongY) AddWood(a0, a1, from, to, z0, z1, WOOD);
            else AddWood(from, to, a0, a1, z0, z1, WOOD);
        }

        /// <summary>도리. 서까래를 받치며 용마루와 나란히 간다</summary>
        /// <param name="from">시작하는 자리 (x, isAlongY 이면 y)</param>
        /// <param name="to">끝나는 자리</param>
        /// <param name="offset">나머지 축의 자리</param>
        /// <param name="z">밑면의 높이</param>
        private void AddPurlin(float from, float to, float offset, bool isAlongY, float z)
        {
            if (_lod >= 2) return;
            if (isAlongY) AddWood(offset - 0.1f, offset + 0.1f, from, to, z, z + 0.2f, WOOD, _lod == 0 ? Faces.All : Faces.Ends | Faces.Bottom);
            else AddWood(from, to, offset - 0.1f, offset + 0.1f, z, z + 0.2f, WOOD, _lod == 0 ? Faces.All : Faces.Front | Faces.Back | Faces.Bottom);
        }

        /// <summary>지붕면 밑의 서까래 하나</summary>
        private void AddSlopeRafter(Slope slope, float c, float start, float end, float support)
        {
            const float RADIUS = 0.05f;
            const int SEGMENTS = 4;
            Vertex3f wide = Scale(slope.Along, RADIUS);
            Vertex3f top = P(0.0f, 0.0f, -ROOF_SHEET);
            Vertex3f bottom = P(0.0f, 0.0f, -ROOF_SHEET - RADIUS * 2.0f);
            if (end - start < MIN_SPAN) return;

            for (int i = 0; i < SEGMENTS; i++)
            {
                float s0 = Mix(start, end, i / (float)SEGMENTS);
                Vertex3f from = OnSlope(slope, c, s0, support);
                Vertex3f to = OnSlope(slope, c, Mix(start, end, (i + 1) / (float)SEGMENTS), support);
                Vertex3f up = Sub(from, to);
                float v = GetRun(s0) + 1.33f * c;       // 서까래마다 다른 결

                for (int sign = -1; sign <= 1; sign += 2)
                {
                    Vertex3f shift = Scale(wide, sign);
                    AddSheet(Add(Add(from, shift), top), Add(Add(from, shift), bottom), Add(Add(to, shift), bottom), Add(Add(to, shift), top), WOOD_LIGHT, LAYER_WOOD, shift, up, null, v);
                }
                AddSheet(Sub(Add(from, bottom), wide), Add(Add(from, bottom), wide), Add(Add(to, bottom), wide), Sub(Add(to, bottom), wide), WOOD_LIGHT, LAYER_WOOD, P(0.0f, 0.0f, -1.0f), up, null, v);
                if (i == SEGMENTS - 1) AddSheet(Sub(Add(to, top), wide), Add(Add(to, top), wide), Add(Add(to, bottom), wide), Sub(Add(to, bottom), wide),
                    Shade(WOOD_LIGHT, 1.3f), LAYER_WOOD, slope.Flow, AXIS_Z, null, v);
            }
        }

        /// <summary>c 에서 지붕면이 차지하는 s 의 범위. 수키와를 놓기에 너무 짧으면 false.</summary>
        private static bool TryGetSpan(Slope slope, float c, out float start, out float end)
        {
            start = 0.0f;
            end = 0.0f;
            for (int k = 0; k + 1 < slope.Cuts.Length; k++)
            {
                if (c < slope.Cuts[k] || c >= slope.Cuts[k + 1]) continue;
                float t = (c - slope.Cuts[k]) / (slope.Cuts[k + 1] - slope.Cuts[k]);
                start = Mix(slope.Starts[k], slope.Starts[k + 1], t);
                end = Mix(slope.Ends[k], slope.Ends[k + 1], t);
                return end - start > 0.05f;
            }
            return false;
        }

        /// <summary>min 보다 큰, (정수 + 0.5) x step 인 첫 자리</summary>
        private static float FirstLine(float min, float step)
        {
            return ((float)Math.Floor(min / step + 0.5f - 1.0e-3f) + 0.5f) * step;
        }

        private Vertex3f OnSlope(Slope slope, float c, float s, float support)
        {
            Vertex3f p = Add(slope.Origin, Add(Scale(slope.Along, c), Scale(slope.Flow, s)));
            return P(p.x, p.y, support + RoofHeight(s / ROOF_LENGTH) + _lift(p.x, p.y));
        }

        private Vertex3f OnRidge(Vertex3f origin, Vertex3f direction, float s, float support)
        {
            Vertex3f p = Add(origin, Scale(direction, s));
            return P(p.x, p.y, support + RoofHeight(s / ROOF_LENGTH) + _lift(p.x, p.y));
        }

        /// <summary>추녀 쪽으로 갈수록 들리는 높이. u, v 는 두 방향으로 추녀에 다가간 정도 (0 ~ 1)</summary>
        /// <param name="power">클수록 추녀 가까이에서만 들린다. 2 이상이면 0 인 곳에서 이웃 지붕과 꺾이지 않고 이어진다</param>
        private static float LiftCorner(float u, float v, int power)
        {
            float x = Math.Max(0.0f, Math.Min(1.0f, u));
            float y = Math.Max(0.0f, Math.Min(1.0f, v));
            return CORNER_LIFT * (float)Math.Pow(x * y, power);
        }

        /// <summary>용마루에서 지붕면을 따라 s 까지 내려온 거리. 기와 무늬의 세로 자리이다</summary>
        private static float GetRun(float s)
        {
            const int STEPS = 8;
            float run = 0.0f;
            for (int i = 0; i < STEPS; i++)
            {
                float dz = RoofHeight(s * i / STEPS / ROOF_LENGTH) - RoofHeight(s * (i + 1) / STEPS / ROOF_LENGTH);
                float ds = s / STEPS;
                run += (float)Math.Sqrt(ds * ds + dz * dz);
            }
            return run;
        }

        private static float Mix(float a, float b, float t) => a + (b - a) * t;
    }
}