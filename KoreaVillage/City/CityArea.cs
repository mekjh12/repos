using Structures;
using System;
using System.Collections.Generic;

namespace KoreaVillage
{
    /// <summary>
    /// # 성벽이 두른 땅 (CityArea)
    /// 성벽의 점을 이은 다각형. 안인가, 성벽까지 얼마나 되는가, 안에 무엇이 있는가를 본다
    /// </summary>
    public sealed class CityArea
    {
        private const float GATE_REACH = 16.0f;     // 성벽의 줄 밖으로 더 보는 폭 (m). 성문의 육축과 성문 밖의 길까지 든다

        private readonly double[] _x;       // 점의 X (월드)
        private readonly double[] _y;       // 점의 Y (월드)

        /// <summary>가운데 X (월드)</summary>
        public double CenterX { get; }

        /// <summary>가운데 Y (월드)</summary>
        public double CenterY { get; }

        /// <summary>가운데에서 X 쪽으로 가장 먼 점까지 (m)</summary>
        public float ReachX { get; }

        /// <summary>가운데에서 Y 쪽으로 가장 먼 점까지 (m)</summary>
        public float ReachY { get; }

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="points">둘레의 점 (월드). 차례대로 잇고 끝에서 처음으로 돌아온다</param>
        public CityArea(IReadOnlyList<(double x, double y)> points)
        {
            if (points == null || points.Count < 3) throw new ArgumentException("점이 셋보다 적다", nameof(points));

            _x = new double[points.Count];
            _y = new double[points.Count];
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            for (int i = 0; i < points.Count; i++)
            {
                _x[i] = points[i].x;
                _y[i] = points[i].y;
                minX = Math.Min(minX, _x[i]);
                maxX = Math.Max(maxX, _x[i]);
                minY = Math.Min(minY, _y[i]);
                maxY = Math.Max(maxY, _y[i]);
            }
            CenterX = (minX + maxX) * 0.5;
            CenterY = (minY + maxY) * 0.5;
            ReachX = (float)(maxX - minX) * 0.5f;
            ReachY = (float)(maxY - minY) * 0.5f;
        }

        /// <summary>닫힌 성벽이 두른 땅</summary>
        public static CityArea Of(Rampart rampart)
        {
            List<(double x, double y)> points = new List<(double x, double y)>();
            for (int i = 0; i < rampart.PointCount; i++) points.Add((rampart.GetPoint(i).X, rampart.GetPoint(i).Y));
            return new CityArea(points);
        }

        /// <summary>성벽의 안인가</summary>
        public bool Contains(double x, double y)
        {
            bool isInside = false;
            for (int i = 0, k = _x.Length - 1; i < _x.Length; k = i++)
                if (_y[i] > y != _y[k] > y && x < (_x[k] - _x[i]) * (y - _y[i]) / (_y[k] - _y[i]) + _x[i]) isInside = !isInside;
            return isInside;
        }

        /// <summary>성벽의 줄까지의 거리 (m). 안팎을 가리지 않는다</summary>
        public float GetWallDistance(double x, double y)
        {
            double nearest = double.MaxValue;
            for (int i = 0, k = _x.Length - 1; i < _x.Length; k = i++)
            {
                double dx = _x[i] - _x[k], dy = _y[i] - _y[k];
                double t = Math.Max(0.0, Math.Min(1.0, ((x - _x[k]) * dx + (y - _y[k]) * dy) / (dx * dx + dy * dy)));
                double awayX = x - _x[k] - dx * t, awayY = y - _y[k] - dy * t;
                nearest = Math.Min(nearest, awayX * awayX + awayY * awayY);
            }
            return (float)Math.Sqrt(nearest);
        }

        /// <summary>안에 있는 궁의 부재와, 저절로 놓은 집과 부재를 모은다. 손으로 지은 집은 모으지 않는다.</summary>
        /// <param name="pieces">비우고 채운다</param>
        /// <param name="buildings">비우고 채운다</param>
        public void Collect(StructureStore store, List<Piece> pieces, List<Building> buildings)
        {
            double size = store.ZoneSize;
            store.CollectNear(CenterX, CenterY, ReachX + GATE_REACH * 2.0f, ReachY + GATE_REACH * 2.0f, pieces);
            pieces.RemoveAll(piece =>
            {
                bool isOurs = piece.IsGenerated ? piece.Kind.Role != PieceRole.Bridge : KoreaPieces.IsPalace(piece.Kind) || piece.Kind == KoreaPieces.Platform;
                return !isOurs || !IsNear(piece.ZoneX * size + piece.LocalX, piece.ZoneY * size + piece.LocalY);
            });
            store.CollectBuildingsNear(CenterX, CenterY, ReachX, ReachY, buildings);
            buildings.RemoveAll(building => !building.IsGenerated || !IsNear(building.ZoneX * size + building.LocalX, building.ZoneY * size + building.LocalY));
        }

        private bool IsNear(double x, double y)
        {
            return Contains(x, y) || GetWallDistance(x, y) < GATE_REACH * 2.0f;
        }
    }
}
