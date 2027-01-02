using System;
using System.Collections.Generic;

namespace Structures
{
    /// <summary>
    /// # 부재 이어 붙이기 (PieceRunMerger)
    /// 조각 목록을 멀리서 그릴 몇 개의 `PieceRun` 으로 줄인다. 상태가 없어 어느 스레드에서나 부를 수 있다
    ///
    /// 1. 멀리서 보이지 않는 것을 뺀다: 마루, 난간, 돌계단, 작은 살림, 벽 끝에 붙은 기둥
    /// 2. 종류, 높이, 방향이 같은 것끼리 모은다. 뒤집어도 모양이 같은 것은 같은 방향으로 본다
    /// 3. 한 줄에서 빈틈없이 이어진 것을 하나로 잇는다. 기단은 길이가 같은 줄끼리 한 번 더 잇는다
    ///
    /// > 텍스처는 미터 단위 위치에서 구하므로 늘여도 무늬가 커지지 않는다
    /// </summary>
    internal static class PieceRunMerger
    {
        private const float JOIN_GAP = 0.05f;       // 이만큼 어긋나거나 벌어져도 이어진 것으로 본다 (m)
        private const float LEVEL_STEP = 0.05f;     // 높이를 나누는 간격 (m)
        private const float FAR_PROP_AREA = 4.0f;   // 앞에서 본 넓이가 이보다 작은 살림은 멀리서 뺀다 (m2)
        private const int YAW_STEPS = 360;          // 한 주기를 나누는 방향의 수 (팔작지붕 1 도, 벽과 기와지붕 0.5 도, 기단 0.25 도)

        /// <summary>같은 방향으로 늘어놓은 조각 하나, 또는 이어 붙인 한 줄</summary>
        private struct Strip
        {
            public double U;            // 첫 조각의 중심 (가로 방향, m)
            public double V;            // 중심 (세로 방향, m)
            public int CountX;          // 가로로 이은 수
            public int CountY;          // 세로로 이은 수
            public float BottomZ;       // 가장 깊은 기초 바닥
        }

        /// <summary>조각들을 이어 붙인다. 자리와 높이는 조각의 좌표 그대로이다.</summary>
        /// <param name="pieces">조각. 주인 존이 모두 같아야 한다</param>
        public static List<PieceRun> Merge(IReadOnlyList<Piece> pieces)
        {
            Dictionary<(int, int, int, bool), List<Piece>> groups = new Dictionary<(int, int, int, bool), List<Piece>>();
            for (int i = 0; i < pieces.Count; i++)
            {
                Piece piece = pieces[i];
                if (piece.Kind.IsRock || piece.Kind.Role == PieceRole.Bridge) continue;     // 바위와 다리는 멀리서 그리지 않는다
                if (piece.Kind.Look.IsIndoor) continue;
                if (piece.Kind.Role == PieceRole.Deck || piece.Kind.Role == PieceRole.Rail || piece.Kind.Role == PieceRole.Stair) continue;
                if (piece.Kind.Role == PieceRole.Prop && piece.Kind.Width * piece.Kind.Rise < FAR_PROP_AREA) continue;
                if (piece.Kind.Role == PieceRole.Post && IsHiddenByWall(piece, pieces)) continue;

                (int kind, int level, int yaw, bool isGrounded) key = (piece.Kind.Id, (int)Math.Round(piece.TopZ / LEVEL_STEP), GetYawStep(piece), piece.IsGrounded);
                if (!groups.TryGetValue(key, out List<Piece> group)) groups.Add(key, group = new List<Piece>());
                group.Add(piece);
            }

            List<PieceRun> runs = new List<PieceRun>();
            foreach (List<Piece> group in groups.Values) MergeGroup(group, runs);
            return runs;
        }

        /// <summary>종류, 높이, 방향이 같은 조각들을 이어 붙여 runs 에 더한다.</summary>
        private static void MergeGroup(List<Piece> group, List<PieceRun> runs)
        {
            Piece first = group[0];
            PieceKind kind = first.Kind;
            double cos = Math.Cos(first.Yaw);
            double sin = Math.Sin(first.Yaw);

            List<Strip> strips = new List<Strip>(group.Count);
            for (int i = 0; i < group.Count; i++)
            {
                double dx = group[i].LocalX - first.LocalX;
                double dy = group[i].LocalY - first.LocalY;
                strips.Add(new Strip { U = dx * cos + dy * sin, V = -dx * sin + dy * cos, CountX = 1, CountY = 1, BottomZ = group[i].BottomZ });
            }

            if (!kind.IsSingle) strips = JoinRows(strips, kind.Width);
            if (kind.Role == PieceRole.Floor) strips = JoinColumns(strips, kind.Depth);

            for (int i = 0; i < strips.Count; i++)
            {
                double u = strips[i].U + (strips[i].CountX - 1) * 0.5 * kind.Width;
                double v = strips[i].V + (strips[i].CountY - 1) * 0.5 * kind.Depth;
                runs.Add(new PieceRun
                {
                    Kind = kind,
                    LocalX = (float)(first.LocalX + u * cos - v * sin),
                    LocalY = (float)(first.LocalY + u * sin + v * cos),
                    TopZ = first.TopZ,
                    BottomZ = strips[i].BottomZ,
                    Yaw = first.Yaw,
                    CountX = strips[i].CountX,
                    CountY = strips[i].CountY,
                    IsGrounded = first.IsGrounded
                });
            }
        }

