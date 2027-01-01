using System;
using System.Collections.Generic;

namespace Structures
{
    /// <summary>
    /// # 부재 붙이기 (PieceSnapper)
    /// 놓을 자리 둘레의 조각에 자리와 방향을 딱 맞춘다. 높이는 `PiecePlacer.TryCreate` 가 정한다
    ///
    /// ## 순서 (`TrySnap`)
    /// 1. 둘레의 조각마다 붙을 수 있는 자리(후보)를 만든다 (아래 표)
    /// 2. 겨눈 자리에서 `SNAP_DISTANCE` 보다 먼 후보는 버린다
    /// 3. 점수(거리 + 방향 차이)가 낮은 후보부터 놓아 보고, 기준 조각과 맞닿고 비어 있는 첫 자리를 쓴다
    ///
    /// ## 후보
    /// 벽의 중심선과 기둥의 중심을 기단의 변과 모퉁이에 맞춘다
    /// | 놓는 것 | 기준 조각 | 자리 |
    /// |---|---|---|
    /// | 기단, 마루 | 같은 것 | 네 변 옆 |
    /// | 마루 | 기단 | 기단과 같은 자리 |
    /// | 기단 | 벽 | 벽의 양쪽 (위층) |
    /// | 벽 | 기단, 마루 | 네 변 |
    /// | 벽 | 벽 | 양 끝에 이어서, 양 끝에서 직각으로 꺾어서 |
    /// | 벽 | 기둥 | 기둥에서 네 방향 |
    /// | 기둥 | 기단, 마루 | 네 모퉁이 |
    /// | 기둥 | 벽 | 양 끝 |
    /// | 기둥 | 기둥 | 네 방향으로 한 칸 |
    /// | 위에 쌓는 것 | 벽, 기둥 | 바로 위 (`PieceKind.IsStacked`) |
    /// | 지붕 | 기둥, 벽 | 기둥이나 벽이 지붕의 모퉁이, 변, 가운데 줄에 오는 자리 |
    /// | 난간 | 기단, 마루 | 네 변 |
    /// | 난간 | 난간 | 양 끝에 이어서, 양 끝에서 직각으로 꺾어서 |
    /// | 난간 | 기둥 | 기둥에서 네 방향 |
    /// | 지붕 | 지붕 | 지붕이 이어지는 쪽끼리 맞댄 자리 (아래) |
    /// | 돌계단 | 기단 (건물의 것도) | 네 변에서 내려오는 자리 |
    /// | 돌계단 | 돌계단 | 아래로 이어서, 옆으로 나란히 |
    ///
    /// 살림(장독대, 우물 따위)은 붙지 않는다
    ///
    /// ## 지붕끼리 잇기
    /// 지붕마다 이어지는 쪽(`GetRoofArms`)이 있다. 기와지붕은 양쪽, 팔작지붕은 -x 한쪽, 모퉁이지붕은 -x 와 -y, 사모지붕은 없다. 초가의 지붕도 같다
    /// 기준 지붕의 한쪽과 놓을 지붕의 한쪽을 마주 대는 자리가 모두 후보이다. 그래서 방향이 저절로 맞는다. 방향이 있는 지붕은 기둥보다 옆 지붕에 먼저 맞춘다. 기와와 볏짚은 서로 잇지 않는다
    ///
    /// - 지붕은 네 모퉁이를 받치는 기둥이나 벽이 많은 자리를 먼저 고른다
    ///
    /// ---
    /// > 월드 좌표를 double 로 계산한다. 원점에서 40 km 떨어지면 float 간격이 4 mm 라 이을 때마다 틈이 생긴다
    /// > 돌려도 모양이 같은 각도(`PieceKind.TurnSymmetry`) 가운데 사용자가 정한 방향에 가장 가까운 것을 쓴다
    /// </summary>
    public sealed class PieceSnapper
    {
        private const float SNAP_DISTANCE = 1.0f;           // 겨눈 자리에서 이 거리 안의 후보에만 붙는다 (m)
        private const float ROOF_SNAP_DISTANCE = 1.4f;      // 지붕은 커서 조금 더 멀리서도 붙는다 (m)
        private const float ANGLE_PENALTY = 0.5f;           // 방향이 90도 다를 때 거리에 더하는 점수 (m)
        private const float CEILING_PENALTY = 0.3f;         // 벽을 기준으로 한 기단에 더하는 점수. 옆 기단에 맞추는 것이 먼저다 (m)
        private const float ROOF_JOINT_BONUS = 1.1f;        // 방향이 있는 지붕을 옆 지붕에 이을 때 빼는 점수. 방향이 어긋날 때의 최대 점수(1.0)보다 커야 이어지는 방향을 먼저 고른다 (m)
        private const float UNSUPPORTED_PENALTY = 0.6f;     // 지붕 모퉁이 하나가 받쳐지지 않을 때마다 더하는 점수 (m)
        private const float SUPPORT_RANGE = 0.15f;          // 지붕 모퉁이에서 이 거리 안에 기둥이나 벽이 있으면 받쳐진 것으로 본다 (m)
        private const float CONTACT_TOLERANCE = 0.05f;      // 높이가 이만큼 떨어져도 기준 조각과 맞닿은 것으로 본다 (m)
        private const float SAME_SPOT_DISTANCE = 0.3f;      // 같은 방향의 같은 종류가 이 안에 있으면 이미 찬 자리로 본다 (m)
        private const float SAME_SPOT_HEIGHT = 0.5f;        // 찬 자리를 볼 때 윗면 높이 차이의 한계 (m)
        private const float SAME_SPOT_COS = 0.98f;          // 찬 자리를 볼 때 같은 방향으로 보는 한계 (약 11도)
        private const float HALF_PI = (float)(Math.PI * 0.5);
        private const float PI = (float)Math.PI;

