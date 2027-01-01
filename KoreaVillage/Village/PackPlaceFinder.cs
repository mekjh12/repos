using System;
using System.Collections.Generic;
using Structures;

namespace KoreaVillage
{
    /// <summary>
    /// # 짐을 싣고 내리는 곳 (PackPlaceFinder)
    /// 사람 앞에 짐을 쌓아 두는 곳이 있는지 찾는다
    ///
    /// | 곳 | 싣는 짐 |
    /// |---|---|
    /// | 장작더미 | 장작 |
    /// | 짚가리 | 볏단 |
    /// | 헛간, 곳간 | 볏섬 |
    ///
    /// ---
    /// > 쌓아 둔 것은 줄거나 늘지 않는다. 구조물을 바꾸지 않으므로 저장할 것도 없다
    /// ! 메인 스레드 전용이다
    /// </summary>
    public sealed class PackPlaceFinder
    {
        private const float PILE_REACH = 1.3f;          // 더미의 둘레에서 이 거리 안에 서야 한다 (m)
        private const float BARN_REACH = 1.9f;          // 헛간과 곳간의 둘레에서 이 거리 안에 서야 한다 (m). 처마 밑이다
        private const float MIN_FACING = 0.35f;         // 보는 쪽과 그곳 사이 각의 코사인이 이보다 커야 한다
        private const float INSIDE = 0.05f;             // 이보다 가까우면 안에 들어선 것으로 본다 (m). 어느 쪽을 보아도 된다

        private readonly StructureStore _store;                                 // 구조물 저장소
        private readonly List<Piece> _pieces = new List<Piece>(32);             // 둘레의 조각 (재사용)
        private readonly List<Building> _buildings = new List<Building>();      // 둘레의 건물 (재사용)
        private readonly Dictionary<Blueprint, bool> _barns = new Dictionary<Blueprint, bool>();      // 헛간이나 곳간의 도면인가

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        public PackPlaceFinder(StructureStore store)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
        }

        /// <summary>
        /// 앞에 있는 가장 가까운 곳에서 싣는 짐. 없으면 `PackLoad.None`.
        /// </summary>
        /// <param name="worldX">사람의 X (월드)</param>
        /// <param name="worldY">사람의 Y (월드)</param>
        /// <param name="dirX">보는 쪽 X (수평, 길이 1)</param>
        /// <param name="dirY">보는 쪽 Y</param>
        public PackLoad FindNear(double worldX, double worldY, float dirX, float dirY)
        {
            PackLoad found = PackLoad.None;
            float best = float.MaxValue;

            _store.CollectNear(worldX, worldY, PILE_REACH, PILE_REACH, _pieces);
            for (int i = 0; i < _pieces.Count; i++)
            {
                PackLoad load = _pieces[i].Kind == KoreaPieces.Firewood ? PackLoad.Firewood : _pieces[i].Kind == KoreaPieces.Haystack ? PackLoad.Straw : PackLoad.None;
                if (load != PackLoad.None && IsInFront(Footprint.Of(_pieces[i], _store.ZoneSize), worldX, worldY, dirX, dirY, PILE_REACH, ref best)) found = load;
            }

            _store.CollectBuildingsNear(worldX, worldY, BARN_REACH, BARN_REACH, _buildings);
            for (int i = 0; i < _buildings.Count; i++)
                if (IsBarn(_buildings[i].Blueprint) && IsInFront(Footprint.Of(_buildings[i], _store.ZoneSize), worldX, worldY, dirX, dirY, BARN_REACH, ref best)) found = PackLoad.Rice;
            return found;
        }

        private bool IsBarn(Blueprint blueprint)
        {
            if (_barns.TryGetValue(blueprint, out bool isBarn)) return isBarn;

            HouseRole role = VillageBlueprints.Classify(blueprint);
            isBarn = role == HouseRole.Barn || role == HouseRole.Storehouse;
            _barns.Add(blueprint, isBarn);
            return isBarn;
        }

        /// <summary>네모의 가장 가까운 점이 reach 안이고 보는 쪽에 있는가. 지금까지의 것보다 가까우면 best 를 바꾸고 true.</summary>
        private static bool IsInFront(Footprint area, double worldX, double worldY, float dirX, float dirY, float reach, ref float best)
        {
            float cos = (float)Math.Cos(area.Yaw), sin = (float)Math.Sin(area.Yaw);
            float dx = (float)(worldX - area.X), dy = (float)(worldY - area.Y);
            float x = dx * cos + dy * sin, y = -dx * sin + dy * cos;                // 네모의 축으로 본 사람의 자리
            float toX = Math.Max(-area.HalfX, Math.Min(area.HalfX, x)) - x;
            float toY = Math.Max(-area.HalfY, Math.Min(area.HalfY, y)) - y;
            float distance = (float)Math.Sqrt(toX * toX + toY * toY);
            if (distance > reach || distance >= best) return false;

            float facing = (toX * (dirX * cos + dirY * sin) + toY * (-dirX * sin + dirY * cos)) / Math.Max(distance, 1.0e-4f);
            if (distance > INSIDE && facing < MIN_FACING) return false;

            best = distance;
            return true;
        }
    }
}