        /// <summary>세로 자리가 같은 것을 가로로 잇는다. 똑같은 자리에 겹친 것은 하나로 본다.</summary>
        private static List<Strip> JoinRows(List<Strip> strips, float width)
        {
            strips.Sort((a, b) => a.V.CompareTo(b.V));
            List<Strip> result = new List<Strip>();
            for (int begin = 0; begin < strips.Count;)
            {
                int end = begin + 1;
                while (end < strips.Count && strips[end].V - strips[begin].V < JOIN_GAP) end++;
                strips.Sort(begin, end - begin, Comparer<Strip>.Create((a, b) => a.U.CompareTo(b.U)));

                Strip row = strips[begin];
                for (int i = begin + 1; i < end; i++)
                {
                    double gap = strips[i].U - (row.U + row.CountX * width);     // 바로 옆이면 0, 같은 자리이면 -width
                    if (gap >= JOIN_GAP)
                    {
                        result.Add(row);
                        row = strips[i];
                        continue;
                    }
                    if (gap > -JOIN_GAP) row.CountX++;
                    else if (gap > JOIN_GAP - width)
                    {
                        // 어중간하게 겹친 것은 잇지 않고 따로 둔다
                        result.Add(strips[i]);
                        continue;
                    }
                    row.BottomZ = Math.Min(row.BottomZ, strips[i].BottomZ);
                }
                result.Add(row);
                begin = end;
            }
            return result;
        }

        /// <summary>가로 자리와 길이가 같은 줄을 세로로 잇는다.</summary>
        private static List<Strip> JoinColumns(List<Strip> strips, float depth)
        {
            strips.Sort((a, b) =>
            {
                int order = Math.Round(a.U / JOIN_GAP).CompareTo(Math.Round(b.U / JOIN_GAP));
                if (order == 0) order = a.CountX.CompareTo(b.CountX);
                return order != 0 ? order : a.V.CompareTo(b.V);
            });

            List<Strip> result = new List<Strip>();
            for (int i = 0; i < strips.Count; i++)
            {
                int last = result.Count - 1;
                if (last >= 0 && result[last].CountX == strips[i].CountX && Math.Abs(result[last].U - strips[i].U) < JOIN_GAP
                    && Math.Abs(strips[i].V - (result[last].V + result[last].CountY * depth)) < JOIN_GAP)
                {
                    Strip joined = result[last];
                    joined.CountY++;
                    joined.BottomZ = Math.Min(joined.BottomZ, strips[i].BottomZ);
                    result[last] = joined;
                }
                else
                {
                    result.Add(strips[i]);
                }
            }
            return result;
        }

        /// <summary>기둥이 같은 높이의 벽이나 문의 끝에 붙어 있는가. 멀리서는 벽만으로 충분하다</summary>
        private static bool IsHiddenByWall(Piece post, IReadOnlyList<Piece> pieces)
        {
            const float LEVEL_RANGE = 0.1f;     // 이 안의 높이 차이는 같은 층으로 본다 (m)

            Footprint area = Footprint.Of(post, 0);
            for (int i = 0; i < pieces.Count; i++)
            {
                Piece other = pieces[i];
                if (other.Kind.Role != PieceRole.Wall || other.Kind.IsFence || Math.Abs(other.TopZ - post.TopZ) > LEVEL_RANGE) continue;
                if (area.IsOverlapping(Footprint.Of(other, 0), -JOIN_GAP)) return true;
            }
            return false;
        }

        /// <summary>방향을 정수로 나눈 값. 모양이 같아지는 각도만큼 돌리면 같은 값이다 (`PieceKind.TurnSymmetry`)</summary>
        private static int GetYawStep(Piece piece)
        {
            double period = Math.PI * 2.0 / piece.Kind.TurnSymmetry;
            double yaw = piece.Yaw - Math.Floor(piece.Yaw / period) * period;
            return (int)Math.Round(yaw / period * YAW_STEPS) % YAW_STEPS;
        }
    }
}