        private static readonly float[] BOTH_ARMS = { 0.0f, PI };              // 기와지붕이 이어지는 쪽 (+x, -x)
        private static readonly float[] HIP_ARMS = { PI };                     // 팔작지붕 (-x)
        private static readonly float[] CORNER_ARMS = { PI, -HALF_PI };        // 모퉁이지붕 (-x, -y)
        private static readonly float[] NO_ARMS = new float[0];                // 사모지붕

        /// <summary>붙을 수 있는 자리 하나</summary>
        private struct Candidate
        {
            public double X;                // 중심 X (월드)
            public double Y;                // 중심 Y (월드)
            public float Yaw;               // 방향 (라디안)
            public float Score;             // 점수 (낮을수록 먼저)
            public Piece Anchor;            // 기준 조각
        }

        private static readonly Comparison<Candidate> BY_SCORE = (a, b) => a.Score.CompareTo(b.Score);   // 정렬 기준 (한 번만 만든다)

        private readonly StructureStore _store;                                               // 구조물 저장소
        private readonly PiecePlacer _placer;                                                 // 후보 자리의 높이 정하기
        private readonly List<Piece> _near = new List<Piece>(32);                             // 둘레의 조각 (재사용)
        private readonly List<Candidate> _candidates = new List<Candidate>(64);               // 붙을 자리 후보 (재사용)

        // 이번에 놓으려는 것 (TrySnap 동안만 쓴다)
        private PieceKind _kind;            // 종류
        private double _aimX;               // 겨눈 X (월드)
        private double _aimY;               // 겨눈 Y (월드)
        private float _aimYaw;              // 사용자가 정한 방향 (라디안)
        private float _snapDistance;        // 붙는 거리 (m)

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        /// <param name="placer">부재 놓기</param>
        public PieceSnapper(StructureStore store, PiecePlacer placer)
        {
            if (store == null) throw new ArgumentNullException(nameof(store));
            if (placer == null) throw new ArgumentNullException(nameof(placer));

            _store = store;
            _placer = placer;
        }

