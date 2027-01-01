using Structures;
using System;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>
    /// # 마당 두르기 (PalaceYardPlanner)
    /// 전각의 둘레나 빈 땅에 회랑이나 궁담을 네모로 두르고 앞의 가운데에 세 칸 문을 세운다. 놓는 것은 부르는 쪽이 한다
    ///
    /// ## 순서
    /// 1. `Aim` : 겨눈 전각을 찾아 네모의 자리와 크기를 정한다. 보는 사람 쪽이 앞이다. 전각이 없으면 겨눈 곳이 가운데이다
    /// 2. `Build` : 조각을 모두 짠다
    /// 3. `FindConflict` : 이미 있는 것과 겹치는지 본다
    ///
    /// ## 회랑의 단면 (밖에서 안으로)
    /// | 자리 (m) | 있는 것 |
    /// |---|---|
    /// | -1.2 ~ 6.0 | 기단 세 줄 |
    /// | 0 | 궁기둥과 궁벽, 익공. 뒤와 옆의 가운데에는 궁판문 |
    /// | 2.4 | 용마루 |
    /// | 4.8 | 궁기둥과 익공. 마당 쪽으로 열려 있다 |
    ///
    /// > 궁문(육축, 홍예, 문루)은 `PalaceYardPlanner.Gate.cs` 에 있다
    ///
    /// 꺾이는 곳의 바깥은 귀처마, 안쪽은 회첨이다. 문은 기둥이 4.8 m 이고 다포를 얹은 맞배지붕이라, 회랑의 지붕이 그 옆벽에 닿는다
    ///
    /// ---
    /// > 놓은 조각은 낱개로 저장된다. 하나를 찍어 두른 것을 모두 찾을 수 있다 (`Collect`)
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed partial class PalaceYardPlanner
    {
        public const int GATE_COUNT = 6;                // 세 칸 문의 가로 (칸)
        public const int GREAT_GATE_COUNT = 14;         // 궁문의 가로 (칸)
        private const float KAN = KoreaPieces.KAN;      // 한 칸 (m)
        private const int CORRIDOR = 2;                 // 회랑의 폭 (칸)
        private const int MIN_WIDTH = 14;               // 가로의 가장 적은 칸의 수. 문과 양 모퉁이의 회첨이 들어간다
        private const int MIN_DEPTH = 10;               // 앞뒤의 가장 적은 칸의 수
        private const int MAX_CORRIDOR = 34;            // 회랑의 한 변의 가장 많은 칸의 수 (81.6 m)
        private const int MAX_FENCE = 66;               // 궁담의 한 변의 가장 많은 칸의 수 (158.4 m)
        private const float SIDE_GAP = 4.8f;            // 전각의 옆과 뒤에서 회랑이나 담까지 비우는 거리의 최소 (m)
        private const float FRONT_GAP = 12.0f;          // 전각의 앞에서 비우는 거리의 최소 (m)
        private const float GREAT_FRONT_GAP = 24.0f;    // 앞이 궁문일 때. 문 뒤로 계단이 11 m 나온다 (m)
        private const int MIN_GREAT_WIDTH = 18;         // 궁문을 낸 궁담의 가장 적은 가로 (칸)
        private const float TOUCH = 0.06f;              // 이만큼 떨어져 있어도 이어진 것으로 본다 (m)
        private const float YAW_STEP = 15.0f;           // 빈 땅에 두를 때 방향을 맞추는 간격 (도)
        private const float FOUNDATION = 0.1f;          // 기초가 땅보다 더 내려가는 깊이 (m)

        private readonly StructureStore _store;                         // 구조물 저장소
        private readonly PiecePlacer _placer;                           // 담의 높이 정하기, 겹치는 것 찾기
        private readonly PalaceRoofPlanner _roofPlanner;                // 문의 지붕 짜기
        private readonly Func<float, float, float?> _heightQuery;       // 월드 (x, y) 의 지형 높이 (없으면 null)
        private readonly List<Piece> _near = new List<Piece>();         // 둘레의 조각 (재사용)
        private readonly List<Piece> _hall = new List<Piece>();         // 겨눈 전각의 조각 (재사용)
        private readonly List<Piece> _roof = new List<Piece>();         // 이어진 지붕 (재사용)
        private readonly List<Piece> _touching = new List<Piece>();     // 맞닿은 조각 (재사용)

        // Build 동안만 쓴다
        private PalaceYardPlan _plan;       // 두를 네모
        private List<Piece> _output;        // 만든 조각

        /// <summary>겨눈 전각을 감싸는 네모</summary>
        private struct Hall
        {
            public double X;            // 중심 X (월드)
            public double Y;            // 중심 Y (월드)
            public float Yaw;           // 방향 (라디안)
            public float HalfX;         // 회전 전 가로 절반 (m)
            public float HalfY;         // 회전 전 세로 절반 (m)
            public float GroundZ;       // 선 땅의 높이 (월드)
        }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        /// <param name="placer">부재 놓기</param>
        /// <param name="roofPlanner">궁 지붕 짜기</param>
        /// <param name="heightQuery">월드 (x, y) 의 지형 높이. 없으면 null 을 돌려준다</param>
        public PalaceYardPlanner(StructureStore store, PiecePlacer placer, PalaceRoofPlanner roofPlanner, Func<float, float, float?> heightQuery)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _placer = placer ?? throw new ArgumentNullException(nameof(placer));
            _roofPlanner = roofPlanner ?? throw new ArgumentNullException(nameof(roofPlanner));
            _heightQuery = heightQuery ?? throw new ArgumentNullException(nameof(heightQuery));
        }

        /// <summary>
        /// 두를 네모를 정한다. 크기는 전각을 넣을 수 있게 저절로 커진다.
        /// </summary>
        /// <param name="target">겨눈 조각. 없으면 null</param>
        /// <param name="building">겨눈 건물. 없으면 null</param>
        /// <param name="viewerX">보는 사람 X (월드). 이쪽이 앞이다</param>
        /// <param name="viewerY">보는 사람 Y (월드)</param>
        /// <param name="aimX">빈 땅일 때 네모의 앞 변이 놓일 곳 X (월드)</param>
        /// <param name="aimY">빈 땅일 때 네모의 앞 변이 놓일 곳 Y (월드)</param>
        /// <param name="countX">바라는 가로 (칸)</param>
        /// <param name="countY">바라는 앞뒤 (칸)</param>
        public PalaceYardPlan Aim(PalaceYardForm form, Piece target, Building building, double viewerX, double viewerY, double aimX, double aimY, int countX, int countY)
        {
            int most = form == PalaceYardForm.Corridor ? MAX_CORRIDOR : MAX_FENCE;
            bool isGreat = form == PalaceYardForm.GreatFence;
            if (isGreat) countX = Math.Max(countX, MIN_GREAT_WIDTH);
            bool hasHall = TryFindHall(target, building, out Hall hall);
            if (form == PalaceYardForm.GreatGate) return AimGreatGate(hasHall, hall, viewerX, viewerY, aimX, aimY);
            if (!hasHall)
            {
                // 빈 땅. 보는 사람을 마주 보게 두고 15도마다 맞춘다
                countX = FitWidth(countX, most);
                countY = FitDepth(countY, most);
                double step = YAW_STEP * Math.PI / 180.0, forward = Math.Atan2(aimY - viewerY, aimX - viewerX);
                double yaw = Math.Round((forward - Math.PI * 0.5) / step) * step, half = countX * KAN * 0.5;
                return new PalaceYardPlan(form, aimX - Math.Cos(yaw) * half, aimY - Math.Sin(yaw) * half, (float)yaw, countX, countY, null);
            }

            int wall = form == PalaceYardForm.Corridor ? CORRIDOR : 0;
            int quarter = FindFront(hall, viewerX, viewerY);
            float halfX = quarter % 2 == 0 ? hall.HalfX : hall.HalfY, halfY = quarter % 2 == 0 ? hall.HalfY : hall.HalfX;
            countX = FitWidth(Math.Max(countX, (int)Math.Ceiling((halfX + SIDE_GAP) * 2.0f / KAN) + wall * 2), most);
            countY = FitDepth(Math.Max(countY, (int)Math.Ceiling((halfY * 2.0f + SIDE_GAP + (isGreat ? GREAT_FRONT_GAP : FRONT_GAP)) / KAN) + wall * 2), most);

            // 전각의 뒤는 최소만 비우고 나머지는 모두 앞마당이 된다
            float turned = (float)Math.IEEERemainder(hall.Yaw + quarter * Math.PI * 0.5, Math.PI * 2.0);
            double back = halfY + SIDE_GAP + wall * KAN, left = -countX * KAN * 0.5, front = back - countY * KAN;
            double cos = Math.Cos(turned), sin = Math.Sin(turned);
            return new PalaceYardPlan(form, hall.X + left * cos - front * sin, hall.Y + left * sin + front * cos, turned, countX, countY, hall.GroundZ);
        }

        /// <summary>
        /// 조각을 모두 짠다.
        /// </summary>
        /// <param name="groundZ">고른 땅의 높이 (월드). 세 칸 문을 낸 궁담은 쓰지 않는다</param>
        /// <param name="output">만든 조각. 비우고 채운다</param>
        /// <returns>만들 수 없는 까닭. 만들었으면 null</returns>
        public string Build(PalaceYardPlan plan, float groundZ, List<Piece> output)
        {
            _plan = plan;
            _output = output;
            output.Clear();
            string problem = plan.Form == PalaceYardForm.Corridor ? BuildCorridor(groundZ + KoreaPieces.Platform.Rise)
                : plan.Form == PalaceYardForm.GreatGate ? null : BuildFence();
            if (problem == null && plan.HasGreatGate) problem = BuildGreatGate(plan.GateStart, groundZ);
            _plan = null;
            _output = null;
            return problem;
        }

        /// <summary>만든 조각 가운데 이미 있는 것과 겹치는 것이 있으면 그 까닭</summary>
        public string FindConflict(List<Piece> pieces)
        {
            for (int i = 0; i < pieces.Count; i++)
            {
                string conflict = _placer.FindConflict(pieces[i]);
                if (conflict != null) return conflict;
            }
            return null;
        }

        /// <summary>
        /// 조각 하나에서 이어진 회랑이나 궁담을 문까지 모두 모은다. 회랑이나 궁담이 아니면 비어 있다.
        /// </summary>
        /// <param name="start">회랑의 아무 조각이나 궁담</param>
        /// <param name="output">비우고 채운다</param>
        public void Collect(Piece start, List<Piece> output)
        {
            output.Clear();
            if (start == null) return;

            HashSet<Piece> found = new HashSet<Piece>();
            List<Piece> queue = new List<Piece>();
            if (IsFence(start.Kind) || PalaceFortPieces.IsFort(start.Kind)) AddFound(start, found, queue);
            else if (!CollectRoofed(start, found, queue)) return;

            // 담과 궁문의 돌은 맞닿은 것을 따라가고, 거기에 닿은 문과 문루는 지붕 밑을 통째로 더한다
            bool isYard = false;
            for (int i = 0; i < queue.Count; i++)
            {
                Piece piece = queue[i];
                bool isStone = IsFence(piece.Kind) || PalaceFortPieces.IsFort(piece.Kind);
                isYard |= isStone || piece.Kind == PalaceYardPieces.Valley;
                FindTouching(piece, _touching);
                foreach (Piece other in _touching)
                {
                    if (found.Contains(other)) continue;
                    if (IsFence(other.Kind) || PalaceFortPieces.IsFort(other.Kind)) AddFound(other, found, queue);
                    else if (isStone && (other.Kind.IsCarrier && KoreaPieces.IsPalace(other.Kind) || other.Kind == KoreaPieces.Platform)) CollectRoofed(other, found, queue);      // 문의 기둥과 벽, 문루의 기단
                    else if (isStone && IsInPassage(piece, other)) AddFound(other, found, queue);
                }
            }
            if (isYard) output.AddRange(found);
        }

        // ── 네모 정하기 ──────────────────────────────────────────────

        /// <summary>겨눈 것이 궁의 전각이면 이어진 조각을 모두 감싸는 네모를 구한다.</summary>
        private bool TryFindHall(Piece target, Building building, out Hall hall)
        {
            hall = new Hall();
            if (building != null)
            {
                Footprint area = Footprint.Of(building, _store.ZoneSize);
                hall = new Hall { X = area.X, Y = area.Y, Yaw = area.Yaw, HalfX = area.HalfX, HalfY = area.HalfY, GroundZ = building.BaseZ };
                return true;
            }
            if (target == null || !IsHallPiece(target.Kind)) return false;

            const int MAX_PIECES = 4000;    // 이보다 많으면 그만둔다
            HashSet<Piece> visited = new HashSet<Piece> { target };
            _hall.Clear();
            _hall.Add(target);
            double cos = Math.Cos(target.Yaw), sin = Math.Sin(target.Yaw), originX = GetX(target), originY = GetY(target);
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            float ground = float.MaxValue, lowest = float.MaxValue;
            for (int i = 0; i < _hall.Count && _hall.Count < MAX_PIECES; i++)
            {
                Piece piece = _hall[i];
                Footprint area = Footprint.Of(piece, _store.ZoneSize);
                double dx = area.X - originX, dy = area.Y - originY, x = dx * cos + dy * sin, y = -dx * sin + dy * cos;
                new Footprint(x, y, piece.Width, piece.Depth, piece.Yaw - target.Yaw).GetExtent(out float extentX, out float extentY);
                minX = Math.Min(minX, x - extentX);
                maxX = Math.Max(maxX, x + extentX);
                minY = Math.Min(minY, y - extentY);
                maxY = Math.Max(maxY, y + extentY);
                lowest = Math.Min(lowest, piece.TopZ - piece.Rise);
                if (piece.IsGrounded) ground = Math.Min(ground, piece.TopZ - piece.Rise);

                FindTouching(piece, _near);
                for (int k = 0; k < _near.Count; k++)
                    if (IsHallPiece(_near[k].Kind) && visited.Add(_near[k])) _hall.Add(_near[k]);
            }

            double middleX = (minX + maxX) * 0.5, middleY = (minY + maxY) * 0.5;
            hall = new Hall
            {
                X = originX + middleX * cos - middleY * sin,
                Y = originY + middleX * sin + middleY * cos,
                Yaw = target.Yaw,
                HalfX = (float)(maxX - minX) * 0.5f,
                HalfY = (float)(maxY - minY) * 0.5f,
                GroundZ = ground < float.MaxValue ? ground : lowest
            };
            _hall.Clear();
            return true;
        }

        /// <summary>전각을 이루는 부재인가. 마당의 것(박석, 어계, 담)과 궁문의 돌은 뺀다</summary>
        private static bool IsHallPiece(PieceKind kind)
        {
            return !kind.IsFence && !PalaceFortPieces.IsFort(kind) && (KoreaPieces.IsPalace(kind) || kind == KoreaPieces.Platform);
        }

        /// <summary>전각의 네 변 가운데 보는 사람 쪽을 찾는다. 그 변이 -y 가 되도록 돌리는 횟수</summary>
        private static int FindFront(Hall hall, double viewerX, double viewerY)
        {
            double dx = viewerX - hall.X, dy = viewerY - hall.Y;
            double x = (dx * Math.Cos(hall.Yaw) + dy * Math.Sin(hall.Yaw)) / hall.HalfX, y = (-dx * Math.Sin(hall.Yaw) + dy * Math.Cos(hall.Yaw)) / hall.HalfY;
            return Math.Abs(y) >= Math.Abs(x) ? (y < 0.0 ? 0 : 2) : x > 0.0 ? 1 : 3;
        }

        /// <summary>문이 가운데에 오는 가로 (칸). 기둥은 두 칸마다 선다</summary>
        private static int FitWidth(int count, int most)
        {
            int bays = (count + 1) / 2;
            if (bays % 2 == 0) bays++;
            return Math.Max(MIN_WIDTH, Math.Min(most, bays * 2));
        }

        private static int FitDepth(int count, int most)
        {
            return Math.Max(MIN_DEPTH, Math.Min(most, (count + 1) / 2 * 2));
        }

        // ── 회랑 ─────────────────────────────────────────────────────

        /// <summary>회랑과 문을 짠다.</summary>
        /// <param name="floorZ">기단의 윗면 (월드)</param>
        private string BuildCorridor(float floorZ)
        {
            const int EDGE = CORRIDOR;      // 기단은 기둥 줄의 양쪽으로 반 칸씩 나온다
            for (int y = 0; y <= _plan.CountY; y++)
                for (int x = 0; x <= _plan.CountX; x++)
                {
                    int inward = Math.Min(Math.Min(x, _plan.CountX - x), Math.Min(y, _plan.CountY - y));
                    if (inward <= EDGE && !AddFloor(x, y, floorZ)) return "지형 높이가 없음";
                }

            float wallTop = floorZ + KoreaPieces.PalaceColumn.Rise, top = wallTop + KoreaPieces.IkgongStrip.Rise;
            for (int k = 0; k < 4; k++) BuildCorridorSide(k, wallTop, top);

            BuildGate(_plan.GateStart, 0, true, floorZ);
            return null;
        }

        /// <summary>회랑의 한 변. 모퉁이의 것은 왼쪽 끝의 것만 맡는다</summary>
        private void BuildCorridorSide(int k, float wallTop, float top)
        {
            int count = _plan.GetCount(k);
            int gate0 = k == 0 ? _plan.GateStart : int.MaxValue, gate1 = k == 0 ? gate0 + GATE_COUNT : int.MaxValue;     // 문이 차지하는 칸
            int door = k == 0 ? int.MinValue : count / 4 * 2;                                                            // 드나드는 문의 왼쪽 끝
            float level = top + PalaceRoofPieces.GetTop(0), ridge = level + PalaceRoofPieces.Ridge.Rise;

            for (int i = 0; i < count; i += 2)
                if (i < gate0 || i > gate1) AddSide(KoreaPieces.PalaceColumn, k, i, 0, wallTop, k);
            for (int i = CORRIDOR; i < count - CORRIDOR; i += 2)
                if (i < gate0 || i > gate1) AddSide(KoreaPieces.PalaceColumn, k, i, CORRIDOR, wallTop, k);
            if (k > 0 && door < count - 1) AddSide(KoreaPieces.PalaceGate, k, door + 1, 0, wallTop, k);

            for (int i = 0; i < count; i++)
            {
                if (i >= gate0 && i < gate1) continue;

                float at = i + 0.5f;
                bool isInner = i >= CORRIDOR && i < count - CORRIDOR;
                if (i < door || i > door + 1) AddSide(KoreaPieces.PalaceWall, k, at, 0, wallTop, k);
                AddSide(KoreaPieces.IkgongStrip, k, at, 0, top, k);
                if (isInner) AddSide(KoreaPieces.IkgongStrip, k, at, CORRIDOR, top, k);

                // 지붕. 바깥면은 귀처마로 꺾이고 안쪽 면은 회첨으로 꺾인다
                if (i == 0) AddSide(PalaceRoofPieces.Corners[0], k, at, 0.5f, level, k);
                else if (i < count - 1) AddSide(i == 1 ? PalaceRoofPieces.EaveStart : i == count - 2 ? PalaceRoofPieces.EaveEnd : PalaceRoofPieces.Eave, k, at, 0.5f, level, k);
                if (i == 1) AddSide(PalaceYardPieces.Valley, k, at, 1.5f, level, k + 2);
                else if (isInner)
                    AddSide(i == CORRIDOR ? PalaceYardPieces.ValleyEnd : i == count - CORRIDOR - 1 ? PalaceYardPieces.ValleyStart : PalaceRoofPieces.Eave, k, at, 1.5f, level, k + 2);
                if (i > 0 && i < count - 1) AddSide(PalaceRoofPieces.Ridge, k, at, 1.0f, ridge, k);
            }
        }

        /// <summary>
        /// 세 칸 문을 앞 변에 짠다: 앞뒤는 기둥만 서고 가운데 줄에 궁판문이 셋 있다. 다포를 얹은 맞배지붕이다.
        /// </summary>
        /// <param name="along">왼쪽 끝 (칸)</param>
        /// <param name="inward">앞 기둥 줄 (칸)</param>
        /// <param name="isOpenInside">문 안쪽의 옆을 회랑으로 열어 두는가</param>
        /// <param name="floorZ">기단의 윗면 (월드)</param>
        private void BuildGate(int along, int inward, bool isOpenInside, float floorZ)
        {
            float wallTop = floorZ + KoreaPieces.PalaceColumn.Rise, headTop = wallTop + KoreaPieces.PalaceColumnTop.Rise, top = headTop + KoreaPieces.BracketStrip.Rise;
            for (int i = 0; i <= GATE_COUNT; i += 2)
                for (int row = 0; row <= 2; row++)
                {
                    AddSide(KoreaPieces.PalaceColumn, 0, along + i, inward + row, wallTop, 0);
                    AddSide(KoreaPieces.PalaceColumnTop, 0, along + i, inward + row, headTop, 0);
                    if (row != 1) AddSide(KoreaPieces.BracketHead, 0, along + i, inward + row, top, 0);
                }
            for (int i = 0; i < GATE_COUNT; i++)
            {
                if (i % 2 == 0) AddSide(KoreaPieces.PalaceGate, 0, along + i + 1, inward + 1, wallTop, 0);
                AddSide(KoreaPieces.PalaceTransom, 0, along + i + 0.5f, inward + 1, headTop, 0);
                for (int row = 0; row <= 2; row += 2) AddSide(KoreaPieces.BracketStrip, 0, along + i + 0.5f, inward + row, top, 0);
            }
            for (int side = 0; side < 2; side++)
                for (int row = 0; row < 2; row++)
                {
                    int x = along + side * GATE_COUNT;
                    if (row == 0 || !isOpenInside) AddSide(KoreaPieces.PalaceWall, 0, x, inward + row + 0.5f, wallTop, 1);
                    AddSide(KoreaPieces.PalaceTransom, 0, x, inward + row + 0.5f, headTop, 1);
                    AddSide(KoreaPieces.BracketStrip, 0, x, inward + row + 0.5f, top, 1);
                }

            _plan.ToWorld(along, inward, out double originX, out double originY);
            _roofPlanner.AppendRoof(PalaceRoofForm.Matbae, originX, originY, _plan.Yaw, GATE_COUNT, 2, top, _output);
        }

        // ── 궁담 ─────────────────────────────────────────────────────

        /// <summary>궁담과 문을 짠다. 담은 조각마다 땅을 따르고, 문은 그 자리에서 가장 높은 땅에 맞춘다.</summary>
        private string BuildFence()
        {
            const string NO_GROUND = "지형 높이가 없음. 더 작게 두르거나 가까이 간다";
            int gate0 = _plan.GateStart, gate1 = gate0 + _plan.GateCount;
            for (int k = 0; k < 4; k++)
            {
                int count = _plan.GetCount(k);
                if (!AddGrounded(PalaceYardPieces.FencePost, k, 0)) return NO_GROUND;
                for (int i = 0; i < count; i++)
                    if ((k > 0 || i < gate0 || i >= gate1) && !AddGrounded(PalaceYardPieces.Fence, k, i + 0.5f)) return NO_GROUND;
            }

            if (_plan.HasGreatGate) return null;

            float highest = float.MinValue;
            for (int y = -1; y <= 1; y++)
                for (int x = gate0; x <= gate1; x++)
                {
                    _plan.ToWorld(x, y, out double worldX, out double worldY);
                    float? height = _heightQuery((float)worldX, (float)worldY);
                    if (!height.HasValue) return NO_GROUND;
                    highest = Math.Max(highest, height.Value);
                }
            float floorZ = highest + KoreaPieces.Platform.Rise;
            for (int y = -1; y <= 1; y++)
                for (int x = gate0; x <= gate1; x++)
                    if (!AddFloor(x, y, floorZ)) return NO_GROUND;
            BuildGate(gate0, -1, false, floorZ);
            return null;
        }

        /// <summary>변을 따라 at 인 자리의 땅에 담 하나를 세운다. 지형 높이가 없으면 false</summary>
        private bool AddGrounded(PieceKind kind, int k, float at)
        {
            _plan.GetSidePoint(k, at, 0.0, out double x, out double y);
            _plan.ToWorld(x, y, out double worldX, out double worldY);
            float? ground = _heightQuery((float)worldX, (float)worldY);
            if (!ground.HasValue || !_placer.TryCreate(kind, worldX, worldY, GetYaw(k), ground.Value, 0.0f, false, out Piece piece)) return false;
            _output.Add(piece);
            return true;
        }

        // ── 조각 ─────────────────────────────────────────────────────

        /// <summary>기단 한 장을 깐다. 기초는 그 자리의 가장 낮은 땅까지 내려간다. 지형 높이가 없으면 false</summary>
        private bool AddFloor(double x, double y, float topZ)
        {
            _plan.ToWorld(x, y, out double worldX, out double worldY);
            if (!_placer.ProbeGround(KoreaPieces.Platform, worldX, worldY, _plan.Yaw, out float lowest, out _)) return false;
            Add(KoreaPieces.Platform, x, y, topZ, Math.Min(topZ - KoreaPieces.Platform.Thickness, lowest) - FOUNDATION, 0, true);
            return true;
        }

        /// <summary>k 번째 변을 따라 along, 안으로 inward 인 자리에 조각을 더한다</summary>
        private void AddSide(PieceKind kind, int k, float along, float inward, float topZ, int quarter)
        {
            _plan.GetSidePoint(k, along, inward, out double x, out double y);
            Add(kind, x, y, topZ, topZ - kind.Thickness, quarter, false);
        }

        private void Add(PieceKind kind, double x, double y, float topZ, float bottomZ, int quarter, bool isGrounded)
        {
            _plan.ToWorld(x, y, out double worldX, out double worldY);
            int zoneX = _store.ToZone(worldX), zoneY = _store.ToZone(worldY);
            _output.Add(new Piece(kind, zoneX, zoneY, (float)(worldX - zoneX * (double)_store.ZoneSize), (float)(worldY - zoneY * (double)_store.ZoneSize),
                topZ, bottomZ, GetYaw(quarter), isGrounded));
        }

        private float GetYaw(int quarter)
        {
            return (float)Math.IEEERemainder(_plan.Yaw + quarter * Math.PI * 0.5, Math.PI * 2.0);
        }

        // ── 모으기 ───────────────────────────────────────────────────

        private static bool IsFence(PieceKind kind)
        {
            return kind == PalaceYardPieces.Fence || kind == PalaceYardPieces.FencePost;
        }

        private static void AddFound(Piece piece, HashSet<Piece> found, List<Piece> queue)
        {
            if (found.Add(piece)) queue.Add(piece);
        }

        /// <summary>홍예 밑에 깐 박석인가</summary>
        private bool IsInPassage(Piece arch, Piece other)
        {
            if (arch.Kind.OpeningWidth <= 0.0f || other.Kind != PalaceTerracePieces.RoughPaving) return false;
            _store.ToPieceSpace(arch, (float)GetX(other), (float)GetY(other), out float x, out float y);
            return Math.Abs(x) < arch.Width * 0.5f && Math.Abs(y) < arch.Depth * 0.5f;
        }

        /// <summary>조각의 위를 덮은 지붕과, 이어진 지붕 밑의 조각을 모두 모은다. 지붕이 없으면 false</summary>
        private bool CollectRoofed(Piece start, HashSet<Piece> found, List<Piece> queue)
        {
            Piece band = start.Kind.RoofForm == RoofForm.Band ? start : null;
            if (band == null)
            {
                Footprint area = Footprint.Of(start, _store.ZoneSize);
                area.GetExtent(out float extentX, out float extentY);
                _store.CollectNear(area.X, area.Y, extentX, extentY, _near);
                band = _near.Find(piece => piece.Kind.RoofForm == RoofForm.Band && piece.TopZ > start.TopZ && area.IsOverlapping(Footprint.Of(piece, _store.ZoneSize), -TOUCH));
            }
            if (band == null) return false;

            _roofPlanner.CollectRoof(band, _roof);
            foreach (Piece roof in _roof)
            {
                AddFound(roof, found, queue);
                if (!(roof.Kind.Volume is PalaceRoofPatch)) continue;

                // 지붕 조각의 밑에 가운데가 있는 것
                _store.CollectNear(GetX(roof), GetY(roof), KAN, KAN, _near);
                foreach (Piece other in _near)
                {
                    if (!IsHallPiece(other.Kind) || other.Kind.Role == PieceRole.Roof || other.TopZ > roof.TopZ) continue;
                    _store.ToPieceSpace(roof, (float)GetX(other), (float)GetY(other), out float x, out float y);
                    if (Math.Abs(x) <= KAN * 0.5f + TOUCH && Math.Abs(y) <= KAN * 0.5f + TOUCH) AddFound(other, found, queue);
                }
            }
            return true;
        }

        /// <summary>자리와 높이가 맞닿은 조각을 모두 찾는다</summary>
        private void FindTouching(Piece piece, List<Piece> output)
        {
            Footprint area = Footprint.Of(piece, _store.ZoneSize);
            area.GetExtent(out float extentX, out float extentY);
            _store.CollectNear(area.X, area.Y, extentX + TOUCH, extentY + TOUCH, output);
            output.RemoveAll(other => other == piece || other.BottomZ > piece.TopZ + TOUCH || piece.BottomZ > other.TopZ + TOUCH
                || !area.IsOverlapping(Footprint.Of(other, _store.ZoneSize), -TOUCH));
        }

        private double GetX(Piece piece) => piece.ZoneX * (double)_store.ZoneSize + piece.LocalX;

        private double GetY(Piece piece) => piece.ZoneY * (double)_store.ZoneSize + piece.LocalY;
    }
}
