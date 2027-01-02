using OpenGL;
using Structures;
using System;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>
    /// # 궁 지붕 짜기 (PalaceRoofPlanner)
    /// 공포(없으면 벽과 기둥)가 이루는 네모를 찾아, 그 위에 지붕의 조각을 모두 짜 맞춘다. 놓는 것은 부르는 쪽이 한다
    ///
    /// ## 순서 (`TryPlan`)
    /// 1. 겨눈 조각에서 위로 올라가 가장 높은 받침을 찾는다
    /// 2. 같은 높이로 이어진 받침을 모두 모아 네모를 구한다. 한 변은 2.4 m 의 배수, 앞뒤는 4.8 m 의 배수여야 한다
    /// 3. 변마다 받침이 빠진 곳이 없는지 본다
    /// 4. 밖에서 안으로 2.4 m 띠를 한 겹씩 두르고, 합각과 용마루를 얹는다
    ///
    /// ## 모양
    /// | 모양 | 앞뒤 (m) | 짜는 법 |
    /// |---|---|---|
    /// | 팔작 | 9.6 ~ 19.2 | 처마띠만 네 귀를 돌리고, 그 위는 앞뒤 띠와 합각 |
    /// | 우진각 | 4.8 ~ 19.2 | 끝까지 네 귀를 돌린다 |
    /// | 맞배 | 4.8, 9.6 | 앞뒤 띠와 박공 |
    /// | 이층 | 9.6 ~ 19.2 | 처마띠를 두르고 2.4 m 안쪽에 교창, 기둥, 다포를 올린 뒤 팔작(작으면 우진각) |
    ///
    /// ---
    /// > 놓은 조각은 낱개로 저장된다. 하나를 찍어 이어진 지붕을 모두 찾을 수 있다 (`CollectRoof`)
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class PalaceRoofPlanner
    {
        private const float KAN = KoreaPieces.KAN;      // 한 칸 (m)
        private const float LEVEL = 0.06f;              // 이 안의 높이 차이는 같은 높이로 본다 (m)
        private const float TOUCH = 0.06f;              // 이만큼 떨어져 있어도 이어진 것으로 본다 (m)
        private const float GRID_SLACK = 0.2f;          // 네모의 크기가 2.4 m 의 배수에서 벗어나도 되는 길이 (m)
        private const float GAP_REACH = 0.3f;           // 변의 한 자리에서 받침을 찾는 거리 (m)
        internal const float UPPER_RISE = 4.2f;         // 아래층 공포의 윗면에서 위층 공포의 윗면까지의 높이 (m). 아래층 지붕 1.2, 교창 1.8, 다포 1.2
        private const float CORRIDOR = 2.0f;           // 회랑의 폭 (칸)
        private const int MAX_BAYS = 20;                // 용마루 방향의 칸의 최대 수 (48 m)

        private readonly StructureStore _store;                         // 구조물 저장소
        private readonly PiecePlacer _placer;                           // 겹치는 것 찾기
        private readonly List<Piece> _near = new List<Piece>();         // 둘레의 조각 (재사용)
        private readonly List<Piece> _carriers = new List<Piece>();     // 같은 높이로 이어진 받침 (재사용)

        // 짜는 중인 네모. 원점은 왼쪽 앞 모퉁이이고 x 가 용마루 방향이다
        private PalaceRoofPlan _plan;       // 만드는 중인 지붕
        private double _originX;            // 원점 X (월드)
        private double _originY;            // 원점 Y (월드)
        private double _cos;                // 방향의 코사인
        private double _sin;                // 방향의 사인
        private float _yaw;                 // 방향 (라디안)

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        /// <param name="placer">부재 놓기. 겹치는 조각과 건물을 찾는 데 쓴다</param>
        public PalaceRoofPlanner(StructureStore store, PiecePlacer placer)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _placer = placer ?? throw new ArgumentNullException(nameof(placer));
        }

        /// <summary>
        /// 겨눈 조각이 속한 네모 위에 지붕을 짠다.
        /// </summary>
        /// <param name="form">모양</param>
        /// <param name="start">네모를 이루는 아무 기둥, 벽, 공포</param>
        /// <param name="plan">놓을 지붕. 네모를 찾았으면 놓을 수 없어도 윤곽은 담긴다. 찾지 못했으면 null</param>
        /// <param name="problem">놓을 수 없는 까닭. 놓을 수 있으면 null</param>
        /// <returns>놓을 수 있으면 true</returns>
        public bool TryPlan(PalaceRoofForm form, Piece start, out PalaceRoofPlan plan, out string problem)
        {
            plan = null;
            if (start == null || !start.Kind.IsCarrier)
            {
                problem = "기둥이나 벽, 공포를 겨눠야 한다";
                return false;
            }

            Piece top = ClimbToTop(start);
            CollectLevel(top);
            if (!TryFindRect(out int baysX, out int baysY, out problem)) return false;

            float support = top.TopZ;
            plan = _plan = new PalaceRoofPlan { Width = baysX * KAN, Depth = baysY * KAN };
            problem = CheckSize(form, baysX, baysY) ?? CheckSupports(baysX, baysY, form == PalaceRoofForm.Matbae);
            if (problem == null)
            {
                if (form == PalaceRoofForm.TwoStory) BuildTwoStory(baysX, baysY, support, (x, y) => FindFloor(x, y, start));
                else BuildRoof(form, 0, 0, baysX, baysY, support);
                problem = FindConflict();
            }
            AddOutline(0, 0, baysX, baysY, support, form);
            return problem == null;
        }

        /// <summary>
        /// 아직 짓지 않은 네모 위에 얹을 지붕의 조각을 더한다. 받침이 있는지 보지 않는다 (`PalaceYardPlanner` 의 문)
        /// </summary>
        /// <param name="originX">왼쪽 앞 모퉁이의 기둥 X (월드)</param>
        /// <param name="originY">왼쪽 앞 모퉁이의 기둥 Y (월드)</param>
        /// <param name="yaw">용마루의 방향 (라디안)</param>
        /// <param name="support">공포의 윗면 (월드)</param>
        /// <param name="innerFloorZ">이층의 안기둥이 서는 바닥 (월드). 이층이 아니면 쓰지 않는다</param>
        internal void AppendRoof(PalaceRoofForm form, double originX, double originY, float yaw, int baysX, int baysY, float support, List<Piece> output, float innerFloorZ = 0.0f)
        {
            _plan = new PalaceRoofPlan();
            SetFrame(originX, originY, yaw);
            if (form == PalaceRoofForm.TwoStory) BuildTwoStory(baysX, baysY, support, (x, y) => innerFloorZ);
            else BuildRoof(form, 0, 0, baysX, baysY, support);
            output.AddRange(_plan.Pieces);
        }

        /// <summary>
        /// 겨눈 조각이 속한 전각의 치수를 잰다. 이층이면 위층에서 재기 시작해도 아래층의 네모를 찾는다
        /// </summary>
        /// <param name="start">전각을 이루는 아무 기둥, 벽, 공포</param>
        /// <param name="viewerX">보는 사람 X (월드). 전각의 가운데에서 보는 사람 쪽이 앞이 된다</param>
        /// <param name="viewerY">보는 사람 Y (월드)</param>
        /// <param name="problem">찾지 못한 까닭. 찾았으면 null</param>
        public PalaceHall TryFindHall(Piece start, double viewerX, double viewerY, out string problem)
        {
            if (start == null || !start.Kind.IsCarrier)
            {
                problem = "기둥이나 벽, 공포를 겨눠야 한다";
                return null;
            }
            Piece top = ClimbToTop(start);
            CollectLevel(top);
            if (!TryFindRect(out int baysX, out int baysY, out problem)) return null;

            float support = top.TopZ;
            if ((baysY > CORRIDOR && HasRing(CORRIDOR, support)) || HasRing(-CORRIDOR, support))
            {
                problem = "마당을 두른 회랑이다. 전각을 겨눠야 한다";
                return null;
            }
            bool isUpper = HasRing(-1.0f, support - UPPER_RISE);
            if (isUpper)
            {
                ToWorld(-KAN, -KAN, out double x, out double y);
                SetFrame(x, y, _yaw);
                baysX += 2;
                baysY += 2;
                support -= UPPER_RISE;
            }
            else isUpper = HasRing(1.0f, support + UPPER_RISE);

            float floor = FindFloor(0.5f, 0.5f, top);
            ToFrame(viewerX, viewerY, out _, out double viewer);
            bool isTurned = viewer > baysY * KAN * 0.5;      // 보는 사람이 뒤에 있으면 반 바퀴 돌린다
            ToWorld(isTurned ? baysX * KAN : 0.0, isTurned ? baysY * KAN : 0.0, out double originX, out double originY);
            float yaw = (float)Math.IEEERemainder(isTurned ? _yaw + Math.PI : _yaw, Math.PI * 2.0);
            return new PalaceHall(new PalaceYardPlan(PalaceYardForm.Corridor, originX, originY, yaw, baysX, baysY, null), floor, support, isUpper ? support + UPPER_RISE : (float?)null);
        }

        /// <summary>둘레에서 가장 가까운 받침. 없으면 null</summary>
        /// <param name="x">찾는 자리 X (월드)</param>
        /// <param name="y">찾는 자리 Y (월드)</param>
        /// <param name="reach">찾는 거리 (m)</param>
        public Piece FindCarrier(double x, double y, float reach)
        {
            _store.CollectNear(x, y, reach, reach, _near);
            Piece best = null;
            double nearest = reach * (double)reach;
            for (int i = 0; i < _near.Count; i++)
            {
                if (!_near[i].Kind.IsCarrier) continue;
                double dx = GetX(_near[i]) - x, dy = GetY(_near[i]) - y, distance = dx * dx + dy * dy;
                if (distance >= nearest) continue;
                nearest = distance;
                best = _near[i];
            }
            return best;
        }

        /// <summary>조각 하나에서 이어진 궁 지붕의 조각을 모두 모은다. 반자와 대들보도 따라온다. 그것을 겨눴으면 그것만 모은다. 궁 지붕이 아니면 비어 있다</summary>
        public void CollectRoof(Piece start, List<Piece> output)
        {
            output.Clear();
            if (start == null || start.Kind.RoofForm != RoofForm.Band) return;
            bool isInterior = PalaceInteriorPieces.IsInterior(start.Kind);
            CollectTouching(start, output, (a, b) => b.Kind.RoofForm == RoofForm.Band && (!isInterior || PalaceInteriorPieces.IsInterior(b.Kind)) && a.BottomZ <= b.TopZ + TOUCH && b.BottomZ <= a.TopZ + TOUCH);
        }

        /// <summary>바로 위에 얹힌 받침을 따라 끝까지 올라간다</summary>
        private Piece ClimbToTop(Piece start)
        {
            Piece current = start;
            for (bool isFound = true; isFound;)
            {
                isFound = false;
                Footprint area = Footprint.Of(current, _store.ZoneSize);
                area.GetExtent(out float extentX, out float extentY);
                _store.CollectNear(area.X, area.Y, extentX, extentY, _near);
                for (int i = 0; i < _near.Count; i++)
                {
                    Piece other = _near[i];
                    if (!other.Kind.IsCarrier || other.TopZ <= current.TopZ + LEVEL || Math.Abs(other.BottomZ - current.TopZ) > LEVEL) continue;
                    if (!area.IsOverlapping(Footprint.Of(other, _store.ZoneSize), 0.01f)) continue;
                    current = other;
                    isFound = true;
                    break;
                }
            }
            return current;
        }

        /// <summary>윗면의 높이가 같고 서로 맞닿은 받침을 모두 모은다</summary>
        private void CollectLevel(Piece top)
        {
            CollectTouching(top, _carriers, (a, b) => b.Kind.IsCarrier && !b.Kind.IsFence && Math.Abs(b.TopZ - top.TopZ) <= LEVEL);
        }

        /// <summary>맞닿은 조각을 끝까지 따라가며 모은다</summary>
        /// <param name="isLinked">앞의 조각에서 뒤의 조각으로 이어지는가. 자리가 맞닿은 것만 묻는다</param>
        private void CollectTouching(Piece start, List<Piece> output, Func<Piece, Piece, bool> isLinked)
        {
            const int MAX_PIECES = 2000;    // 이보다 많으면 그만둔다
            HashSet<Piece> visited = new HashSet<Piece> { start };
            output.Clear();
            output.Add(start);
            for (int i = 0; i < output.Count && output.Count < MAX_PIECES; i++)
            {
                Footprint area = Footprint.Of(output[i], _store.ZoneSize);
                area.GetExtent(out float extentX, out float extentY);
                _store.CollectNear(area.X, area.Y, extentX + TOUCH, extentY + TOUCH, _near);
                for (int k = 0; k < _near.Count; k++)
                {
                    Piece other = _near[k];
                    if (visited.Contains(other) || !isLinked(output[i], other) || !area.IsOverlapping(Footprint.Of(other, _store.ZoneSize), -TOUCH)) continue;
                    visited.Add(other);
                    output.Add(other);
                }
            }
        }

        /// <summary>모은 받침의 중심선을 감싸는 네모를 구하고 원점과 방향을 정한다. 긴 쪽이 용마루이다</summary>
        private bool TryFindRect(out int baysX, out int baysY, out string problem)
        {
            baysX = baysY = 0;
            Piece wall = _carriers.Find(piece => piece.Kind.Role == PieceRole.Wall);
            if (wall == null)
            {
                problem = "공포나 벽이 이어져 있어야 한다";
                return false;
            }

            SetFrame(GetX(wall), GetY(wall), wall.Yaw);
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            for (int i = 0; i < _carriers.Count; i++)
            {
                Piece piece = _carriers[i];
                double reach = piece.Kind.Role == PieceRole.Wall ? piece.Width * 0.5 : 0.0;
                for (int side = -1; side <= 1; side += 2)
                {
                    ToFrame(GetX(piece) + Math.Cos(piece.Yaw) * reach * side, GetY(piece) + Math.Sin(piece.Yaw) * reach * side, out double x, out double y);
                    minX = Math.Min(minX, x);
                    maxX = Math.Max(maxX, x);
                    minY = Math.Min(minY, y);
                    maxY = Math.Max(maxY, y);
                }
            }

            double width = maxX - minX, depth = maxY - minY;
            baysX = (int)Math.Round(width / KAN);
            baysY = (int)Math.Round(depth / KAN);
            if (baysX < 1 || baysY < 1)
            {
                problem = "공포를 네모로 둘러야 한다";
                return false;
            }
            if (Math.Abs(width - baysX * KAN) > GRID_SLACK || Math.Abs(depth - baysY * KAN) > GRID_SLACK)
            {
                problem = $"네모의 크기({width:F1} x {depth:F1} m)가 2.4 m 의 배수가 아님";
                return false;
            }

            // 용마루가 긴 쪽으로 가게 한다
            double cornerX = baysX >= baysY ? minX : maxX;
            ToWorld(cornerX, minY, out double originX, out double originY);
            SetFrame(originX, originY, baysX >= baysY ? wall.Yaw : wall.Yaw + (float)(Math.PI * 0.5));
            if (baysX < baysY)
            {
                int bays = baysX;
                baysX = baysY;
                baysY = bays;
            }
            problem = null;
            return true;
        }

        /// <summary>이 모양을 얹을 수 있는 크기인가. 안 되면 까닭</summary>
        private static string CheckSize(PalaceRoofForm form, int baysX, int baysY)
        {
            string size = $"지금 {baysX * KAN:F1} x {baysY * KAN:F1} m";
            if (baysY % 2 != 0) return $"앞뒤가 4.8 m 의 배수여야 한다 ({size})";
            if (baysX > MAX_BAYS) return $"너무 길다 ({size})";

            int rings = baysY / 2;
            int fewest = form == PalaceRoofForm.Paljak || form == PalaceRoofForm.TwoStory ? 2 : 1;
            int most = form == PalaceRoofForm.Matbae ? PalaceRoofPieces.MAX_GABLE_RINGS : PalaceRoofPieces.MAX_RINGS;
            if (rings < fewest) return $"{PalaceRoofPlan.GetName(form)}은 앞뒤가 {fewest * 2 * KAN:F1} m 부터 된다. 우진각이나 맞배를 쓴다 ({size})";
            return rings > most ? $"{PalaceRoofPlan.GetName(form)}은 앞뒤가 {most * 2 * KAN:F1} m 까지 된다 ({size})" : null;
        }

        /// <summary>네모의 변마다 받침이 있는가. 빠진 곳이 있으면 까닭</summary>
        /// <param name="isFrontOnly">앞뒤 변만 보는가 (맞배)</param>
        private string CheckSupports(int baysX, int baysY, bool isFrontOnly)
        {
            int missing = 0;
            for (int i = 0; i < baysX; i++)
                for (int side = 0; side < 2; side++)
                    if (!IsSupported((i + 0.5f) * KAN, side * baysY * KAN)) missing++;
            for (int i = 0; i < baysY && !isFrontOnly; i++)
                for (int side = 0; side < 2; side++)
                    if (!IsSupported(side * baysX * KAN, (i + 0.5f) * KAN)) missing++;
            return missing == 0 ? null : $"공포나 벽이 빠진 곳이 {missing}칸 있음";
        }

        /// <summary>네모 안의 자리 둘레에 모은 받침이 있는가</summary>
        private bool IsSupported(float x, float y)
        {
            ToWorld(x, y, out double worldX, out double worldY);
            Footprint area = new Footprint(worldX, worldY, GAP_REACH, GAP_REACH, _yaw);
            return _carriers.Exists(piece => area.IsOverlapping(Footprint.Of(piece, _store.ZoneSize), 0.0f));
        }

        /// <summary>처마띠를 두르고, 한 칸 안쪽에 위층의 벽과 기둥, 다포, 지붕을 올린다</summary>
        /// <param name="floorQuery">네모의 자리(칸)에서 안기둥이 서는 바닥의 높이 (월드)</param>
        private void BuildTwoStory(int baysX, int baysY, float support, Func<float, float, float> floorQuery)
        {
            AddHipRing(0, 0, 0, baysX, baysY, support);

            int x0 = 1, y0 = 1, x1 = baysX - 1, y1 = baysY - 1;
            float floor = support + PalaceRoofPatch.GetProfile(KAN);
            float wallTop = floor + KoreaPieces.PalaceTransom.Rise, top = wallTop + KoreaPieces.BracketStrip.Rise;
            for (int k = 0; k < 4; k++)
            {
                int count = k % 2 == 0 ? x1 - x0 : y1 - y0;
                for (int i = 0; i < count; i++)
                {
                    GetSidePoint(k, x0, y0, x1, y1, i + 0.5f, 0.0f, out float x, out float y);
                    Add(KoreaPieces.PalaceTransom, x, y, wallTop, k);
                    Add(KoreaPieces.BracketStrip, x, y, top, k);
                }
                for (int i = 0; i < count; i += i == 0 ? 1 : 2)
                {
                    // 위층의 기둥과, 그것을 아래층 바닥까지 잇는 안기둥. 모퉁이 다음부터는 바깥 기둥과 줄을 맞춰 가운데 칸(어좌의 앞)을 비운다
                    GetSidePoint(k, x0, y0, x1, y1, i, 0.0f, out float x, out float y);
                    Add(KoreaPieces.PalaceColumnTop, x, y, wallTop, k);
                    Add(KoreaPieces.BracketHead, x, y, top, k);
                    float ground = floorQuery(x, y);
                    for (float z = floor; z > ground + LEVEL; z -= KAN) Add(PalaceRoofPieces.InnerColumn, x, y, z, k);
                }
            }
            BuildRoof(y1 - y0 >= 4 ? PalaceRoofForm.Paljak : PalaceRoofForm.Ujingak, x0, y0, x1, y1, top);
        }

        /// <summary>네모 하나에 지붕을 얹는다. 자리는 칸의 번호이다</summary>
        private void BuildRoof(PalaceRoofForm form, int x0, int y0, int x1, int y1, float support)
        {
            int rings = (y1 - y0) / 2;
            float top = support + PalaceRoofPieces.GetTop(rings - 1);
            float middle = (y0 + y1) * 0.5f;
            int ridge0 = x0, ridge1 = x1;       // 용마루가 놓이는 칸
            float end = 0.0f;                   // 취두를 용마루 끝에서 안으로 들이는 길이 (칸)

            if (form == PalaceRoofForm.Ujingak)
            {
                for (int ring = 0; ring < rings; ring++) AddHipRing(ring, x0, y0, x1, y1, support);
                ridge0 = x0 + rings;
                ridge1 = x1 - rings;
                end = 0.45f / KAN;
            }
            else
            {
                bool isHipped = form == PalaceRoofForm.Paljak;
                if (isHipped)
                {
                    AddHipRing(0, x0, y0, x1, y1, support);
                    ridge0 = x0 + 1;
                    ridge1 = x1 - 1;
                }
                for (int ring = isHipped ? 1 : 0; ring < rings; ring++)
                {
                    PieceKind left = isHipped ? PalaceRoofPieces.GableLefts[ring - 1] : PalaceRoofPieces.SideLefts[ring];
                    PieceKind right = isHipped ? PalaceRoofPieces.GableRights[ring - 1] : PalaceRoofPieces.SideRights[ring];
                    float level = support + PalaceRoofPieces.GetTop(ring);
                    for (int i = ridge0; i < ridge1; i++)
                    {
                        Add(PalaceRoofPieces.Strips[ring], i + 0.5f, y0 + ring + 0.5f, level, 0);
                        Add(PalaceRoofPieces.Strips[ring], i + 0.5f, y1 - ring - 0.5f, level, 2);
                    }
                    // 오른쪽 옆에서는 앞이 왼편, 왼쪽 옆에서는 뒤가 왼편이다
                    Add(left, ridge1, y0 + ring + 0.5f, level, 1);
                    Add(right, ridge1, y1 - ring - 0.5f, level, 1);
                    Add(left, ridge0, y1 - ring - 0.5f, level, 3);
                    Add(right, ridge0, y0 + ring + 0.5f, level, 3);
                }
                if (!isHipped) end = (PalaceRoofPieces.GABLE_VERGE - PalaceRoofPieces.SIDE_VERGE) / KAN;
            }

            _plan.TopZ = top + PalaceRoofPieces.RIDGE_HEIGHT;
            if (ridge1 <= ridge0)
            {
                Add(PalaceRoofPieces.Finial, (x0 + x1) * 0.5f, middle, top + PalaceRoofPieces.Finial.Rise, 0);
                return;
            }
            for (int i = ridge0; i < ridge1; i++) Add(PalaceRoofPieces.Ridge, i + 0.5f, middle, top + PalaceRoofPieces.Ridge.Rise, 0);
            Add(PalaceRoofPieces.RidgeEnd, ridge1 - end, middle, top + PalaceRoofPieces.RidgeEnd.Rise, 0);
            Add(PalaceRoofPieces.RidgeEnd, ridge0 + end, middle, top + PalaceRoofPieces.RidgeEnd.Rise, 2);
        }

        /// <summary>네 귀를 돌리는 띠 한 겹. ring 만큼 안쪽에 두른다</summary>
        private void AddHipRing(int ring, int x0, int y0, int x1, int y1, float support)
        {
            float level = support + PalaceRoofPieces.GetTop(ring);
            x0 += ring;
            y0 += ring;
            x1 -= ring;
            y1 -= ring;
            for (int k = 0; k < 4; k++)
            {
                int count = k % 2 == 0 ? x1 - x0 : y1 - y0;
                GetSidePoint(k, x0, y0, x1, y1, 0.5f, 0.5f, out float x, out float y);
                Add(PalaceRoofPieces.Corners[ring], x, y, level, k);
                for (int i = 1; i < count - 1; i++)
                {
                    // 가운데가 하나뿐이면 양쪽 귀에서 모두 휘어야 하므로 곧은 것을 쓴다
                    bool isCurved = ring == 0 && count > 3;
                    PieceKind kind = isCurved && i == 1 ? PalaceRoofPieces.EaveStart : isCurved && i == count - 2 ? PalaceRoofPieces.EaveEnd : PalaceRoofPieces.Strips[ring];
                    GetSidePoint(k, x0, y0, x1, y1, i + 0.5f, 0.5f, out x, out y);
                    Add(kind, x, y, level, k);
                }
            }
        }

        /// <summary>네모의 k 번째 변(0 앞, 1 오른쪽, 2 뒤, 3 왼쪽)을 따라 along, 안으로 inward 만큼 간 자리 (칸). 밖에서 볼 때 왼쪽에서 오른쪽으로 간다</summary>
        private static void GetSidePoint(int k, int x0, int y0, int x1, int y1, float along, float inward, out float x, out float y)
        {
            x = k == 0 ? x0 + along : k == 1 ? x1 - inward : k == 2 ? x1 - along : x0 + inward;
            y = k == 0 ? y0 + inward : k == 1 ? y0 + along : k == 2 ? y1 - inward : y1 - along;
        }

        /// <summary>조각 하나를 지붕에 더한다</summary>
        /// <param name="x">네모의 자리 (칸)</param>
        /// <param name="y">네모의 자리 (칸)</param>
        /// <param name="topZ">윗면의 높이 (월드)</param>
        /// <param name="quarter">90도씩 돌리는 횟수</param>
        private void Add(PieceKind kind, float x, float y, float topZ, int quarter)
        {
            ToWorld(x * KAN, y * KAN, out double worldX, out double worldY);
            int zoneX = _store.ToZone(worldX), zoneY = _store.ToZone(worldY);
            float yaw = (float)Math.IEEERemainder(_yaw + quarter * Math.PI * 0.5, Math.PI * 2.0);
            _plan.Pieces.Add(new Piece(kind, zoneX, zoneY, (float)(worldX - zoneX * (double)_store.ZoneSize), (float)(worldY - zoneY * (double)_store.ZoneSize),
                topZ, topZ - kind.Thickness, yaw, false));
        }

        /// <summary>네모 안의 자리(칸)에 깔린 가장 높은 기단의 윗면. 없으면 겨눈 기둥의 발</summary>
        private float FindFloor(float x, float y, Piece start)
        {
            ToWorld(x * KAN, y * KAN, out double worldX, out double worldY);
            _store.CollectNear(worldX, worldY, 0.1f, 0.1f, _near);
            float best = float.MinValue;
            for (int i = 0; i < _near.Count; i++)
                if (_near[i].Kind.Role == PieceRole.Floor && _near[i].TopZ < start.TopZ) best = Math.Max(best, _near[i].TopZ);
            return best > float.MinValue ? best : start.BottomZ;
        }

        /// <summary>네모에서 안으로 inset 칸 들어간 줄에 윗면이 topZ 인 공포가 둘러 있는가. 앞 왼쪽 모퉁이의 두 변을 본다. 음수이면 바깥이다</summary>
        private bool HasRing(float inset, float topZ)
        {
            return HasCap(inset + 0.5f, inset, topZ) && HasCap(inset, inset + 0.5f, topZ);
        }

        /// <summary>네모의 자리(칸)에 윗면이 topZ 인 공포가 있는가</summary>
        private bool HasCap(float x, float y, float topZ)
        {
            ToWorld(x * KAN, y * KAN, out double worldX, out double worldY);
            _store.CollectNear(worldX, worldY, 0.1f, 0.1f, _near);
            return _near.Exists(piece => piece.Kind.IsCap && Math.Abs(piece.TopZ - topZ) <= LEVEL * 2.0f);
        }

        /// <summary>놓을 조각 가운데 이미 있는 것과 겹치는 것이 있으면 그 까닭</summary>
        private string FindConflict()
        {
            for (int i = 0; i < _plan.Pieces.Count; i++)
            {
                if (_plan.Pieces[i].Kind == PalaceRoofPieces.InnerColumn) continue;     // 손으로 세운 안기둥과 겹쳐도 된다
                string conflict = _placer.FindConflict(_plan.Pieces[i]);
                if (conflict != null) return conflict;
            }
            return null;
        }

        /// <summary>처마, 용마루, 추녀의 윤곽선을 담는다</summary>
        private void AddOutline(int x0, int y0, int x1, int y1, float support, PalaceRoofForm form)
        {
            const float EAVE = PalaceRoofPatch.EAVE / KAN;      // 처마의 길이 (칸)
            int rings = Math.Min((y1 - y0) / 2, PalaceRoofPieces.MAX_RINGS);
            float low = support + PalaceRoofPatch.BASE + PalaceRoofPatch.GetProfile(-PalaceRoofPatch.EAVE);
            float high = support + PalaceRoofPieces.GetTop(Math.Max(0, rings - 1)), middle = (y0 + y1) * 0.5f;
            bool isMatbae = form == PalaceRoofForm.Matbae;
            float side = isMatbae ? PalaceRoofPieces.SIDE_VERGE / KAN : EAVE;
            float ridge = isMatbae ? -side : form == PalaceRoofForm.Ujingak ? rings : form == PalaceRoofForm.Paljak ? 1.0f : 2.0f;
            if (form == PalaceRoofForm.TwoStory) high = Math.Max(high, _plan.TopZ - PalaceRoofPieces.RIDGE_HEIGHT);

            Vertex3f[] eave = { At(x0 - side, y0 - EAVE, low), At(x1 + side, y0 - EAVE, low), At(x1 + side, y1 + EAVE, low), At(x0 - side, y1 + EAVE, low) };
            Vertex3f left = At(x0 + ridge, middle, high), right = At(x1 - ridge, middle, high);
            for (int i = 0; i < 4; i++)
            {
                _plan.Outline.Add(eave[i]);
                _plan.Outline.Add(eave[(i + 1) % 4]);
                _plan.Outline.Add(eave[i]);
                _plan.Outline.Add(i == 0 || i == 3 ? left : right);
            }
            _plan.Outline.Add(left);
            _plan.Outline.Add(right);
        }

        /// <summary>네모의 자리(칸)와 높이의 월드 점</summary>
        private Vertex3f At(float x, float y, float z)
        {
            ToWorld(x * KAN, y * KAN, out double worldX, out double worldY);
            return new Vertex3f((float)worldX, (float)worldY, z);
        }

        private void SetFrame(double originX, double originY, float yaw)
        {
            _originX = originX;
            _originY = originY;
            _yaw = yaw;
            _cos = Math.Cos(yaw);
            _sin = Math.Sin(yaw);
        }

        private void ToFrame(double worldX, double worldY, out double x, out double y)
        {
            double dx = worldX - _originX, dy = worldY - _originY;
            x = dx * _cos + dy * _sin;
            y = -dx * _sin + dy * _cos;
        }

        private void ToWorld(double x, double y, out double worldX, out double worldY)
        {
            worldX = _originX + x * _cos - y * _sin;
            worldY = _originY + x * _sin + y * _cos;
        }

        private double GetX(Piece piece) => piece.ZoneX * (double)_store.ZoneSize + piece.LocalX;

        private double GetY(Piece piece) => piece.ZoneY * (double)_store.ZoneSize + piece.LocalY;
    }
}