        /// <summary>
        /// 둘레의 조각에 붙은 자리를 찾는다. 저장하지는 않는다.
        /// </summary>
        /// <param name="kind">종류</param>
        /// <param name="worldX">겨눈 X (월드)</param>
        /// <param name="worldY">겨눈 Y (월드)</param>
        /// <param name="yaw">사용자가 정한 방향 (라디안). 거리가 비슷하면 이 방향에 가까운 자리를 고른다</param>
        /// <param name="footZ">놓는 사람의 발 높이</param>
        /// <param name="aimHeight">겨눈 높이 (발 기준, m)</param>
        /// <param name="piece">붙은 자리의 조각. 없으면 null</param>
        /// <returns>붙을 자리를 찾았으면 true</returns>
        public bool TrySnap(PieceKind kind, double worldX, double worldY, float yaw, float footZ, float aimHeight, out Piece piece)
        {
            if (kind == null) throw new ArgumentNullException(nameof(kind));

            _kind = kind;
            _aimX = worldX;
            _aimY = worldY;
            _aimYaw = yaw;
            _snapDistance = kind.Role == PieceRole.Roof ? ROOF_SNAP_DISTANCE : SNAP_DISTANCE;

            // 후보는 겨눈 자리에서 붙는 거리 안에 있고, 기준 조각은 그 후보와 맞닿는다
            float reach = _snapDistance + (kind.Width + kind.Depth) * 0.5f;
            _store.CollectNear(worldX, worldY, reach, reach, _near);
            if (kind.Role == PieceRole.Stair) _store.AppendBuildingFloors(worldX, worldY, reach, reach, _near);

            _candidates.Clear();
            for (int i = 0; i < _near.Count; i++) AddCandidates(_near[i]);
            _candidates.Sort(BY_SCORE);

            for (int i = 0; i < _candidates.Count; i++)
            {
                Candidate c = _candidates[i];
                if (!_placer.TryCreate(kind, c.X, c.Y, c.Yaw, footZ, aimHeight, false, out piece)) continue;
                if (IsJoined(c.Anchor, piece) && !IsOccupied(piece) && !IsInsideFloor(piece)) return true;
            }

            piece = null;
            return false;
        }

