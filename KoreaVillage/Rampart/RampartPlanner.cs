using Common.Abstractions;
using OpenGL;
using Structures;
using System;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>
    /// # 이어 볼 성벽 (RampartDraft)
    /// `RampartPlanner.Plan` 이 만든다. 놓을 수 있으면 `Result` 로 바꾸기만 하면 된다
    /// </summary>
    public sealed class RampartDraft
    {
        /// <summary>놓을 수 없는 까닭. 놓을 수 있으면 null</summary>
        public string Problem { get; internal set; }

        /// <summary>구간을 이은 성벽. 높이를 재지도 못했으면 null</summary>
        public Rampart Result { get; internal set; }

        /// <summary>그 모양. 줄로 보이고 겹치는지 보는 데 쓴다</summary>
        public RampartShape Shape { get; internal set; }

        /// <summary>새 구간의 길이 (m)</summary>
        public float Length { get; internal set; }

        /// <summary>새 구간에서 가장 가파른 곳 (도)</summary>
        public float Slope { get; internal set; }

        /// <summary>다른 까닭으로 놓을 수 없게 한다.</summary>
        public void Block(string problem)
        {
            Problem = problem;
        }

        /// <summary>새 구간의 모양. 없으면 null</summary>
        public RampartRun Run => Shape?.Runs[Shape.Runs.Length - 1];
    }

    /// <summary>
    /// # 성벽 놓기 (RampartPlanner)
    /// 마지막 점에서 겨눈 자리까지 땅을 재어 윗길의 높이를 정하고, 놓을 수 있는지 본다
    ///
    /// ## 윗길
    /// > 높이와 한계는 단계마다 다르다 (`RampartProfile`). 목책은 2 ~ 4 를 하지 않고 땅을 따른다
    ///
    /// 1. 땅에서 `RampartShape.HEIGHT` 만큼 높인다
    /// 2. 작은 굴곡을 고르게 한다
    /// 3. 치성과 계단이 있는 점의 둘레는 평평하게 한다
    /// 4. 걸어 오를 수 있는 기울기(`MAX_SLOPE`)를 넘으면 낮은 쪽을 돋운다
    ///
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class RampartPlanner
    {
        public const float MIN_LENGTH = 9.0f;               // 구간의 가장 짧은 길이 (m)
        public const float MAX_LENGTH = 160.0f;             // 구간의 가장 긴 길이 (m)
        private const float SPACING = 2.4f;                 // 높이를 재는 간격 (m)
        private const int SMOOTH_COUNT = 5;                 // 고르게 하기를 되풀이하는 횟수
        private const float MAX_GATE_TILT = 1.0f;           // 나무 문의 양옆의 땅의 높이 차 (m)
        private const float BASTION_FLAT = 7.7f;            // 치성의 점에서 평평하게 할 거리 (m)
        private const float STAIRS_FLAT = 5.2f;             // 계단의 점에서 평평하게 할 거리 (m)
        private const float OTHER_GAP = 4.0f;               // 다른 성벽과 떨어져 있을 거리 (m)
        private const float FELL_GAP = 2.0f;                // 나무를 베는 둘레의 폭 (m)

        private readonly RampartField _field;                               // 놓인 성벽
        private readonly StructureStore _structures;                        // 구조물 저장소
        private readonly Func<float, float, float?> _height;                // 땅의 높이
        private readonly Func<double, double, string> _block;               // 그 자리에 놓을 수 없는 까닭 (물, 논밭)
        private readonly List<Piece> _pieces = new List<Piece>();           // 둘레의 조각 (재사용)
        private readonly List<Building> _buildings = new List<Building>();  // 둘레의 건물 (재사용)

        /// <summary>
        /// 생성자
        /// </summary>
        public RampartPlanner(RampartField field, StructureStore structures, Func<float, float, float?> height, Func<double, double, string> block)
        {
            _field = field ?? throw new ArgumentNullException(nameof(field));
            _structures = structures ?? throw new ArgumentNullException(nameof(structures));
            _height = height ?? throw new ArgumentNullException(nameof(height));
            _block = block ?? throw new ArgumentNullException(nameof(block));
        }

        /// <summary>마지막 점에서 겨눈 자리까지 이어 본다.</summary>
        /// <param name="current">이을 성벽. 첫 구간이면 null</param>
        /// <param name="first">첫 구간의 첫 점. 높이는 아직 모르므로 쓰지 않는다. 이을 성벽이 있으면 null</param>
        /// <param name="isOuterLeft">나아가는 방향의 왼쪽이 밖인가. 첫 구간에서만 쓴다</param>
        /// <param name="aimX">겨눈 자리 X (월드). 닫을 때는 쓰지 않는다</param>
        /// <param name="aimY">겨눈 자리 Y (월드)</param>
        /// <param name="kind">겨눈 자리에 세울 것</param>
        /// <param name="isClosing">첫 점으로 돌아가 닫는가</param>
        /// <param name="gateGround">성문을 세울 땅의 높이 (월드). 성문일 때만 쓴다</param>
        /// <param name="profile">단계. 첫 구간에서만 쓴다. null 이면 도성</param>
        public RampartDraft Plan(Rampart current, RampartPoint first, bool isOuterLeft, double aimX, double aimY, RampartPointKind kind, bool isClosing, float gateGround, RampartProfile profile = null)
        {
            RampartDraft draft = new RampartDraft();
            RampartPoint from = current != null ? current.GetPoint(current.PointCount - 1) : first;
            if (current != null) isOuterLeft = current.IsOuterLeft;
            RampartPoint to = isClosing ? current.GetPoint(0) : null;
            if (isClosing) kind = to.Kind;
            profile = current?.Profile ?? profile ?? RampartProfile.Capital;
            if (!profile.HasBastion && (kind == RampartPointKind.Bastion || kind == RampartPointKind.Stairs)) kind = RampartPointKind.Corner;
            float gateHalf = RampartPoint.GetGateHalf(profile.GateForm);

            // 1. 방향과 길이
            Rampart.GetLeave(from, out double x0, out double y0);
            double x1 = aimX, y1 = aimY;
            if (isClosing) Rampart.GetArrive(to, out x1, out y1);
            double length = Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
            if (length < 0.5) return Fail(draft, "너무 가까움");
            float dirX = (float)((x1 - x0) / length), dirY = (float)((y1 - y0) / length);
            if (kind == RampartPointKind.Gate && !isClosing)
            {
                length -= gateHalf;
                x1 = x0 + dirX * length;
                y1 = y0 + dirY * length;
            }
            draft.Length = (float)Math.Max(0.0, length);
            if (length < MIN_LENGTH) return Fail(draft, kind == RampartPointKind.Gate ? $"성문까지 너무 가까움 (점에서 {gateHalf + MIN_LENGTH:F0} m 이상)" : $"너무 가까움 ({MIN_LENGTH:F0} m 이상)");
            if (length > MAX_LENGTH) return Fail(draft, $"너무 멂 ({MAX_LENGTH:F0} m 까지)");
            float flatStart = GetFlat(from.Kind), flatEnd = GetFlat(kind);
            if (length < flatStart + flatEnd + 2.0f) return Fail(draft, $"{RampartPoint.GetName(kind)}까지 너무 가까움 ({flatStart + flatEnd + 2.0f:F0} m 이상)");

            // 2. 윗길의 높이
            float fixedEnd = isClosing ? to.Top : kind == RampartPointKind.Gate ? gateGround + profile.Height : float.NaN;
            float fixedStart = current != null ? from.Top : float.NaN;
            RampartRun.GetOut(dirX, dirY, isOuterLeft, out float outX, out float outY);
            string problem = Survey(profile, x0, y0, dirX, dirY, outX, outY, (float)length, fixedStart, fixedEnd, flatStart, flatEnd, out RampartLeg leg, out float slope);
            if (leg == null) return Fail(draft, problem);
            draft.Slope = slope;

            // 3. 이어 보기
            if (current != null) draft.Result = current.Clone();
            else
            {
                leg.Get(0, out float top, out _, out _, out _);
                draft.Result = new Rampart(new RampartPoint(from.X, from.Y, top, GetLow(from.X, from.Y, dirX, dirY, outX, outY, from.Kind), from.Kind), isOuterLeft, profile);
            }
            if (isClosing) draft.Result.Close(leg);
            else
            {
                leg.Get(leg.Count - 1, out float top, out _, out _, out _);
                bool isGate = kind == RampartPointKind.Gate;
                draft.Result.Append(leg, new RampartPoint(aimX, aimY, top, GetLow(aimX, aimY, dirX, dirY, outX, outY, kind), kind, isGate ? dirX : 0.0f, isGate ? dirY : 0.0f, isGate ? profile.GateForm : RampartGateForm.Triple));
            }
            draft.Shape = new RampartShape(draft.Result);
            draft.Problem = problem ?? FindProblem(draft, current, isClosing);
            return draft;
        }

        /// <summary>새 구간과 그 끝의 치성이 덮는 자리. 나무를 베고 바위를 치우는 데 쓴다</summary>
        public void CollectCover(RampartDraft draft, List<GroundRect> output)
        {
            output.Clear();
            RampartRun run = draft.Run;
            RampartProfile profile = draft.Result.Profile;
            run.AtStraight(run.Length * 0.5f, (profile.Outer + profile.AreaInner) * 0.5f, out double x, out double y);
            output.Add(new GroundRect
            {
                X = (float)x, Y = (float)y, Cos = run.DirX, Sin = run.DirY,
                HalfX = run.Length * 0.5f + FELL_GAP, HalfY = (profile.Outer - profile.AreaInner) * 0.5f + FELL_GAP
            });
            RampartPoint end = draft.Result.GetPoint(draft.Result.LegCount);
            if (RampartShape.IsWoodGate(end))
                output.Add(new GroundRect { X = (float)end.X, Y = (float)end.Y, Cos = end.GateX, Sin = end.GateY, HalfX = end.GateHalf + FELL_GAP, HalfY = FELL_GAP });
            foreach (RampartBastion bastion in draft.Shape.Bastions)
            {
                if (bastion.Before != run && bastion.After != run) continue;
                bastion.At(0.0f, RampartShape.BASTION_FRONT * 0.5f, out x, out y);
                bastion.Turn(1.0f, 0.0f, out float cos, out float sin);
                output.Add(new GroundRect { X = (float)x, Y = (float)y, Cos = cos, Sin = sin, HalfX = RampartShape.BASTION_HALF + FELL_GAP, HalfY = RampartShape.BASTION_FRONT * 0.5f + FELL_GAP });
            }
        }

        /// <summary>덮는 자리에 저절로 난 바위를 모은다.</summary>
        public void CollectWildRocks(List<GroundRect> cover, List<Piece> output)
        {
            output.Clear();
            if (_structures.Wild == null) return;
            foreach (GroundRect rect in cover)
            {
                float reach = rect.HalfX + rect.HalfY;
                Footprint area = new Footprint(rect.X, rect.Y, rect.HalfX * 2.0f, rect.HalfY * 2.0f, (float)Math.Atan2(rect.Sin, rect.Cos));
                _structures.Wild.CollectNear(rect.X, rect.Y, reach, reach, _pieces);
                foreach (Piece rock in _pieces)
                    if (Footprint.Of(rock, _structures.ZoneSize).IsOverlapping(area, 0.0f) && !output.Contains(rock)) output.Add(rock);
            }
        }

        /// <summary>성문을 세울 자리. 밖에서 볼 때 왼쪽 끝이 원점이다</summary>
        /// <param name="gate">성문의 점</param>
        public static PalaceYardPlan CreateGatePlan(RampartPoint gate, bool isOuterLeft)
        {
            RampartRun.GetOut(gate.GateX, gate.GateY, isOuterLeft, out float outX, out float outY);
            double rightX = -outY, rightY = outX;
            return new PalaceYardPlan(PalaceYardForm.GreatGate, gate.X - rightX * Rampart.GATE_HALF, gate.Y - rightY * Rampart.GATE_HALF,
                (float)Math.Atan2(rightY, rightX), PalaceYardPlanner.GREAT_GATE_COUNT, 4, null, true);
        }

        /// <summary>땅을 재어 구간의 높이를 정한다. 지형이 없으면 leg 가 null 이다</summary>
        /// <param name="start">시작의 높이. NaN 이면 땅에서 정한다</param>
        /// <param name="end">끝의 높이. NaN 이면 땅에서 정한다</param>
        private string Survey(RampartProfile profile, double x0, double y0, float dirX, float dirY, float outX, float outY, float length, float start, float end, float flatStart, float flatEnd, out RampartLeg leg, out float slope)
        {
            int last = (int)Math.Ceiling(length / SPACING);
            float step = length / last;
            float[] tops = new float[last + 1], grounds = new float[last + 1], highs = new float[last + 1], outers = new float[last + 1], inners = new float[last + 1];
            leg = null;
            slope = 0.0f;
            string problem = null;
            for (int i = 0; i <= last; i++)
            {
                double x = x0 + dirX * step * i, y = y0 + dirY * step * i;
                float sum = 0.0f, high = float.MinValue, outer = float.MaxValue, inner = float.MaxValue;
                for (int k = 0; k < 7; k++)
                {
                    // 안쪽 밑 셋, 가운데, 바깥쪽 밑 셋
                    float offset = profile.SurveyOffsets[k];
                    float? ground = _height((float)(x + outX * offset), (float)(y + outY * offset));
                    if (!ground.HasValue) return "지형을 읽는 중";
                    if (k >= 2 && k <= 4)
                    {
                        sum += ground.Value;
                        high = Math.Max(high, ground.Value);
                    }
                    if (k <= 2) inner = Math.Min(inner, ground.Value);
                    if (k >= 4) outer = Math.Min(outer, ground.Value);
                }
                grounds[i] = sum / 3.0f;
                highs[i] = high;
                outers[i] = outer;
                inners[i] = inner;
                tops[i] = Math.Max(grounds[i] + profile.Height, high + profile.Height * 0.5f);
                problem = problem ?? _block(x, y);
            }

            if (!profile.IsSmoothed)
            {
                // 땅을 그대로 따른다. 이어지는 끝의 높이만 맞춘다
                if (!float.IsNaN(start)) tops[0] = start;
                if (!float.IsNaN(end)) tops[last] = end;
                problem = problem ?? FindHeightProblem(profile, tops, highs, outers, inners, step, out slope);
                leg = new RampartLeg(tops, grounds, outers, inners);
                return problem;
            }

            Smooth(tops);
            float first = float.IsNaN(start) ? GetMean(tops, 0, (int)(flatStart / step)) : start;
            float final = float.IsNaN(end) ? GetMean(tops, last - (int)(flatEnd / step), last) : end;
            int flat0 = flatStart > 0.0f ? Math.Min(last, (int)Math.Ceiling(flatStart / step)) : 0, flat1 = flatEnd > 0.0f ? Math.Max(0, last - (int)Math.Ceiling(flatEnd / step)) : last;
            if (flat0 >= flat1) return "너무 가까움";

            // 한쪽 끝의 높이를 마음대로 정할 수 있으면 오를 수 있는 높이로 맞춘다
            float rise = profile.MaxSlope * step, room = rise * (flat1 - flat0);
            if (float.IsNaN(end)) final = Math.Max(first - room, Math.Min(first + room, final));
            else if (float.IsNaN(start)) first = Math.Max(final - room, Math.Min(final + room, first));
            else if (Math.Abs(first - final) > room) problem = problem ?? $"너무 가파름 (높이 차 {Math.Abs(first - final):F1} m)";

            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i <= last; i++)
                {
                    float reach0 = rise * Math.Max(0, i - flat0), reach1 = rise * Math.Max(0, flat1 - i);
                    tops[i] = Math.Max(first - reach0, Math.Min(first + reach0, tops[i]));
                    tops[i] = Math.Max(final - reach1, Math.Min(final + reach1, tops[i]));
                }
                for (int i = 1; i <= last; i++) tops[i] = Math.Max(tops[i], tops[i - 1] - rise);
                for (int i = last - 1; i >= 0; i--) tops[i] = Math.Max(tops[i], tops[i + 1] - rise);
                if (pass == 0) Smooth(tops);
            }
            for (int i = 0; i <= flat0; i++) tops[i] = first;
            for (int i = flat1; i <= last; i++) tops[i] = final;

            string height = FindHeightProblem(profile, tops, highs, outers, inners, step, out slope);
            problem = problem ?? height;
            leg = new RampartLeg(tops, grounds, outers, inners);
            return problem;
        }

        /// <summary>잰 윗면이 단계의 한계를 넘는 까닭. 넘지 않으면 null</summary>
        /// <param name="slope">가장 가파른 곳 (도)</param>
        private static string FindHeightProblem(RampartProfile profile, float[] tops, float[] highs, float[] outers, float[] inners, float step, out float slope)
        {
            string problem = null;
            float steepest = 0.0f;
            for (int i = 0; i < tops.Length; i++)
            {
                if (i > 0) steepest = Math.Max(steepest, Math.Abs(tops[i] - tops[i - 1]) / step);
                if (tops[i] < highs[i] + profile.MinClear) problem = problem ?? "땅이 가팔라 윗길이 묻힘";
                if (tops[i] - Math.Min(outers[i], inners[i]) > profile.MaxWall) problem = problem ?? $"골짜기가 깊음 (벽 {tops[i] - Math.Min(outers[i], inners[i]):F0} m)";
            }
            // 땅을 따르는 것은 윗면의 기울기가 곧 땅의 기울기이다. 고르게 한 것은 기울기를 이미 맞췄다
            if (!profile.IsSmoothed && steepest > profile.MaxSlope) problem = problem ?? "땅이 너무 가파름";
            slope = (float)(Math.Atan(steepest) * 180.0 / Math.PI);
            return problem;
        }

        /// <summary>점의 둘레에서 가장 낮은 땅. 치성은 앞면까지 본다</summary>
        private float GetLow(double x, double y, float dirX, float dirY, float outX, float outY, RampartPointKind kind)
        {
            float low = _height((float)x, (float)y) ?? 0.0f;
            if (kind != RampartPointKind.Bastion) return low;
            for (int i = -2; i <= 2; i++)
            {
                for (int k = 0; k <= 3; k++)
                {
                    float a = i * 2.9f, b = RampartShape.OUTER + k * 2.2f;
                    low = Math.Min(low, _height((float)(x + dirX * a + outX * b), (float)(y + dirY * a + outY * b)) ?? low);
                }
            }
            return low;
        }

        /// <summary>이은 성벽에서 새 구간을 놓을 수 없는 까닭. 놓을 수 있으면 null</summary>
        private string FindProblem(RampartDraft draft, Rampart current, bool isClosing)
        {
            Rampart result = draft.Result;
            int index = result.LegCount - 1;
            RampartRun run = draft.Run;

            // 꺾인 각
            string turn = index > 0 || result.GetPoint(index).Kind == RampartPointKind.Gate ? FindTurnProblem(result, index, index > 0 ? draft.Shape.Runs[index - 1] : null, run) : null;
            if (turn == null && isClosing) turn = FindTurnProblem(result, 0, run, draft.Shape.Runs[0]);
            if (turn != null) return turn;

            // 계단
            float reach = 0.0f;
            foreach (RampartStairs stairs in draft.Shape.Stairs)
            {
                if (stairs.Run != run) continue;
                reach += stairs.Reach;
                if (!stairs.IsLanded || reach > run.Length) return "계단이 땅에 닿기에 너무 짧음. 더 길게 긋는다";
            }

            // 치성
            foreach (RampartBastion bastion in draft.Shape.Bastions)
            {
                if (bastion.Before != run && bastion.After != run) continue;
                if (bastion.Point.Top - bastion.Point.Low > result.Profile.MaxWall) return "치성 앞의 골짜기가 깊음";
                for (int i = 0; i < 9; i++)
                {
                    bastion.At((i % 3 - 1) * RampartShape.BASTION_HALF, RampartShape.BASTION_FRONT - i / 3 * 2.0f, out double x, out double y);
                    if ((_height((float)x, (float)y) ?? bastion.Point.Low) > bastion.Point.Top - result.Profile.MinClear) return "치성이 땅에 묻힘";
                    string block = _block(x, y);
                    if (block != null) return block;
                }
                bastion.At(0.0f, RampartShape.BASTION_FRONT * 0.5f + 1.0f, out double centerX, out double centerY);
                bastion.Turn(1.0f, 0.0f, out float alongX, out float alongY);
                string inside = FindStructure(new Footprint(centerX, centerY, RampartShape.BASTION_HALF * 2.0f, RampartShape.BASTION_FRONT, (float)Math.Atan2(alongY, alongX)));
                if (inside != null) return inside;
            }

            // 구조물. 성문의 육축에 닿는 끝은 조금 들인다
            RampartProfile profile = result.Profile;
            run.AtStraight(run.Length * 0.5f, profile.StructureCenter, out double middleX, out double middleY);
            string structure = FindStructure(new Footprint(middleX, middleY, run.Length - profile.EndTrim * 2.0f, profile.Outer - profile.Inner + 0.6f, (float)Math.Atan2(run.DirY, run.DirX)));
            if (structure != null) return structure;

            // 나무 문의 자리
            RampartPoint end = result.GetPoint(index + 1);
            if (!isClosing && RampartShape.IsWoodGate(end))
            {
                structure = FindWoodGateProblem(end);
                if (structure != null) return structure;
            }

            // 다른 성벽. 이어진 구간은 보지 않는다
            int before = index - 1, next = isClosing ? 0 : -1;
            for (float s = 0.0f; s <= run.Length; s += 2.0f)
            {
                run.AtStraight(s, 0.2f, out double x, out double y);
                if (_field.IsNear(x, y, OTHER_GAP, current, before, next)) return "다른 성벽과 겹침";
            }
            return null;
        }

        /// <summary>나무 문을 세울 수 없는 까닭. 세울 수 있으면 null</summary>
        private string FindWoodGateProblem(RampartPoint gate)
        {
            float away = gate.GateHalf;
            float? left = _height((float)(gate.X - gate.GateX * away), (float)(gate.Y - gate.GateY * away));
            float? right = _height((float)(gate.X + gate.GateX * away), (float)(gate.Y + gate.GateY * away));
            if (!left.HasValue || !right.HasValue) return "지형을 읽는 중";
            if (Math.Abs(left.Value - right.Value) > MAX_GATE_TILT) return "문 자리가 너무 비탈짐";
            for (int i = -1; i <= 1; i++)
            {
                string block = _block(gate.X + gate.GateX * away * i, gate.Y + gate.GateY * away * i);
                if (block != null) return block;
            }
            return FindStructure(new Footprint(gate.X, gate.Y, away * 2.0f, 1.2f, (float)Math.Atan2(gate.GateY, gate.GateX)));
        }

        /// <summary>그 점에서 너무 꺾였으면 그 까닭</summary>
        /// <param name="before">앞 구간. 성문이면 쓰지 않는다</param>
        private static string FindTurnProblem(Rampart rampart, int index, RampartRun before, RampartRun after)
        {
            RampartPoint point = rampart.GetPoint(index);
            bool isGate = point.Kind == RampartPointKind.Gate;
            float x = isGate ? point.GateX : before.DirX, y = isGate ? point.GateY : before.DirY;
            double angle = Math.Acos(Math.Max(-1.0, Math.Min(1.0, x * after.DirX + y * after.DirY))) * 180.0 / Math.PI;
            if (isGate && before != null)        // 닫을 때는 들어오는 구간도 비스듬할 수 있다
                angle = Math.Max(angle, Math.Acos(Math.Max(-1.0, Math.Min(1.0, x * before.DirX + y * before.DirY))) * 180.0 / Math.PI);
            int most = point.Kind == RampartPointKind.Corner ? 100 : point.Kind == RampartPointKind.Stairs ? 30 : 45;
            return angle > most ? $"{RampartPoint.GetName(point.Kind)}에서 너무 꺾임 ({angle:F0}도, {most}도까지)" : null;
        }

        /// <summary>자리에 걸치는, 놓인 구조물. 없으면 null</summary>
        private string FindStructure(Footprint area)
        {
            area.GetExtent(out float extentX, out float extentY);
            _structures.CollectNear(area.X, area.Y, extentX, extentY, _pieces);
            foreach (Piece piece in _pieces)
                if (Footprint.Of(piece, _structures.ZoneSize).IsOverlapping(area, 0.1f)) return $"{piece.Kind.Name}에 걸림";
            _structures.CollectBuildingsNear(area.X, area.Y, extentX, extentY, _buildings);
            foreach (Building building in _buildings)
                if (Footprint.Of(building, _structures.ZoneSize).IsOverlapping(area, 0.1f)) return $"{building.Blueprint.Name}에 걸림";
            return null;
        }

        private static RampartDraft Fail(RampartDraft draft, string problem)
        {
            draft.Problem = problem;
            return draft;
        }

        private static float GetFlat(RampartPointKind kind)
        {
            return kind == RampartPointKind.Bastion ? BASTION_FLAT : kind == RampartPointKind.Stairs ? STAIRS_FLAT : 0.0f;
        }

        private static float GetMean(float[] values, int from, int to)
        {
            from = Math.Max(0, from);
            to = Math.Min(values.Length - 1, to);
            float sum = 0.0f;
            for (int i = from; i <= to; i++) sum += values[i];
            return sum / (to - from + 1);
        }

        /// <summary>양 끝은 두고 이웃과 고르게 한다.</summary>
        private static void Smooth(float[] values)
        {
            for (int pass = 0; pass < SMOOTH_COUNT; pass++)
            {
                float previous = values[0];
                for (int i = 1; i < values.Length - 1; i++)
                {
                    float value = values[i];
                    values[i] = (previous + value * 2.0f + values[i + 1]) * 0.25f;
                    previous = value;
                }
            }
        }
    }
}