        /// <summary>기준 조각 하나에 붙을 수 있는 자리를 모두 넣는다. (좌표는 기준 조각의 중심과 방향 기준)</summary>
        private void AddCandidates(Piece anchor)
        {
            PieceKind a = anchor.Kind;
            PieceRole on = a.Role;
            float halfA = a.Width * 0.5f;           // 기준 조각의 가로 절반
            float halfK = _kind.Width * 0.5f;       // 놓을 조각의 가로 절반
            float halfDepth = _kind.Depth * 0.5f;   // 놓을 조각의 세로 절반
            bool isOnPlate = on == PieceRole.Floor || on == PieceRole.Deck;

            switch (_kind.Role)
            {
                case PieceRole.Floor:
                case PieceRole.Deck:
                    if (on == PieceRole.Floor && _kind.Role == PieceRole.Floor && a.Width - _kind.Width > 0.01f) AddSmallerFloor(anchor, halfA, halfK);
                    else if (on == _kind.Role && (a.Width != a.Depth || _kind.Width != _kind.Depth)) AddPair(anchor, halfA + halfK, 0.0f, 0.0f, 0.0f);      // 앞뒤로 긴 것(육축)은 옆으로만 잇는다
                    else if (on == _kind.Role) AddCross(anchor, halfA + halfK, 0.0f);
                    else if (_kind.Role == PieceRole.Deck && on == PieceRole.Floor) AddCandidate(anchor, 0.0f, 0.0f, 0.0f, 0.0f);
                    else if (_kind.Role == PieceRole.Floor && on == PieceRole.Wall) AddPair(anchor, 0.0f, halfDepth, 0.0f, CEILING_PENALTY);
                    break;

                case PieceRole.Wall:
                    if (isOnPlate)
                    {
                        AddPair(anchor, 0.0f, a.Depth * 0.5f, 0.0f, 0.0f);
                        AddPair(anchor, halfA, 0.0f, HALF_PI, 0.0f);
                    }
                    else if (on == PieceRole.Wall)
                    {
                        AddPair(anchor, halfA + halfK, 0.0f, 0.0f, 0.0f);
                        AddCorners(anchor, halfA, halfK, HALF_PI);
                        if (_kind.IsStacked) AddOnTop(anchor, halfA - halfK);
                    }
                    else if (on == PieceRole.Post)
                    {
                        AddPair(anchor, halfK, 0.0f, 0.0f, 0.0f);
                        AddPair(anchor, 0.0f, halfK, HALF_PI, 0.0f);
                    }
                    break;

                case PieceRole.Rail:
                    if (isOnPlate && a.Width - _kind.Width > 0.01f)
                    {
                        // 긴 변에는 여러 칸이 나란히 온다
                        for (float x = halfA - halfK; x > -halfA; x -= _kind.Width) AddPair(anchor, x, a.Depth * 0.5f, 0.0f, 0.0f);
                        for (float y = a.Depth * 0.5f - halfK; y > -a.Depth * 0.5f; y -= _kind.Width) AddPair(anchor, halfA, y, HALF_PI, 0.0f);
                    }
                    else if (isOnPlate)
                    {
                        AddPair(anchor, 0.0f, a.Depth * 0.5f, 0.0f, 0.0f);
                        AddPair(anchor, halfA, 0.0f, HALF_PI, 0.0f);
                    }
                    else if (on == PieceRole.Rail)
                    {
                        AddPair(anchor, halfA + halfK, 0.0f, 0.0f, 0.0f);
                        AddCorners(anchor, halfA, halfK, HALF_PI);
                    }
                    else if (on == PieceRole.Post)
                    {
                        AddPair(anchor, halfK, 0.0f, 0.0f, 0.0f);
                        AddPair(anchor, 0.0f, halfK, HALF_PI, 0.0f);
                    }
                    break;

                case PieceRole.Post:
                    if (isOnPlate) AddCorners(anchor, halfA, a.Depth * 0.5f, 0.0f);
                    else if (on == PieceRole.Wall) AddPair(anchor, halfA, 0.0f, 0.0f, 0.0f);
                    else if (on == PieceRole.Post)
                    {
                        AddCross(anchor, _kind.PostSpan, 0.0f);
                        if (_kind.IsStacked) AddOnTop(anchor, 0.0f);
                    }
                    break;

                case PieceRole.Stair:
                    if (on == PieceRole.Floor && anchor.IsGrounded)
                    {
                        // 돌계단의 높은 쪽(+y)이 기단을 본다
                        AddCandidate(anchor, 0.0f, -a.Depth * 0.5f - halfDepth, 0.0f, 0.0f);
                        AddCandidate(anchor, 0.0f, a.Depth * 0.5f + halfDepth, PI, 0.0f);
                        AddCandidate(anchor, halfA + halfDepth, 0.0f, HALF_PI, 0.0f);
                        AddCandidate(anchor, -halfA - halfDepth, 0.0f, -HALF_PI, 0.0f);
                        for (float x = halfA - halfK; x > -halfA && a.Width - _kind.Width > 0.01f; x -= _kind.Width)
                        {
                            // 계단보다 넓은 변에는 끝에서부터 나란히 댈 수 있다
                            AddCandidate(anchor, x, -a.Depth * 0.5f - halfDepth, 0.0f, 0.0f);
                            AddCandidate(anchor, x, a.Depth * 0.5f + halfDepth, PI, 0.0f);
                        }
                    }
                    else if (on == PieceRole.Stair)
                    {
                        AddCandidate(anchor, 0.0f, -a.Depth * 0.5f - halfDepth, 0.0f, 0.0f);
                        AddPair(anchor, halfA + halfK, 0.0f, 0.0f, 0.0f);
                    }
                    break;

                case PieceRole.Roof:
                    if (on == PieceRole.Roof)
                    {
                        AddRoofJoints(anchor);
                    }
                    else if (_kind.Width == _kind.Depth)
                    {
                        AddSquareRoof(anchor, on, halfK);
                    }
                    else
                    {
                        AddLongRoof(anchor, on, halfK, halfDepth);
                    }
                    break;
            }
        }

        /// <summary>기준 지붕의 이어지는 쪽마다, 놓을 지붕의 이어지는 쪽을 마주 댄 후보를 넣는다.</summary>
        private void AddRoofJoints(Piece anchor)
        {
            if (anchor.Kind.IsThatched != _kind.IsThatched) return;

            // 이어지는 쪽의 끝까지 거리. 모든 지붕의 이어지는 쪽은 가로 절반만큼 떨어져 있다 (모퉁이지붕은 정사각형)
            float distance = (anchor.Kind.Width + _kind.Width) * 0.5f;
            float penalty = _kind.TurnSymmetry == 1 ? -ROOF_JOINT_BONUS : 0.0f;
            foreach (float arm in GetRoofArms(anchor.Kind))
            {
                float x = (float)Math.Cos(arm) * distance;
                float y = (float)Math.Sin(arm) * distance;
                foreach (float own in GetRoofArms(_kind)) AddCandidate(anchor, x, y, arm + PI - own, penalty);
            }
        }

        /// <summary>한 칸 x 두 칸 지붕을 기둥이나 벽 위에 얹는 후보를 넣는다. 앞뒤가 다른 지붕은 뒤집은 것도 넣는다.</summary>
        private void AddLongRoof(Piece anchor, PieceRole on, float halfK, float halfDepth)
        {
            for (int i = 0; i < 2 / _kind.TurnSymmetry; i++)
            {
                float turn = i * PI;
                if (on == PieceRole.Wall && anchor.Kind.IsCarrier)
                {
                    AddCandidate(anchor, 0.0f, 0.0f, turn, 0.0f);                       // 가운데 줄의 벽
                    AddPair(anchor, 0.0f, halfDepth, turn, 0.0f);                       // 앞뒤 벽
                    AddCorners(anchor, halfDepth * 0.5f, halfK, turn + HALF_PI);        // 옆벽 (한쪽에 두 장)
                }
                else if (on == PieceRole.Post)
                {
                    AddCorners(anchor, halfK, halfDepth, turn);
                    AddPair(anchor, halfK, 0.0f, turn, 0.0f);
                    AddCorners(anchor, halfDepth, halfK, turn + HALF_PI);
                    AddPair(anchor, 0.0f, halfK, turn + HALF_PI, 0.0f);
                }
            }
        }

        /// <summary>두 칸 x 두 칸 지붕을 기둥이나 벽 위에 얹는 후보를 넣는다. 놓을 수 있는 방향마다 하나씩이다.</summary>
        private void AddSquareRoof(Piece anchor, PieceRole on, float half)
        {
            for (int i = 0; i < 4 / _kind.TurnSymmetry; i++)
            {
                float turn = i * HALF_PI;
                if (on == PieceRole.Post)
                {
                    AddCorners(anchor, half, half, turn);           // 모퉁이의 기둥
                    AddCross(anchor, half, turn);                   // 변 가운데의 기둥
                }
                else if (on == PieceRole.Wall && anchor.Kind.IsCarrier)
                {
                    AddCorners(anchor, half * 0.5f, half, turn);    // 한 변에 벽이 두 장
                }
            }
        }

        /// <summary>지붕이 이어지는 쪽의 방향 (지붕의 +x 에서 잰 각도)</summary>
        private static float[] GetRoofArms(PieceKind kind)
        {
            switch (kind.RoofForm)
            {
                case RoofForm.Gable: return BOTH_ARMS;
                case RoofForm.Hip: return HIP_ARMS;
                case RoofForm.Corner: return CORNER_ARMS;
                default: return NO_ARMS;
            }
        }

        /// <summary>기준 조각 바로 위의 후보를 넣는다. 기준이 더 길면 양 끝에 맞춘 두 자리이다.</summary>
        /// <param name="slack">기준 조각이 놓을 조각보다 긴 길이의 절반 (m)</param>
        private void AddOnTop(Piece anchor, float slack)
        {
            if (slack > 0.01f) AddPair(anchor, slack, 0.0f, 0.0f, 0.0f);
            else AddCandidate(anchor, 0.0f, 0.0f, 0.0f, 0.0f);
        }

        /// <summary>더 넓은 바닥(월대)의 안쪽 네 칸과 바깥 네 변의 후보를 넣는다</summary>
        private void AddSmallerFloor(Piece anchor, float halfA, float halfK)
        {
            float slack = halfA - halfK;
            AddCorners(anchor, slack, slack, 0.0f);
            AddCorners(anchor, halfA + halfK, slack, 0.0f);
            AddCorners(anchor, slack, halfA + halfK, 0.0f);
        }

        /// <summary>(x, y) 와 그 반대쪽, 후보 두 개를 넣는다.</summary>
        private void AddPair(Piece anchor, float x, float y, float turn, float penalty)
        {
            AddCandidate(anchor, x, y, turn, penalty);
            AddCandidate(anchor, -x, -y, turn, penalty);
        }

        /// <summary>네 방향으로 distance 만큼 떨어진 후보 네 개를 넣는다.</summary>
        private void AddCross(Piece anchor, float distance, float turn)
        {
            AddPair(anchor, distance, 0.0f, turn, 0.0f);
            AddPair(anchor, 0.0f, distance, turn, 0.0f);
        }

        /// <summary>(±x, ±y) 후보 네 개를 넣는다.</summary>
        private void AddCorners(Piece anchor, float x, float y, float turn)
        {
            AddPair(anchor, x, y, turn, 0.0f);
            AddPair(anchor, x, -y, turn, 0.0f);
        }

        /// <summary>후보 하나를 월드 자리로 바꾸고 점수를 매겨 넣는다. 겨눈 자리에서 멀면 넣지 않는다.</summary>
        /// <param name="x">기준 조각 중심에서의 자리 (기준 조각의 가로 방향)</param>
        /// <param name="y">기준 조각 중심에서의 자리 (기준 조각의 세로 방향)</param>
        /// <param name="turn">기준 조각에 대한 회전 (라디안)</param>
        /// <param name="penalty">점수에 더하는 값</param>
        private void AddCandidate(Piece anchor, float x, float y, float turn, float penalty)
        {
            double cos = Math.Cos(anchor.Yaw);
            double sin = Math.Sin(anchor.Yaw);

            Candidate c;
            c.X = anchor.ZoneX * (double)_store.ZoneSize + anchor.LocalX + x * cos - y * sin;
            c.Y = anchor.ZoneY * (double)_store.ZoneSize + anchor.LocalY + x * sin + y * cos;
            c.Anchor = anchor;

            double dx = c.X - _aimX;
            double dy = c.Y - _aimY;
            float distance = (float)Math.Sqrt(dx * dx + dy * dy);
            if (distance > _snapDistance) return;

            // 앞뒤가 다른 벽(방문, 널문)은 어느 쪽이 바깥인지 사용자가 정한 방향을 따른다
            int turns = _kind.Role == PieceRole.Wall ? Math.Max(2, _kind.TurnSymmetry) : _kind.TurnSymmetry;

            // 돌려도 모양이 같은 각도 가운데 사용자가 정한 방향에 가장 가까운 것을 쓴다
            bool isSquare = _kind.TurnSymmetry == 4 || _kind.Role == PieceRole.Stair;      // 돌계단은 붙는 변이 방향을 정한다
            double symmetry = Math.PI * 2.0 / turns;
            double difference = Math.IEEERemainder(anchor.Yaw + turn - _aimYaw, symmetry);
            c.Yaw = (float)Math.IEEERemainder(_aimYaw + difference, Math.PI * 2.0);

            // 정사각형은 어느 변에 붙든 방향이 같으므로 방향 점수를 매기지 않는다
            float angleScore = isSquare ? 0.0f : ANGLE_PENALTY * (float)(Math.Abs(difference) / (Math.PI * 0.5));
            c.Score = distance + angleScore + penalty;
            if (_kind.Role == PieceRole.Roof) c.Score += UNSUPPORTED_PENALTY * CountUnsupportedCorners(c.X, c.Y, c.Yaw);
            _candidates.Add(c);
        }

        /// <summary>지붕의 네 모퉁이 가운데 기둥이나 벽이 받치지 않는 곳의 수</summary>
        private int CountUnsupportedCorners(double worldX, double worldY, float yaw)
        {
            double cos = Math.Cos(yaw);
            double sin = Math.Sin(yaw);
            int count = 0;

            for (int i = 0; i < 4; i++)
            {
                double x = ((i & 1) == 0 ? -0.5 : 0.5) * _kind.Width;
                double y = ((i & 2) == 0 ? -0.5 : 0.5) * _kind.Depth;
                if (!IsSupportedAt(worldX + x * cos - y * sin, worldY + x * sin + y * cos)) count++;
            }
            return count;
        }

        /// <summary>이 자리에서 `SUPPORT_RANGE` 안에 지붕을 받칠 수 있는 조각이 있는가</summary>
        private bool IsSupportedAt(double worldX, double worldY)
        {
            for (int i = 0; i < _near.Count; i++)
            {
                Piece piece = _near[i];
                if (!piece.Kind.IsCarrier) continue;

                double dx = worldX - piece.ZoneX * (double)_store.ZoneSize - piece.LocalX;
                double dy = worldY - piece.ZoneY * (double)_store.ZoneSize - piece.LocalY;
                double cos = Math.Cos(piece.Yaw);
                double sin = Math.Sin(piece.Yaw);

                if (Math.Abs(dx * cos + dy * sin) <= piece.Kind.Width * 0.5f + SUPPORT_RANGE
                    && Math.Abs(-dx * sin + dy * cos) <= piece.Kind.Depth * 0.5f + SUPPORT_RANGE) return true;
            }
            return false;
        }

        /// <summary>같은 방향의 같은 생김새가 이미 그 자리에 있는가</summary>
        private bool IsOccupied(Piece piece)
        {
            for (int i = 0; i < _near.Count; i++)
            {
                Piece other = _near[i];
                if (other.Kind.Role != piece.Kind.Role) continue;
                if (Math.Abs(other.TopZ - piece.TopZ) > SAME_SPOT_HEIGHT) continue;

                float dx = (other.ZoneX - piece.ZoneX) * _store.ZoneSize + other.LocalX - piece.LocalX;
                float dy = (other.ZoneY - piece.ZoneY) * _store.ZoneSize + other.LocalY - piece.LocalY;
                if (dx * dx + dy * dy > SAME_SPOT_DISTANCE * SAME_SPOT_DISTANCE) continue;

                if (piece.Kind.Width == piece.Kind.Depth) return true;   // 방향이 달라도 같은 자리이다
                if (Math.Abs(Math.Cos(other.Yaw - piece.Yaw)) > SAME_SPOT_COS) return true;
            }
            return false;
        }

        /// <summary>돌계단이 기단과 겹치는가. 기단이 이어진 안쪽 변에는 놓지 않는다</summary>
        private bool IsInsideFloor(Piece piece)
        {
            const float OVERLAP = 0.05f;    // 이보다 많이 겹쳐야 겹친 것으로 본다 (m)
            if (piece.Kind.Role != PieceRole.Stair) return false;

            Footprint area = Footprint.Of(piece, _store.ZoneSize);
            for (int i = 0; i < _near.Count; i++)
                if (_near[i].Kind.Role == PieceRole.Floor && area.IsOverlapping(Footprint.Of(_near[i], _store.ZoneSize), OVERLAP)) return true;
            return false;
        }

        /// <summary>
        /// 놓일 조각이 기준 조각과 높이로도 맞닿는가. 다른 층의 조각에 붙지 않게 거른다.
        /// - 벽에 붙인 기단과 지붕은 벽 위에 얹혀야 한다 (벽 밑동 옆의 기단은 옆 기단에 맞춘다)
        /// </summary>
        private static bool IsJoined(Piece anchor, Piece piece)
        {
            if (piece.BottomZ > anchor.TopZ + CONTACT_TOLERANCE) return false;
            if (anchor.BottomZ > piece.TopZ + CONTACT_TOLERANCE) return false;

            bool isOnTop = anchor.Kind.Role == PieceRole.Wall
                && (piece.Kind.Role == PieceRole.Floor || piece.Kind.Role == PieceRole.Roof);
            return !isOnTop || piece.TopZ > anchor.TopZ;
        }
    }
}