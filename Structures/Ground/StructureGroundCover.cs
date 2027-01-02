using Common.Abstractions;
using System;
using System.Collections.Generic;

namespace Structures
{
    /// <summary>
    /// # 구조물이 차지한 땅 (StructureGroundCover)
    /// 풀과 나무에게 비워야 할 자리를 알려 준다. 저장소에 올라와 있는 것만 본다
    ///
    /// | 대상 | 자리 | 여유 |
    /// |---|---|---|
    /// | 풀 | 땅에 닿는 부재마다. 건물은 이어 붙인 기단이라 몇 개뿐이다 | `GRASS_GAP` |
    /// | 나무 | 건물은 전체를 감싸는 사각형, 낱개는 땅에 닿는 부재마다 | `TREE_GAP`, 담장은 `FENCE_TREE_GAP` |
    /// | 흙바닥 | 밟아 다져진 땅. 지형이 그리고, 숲은 그 위의 나무를 치운다 | `IYardPainter` 가 정한다 |
    ///
    /// - 흙바닥은 그리는 데 시간이 걸린다. 존마다 한 번 그린 것을 기억해 두고 지형과 숲이 나눠 쓴다
    ///
    /// > 나무와 풀의 원본은 바꾸지 않는다. 구조물을 지우면 다시 나온다
    /// </summary>
    public sealed class StructureGroundCover : IGroundCover
    {
        private const float GRASS_GAP = 0.05f;          // 기단에서 이만큼 더 풀을 비운다 (m)
        private const float TREE_GAP = 2.5f;            // 집에서 이만큼 더 나무를 비운다 (m)
        private const float FENCE_TREE_GAP = 0.6f;      // 담장과 마당 살림에서 이만큼 더 나무를 비운다 (m)
        private const float ROCK_COVER = 0.9f;          // 바위가 땅을 덮는 정도. 가장자리에는 풀이 붙어 난다 (바위의 크기에 대한 비율)
        private const float BRIDGE_COVER = 1.45f;       // 풀이 나지 않는 타원의 크기 (다리의 조각에 대한 비율). 네모의 모퉁이까지 덮는다
        private const int YARD_CACHE_SIDE = 8;          // 흙바닥을 기억하는 존의 한 변의 수. 근거리 지형과 숲의 7×7 존보다 커야 서로 밀어내지 않는다 (2의 거듭제곱)

        /// <summary>기억해 둔 존 하나의 흙바닥</summary>
        private struct YardPage
        {
            public int ZoneX;       // 존 X
            public int ZoneY;       // 존 Y
            public int Version;     // 그릴 때의 버전 (0 = 비어 있음)
            public bool HasSoil;    // 흙이 있는가
            public byte[] Mask;     // 그림 (흙이 있을 때만 쓴다)
        }

        private readonly StructureStore _store;                                 // 구조물 저장소
        private readonly IYardPainter _yards;                                   // 흙바닥을 그리는 것 (null = 흙바닥 없음)
        private readonly List<Piece> _pieces = new List<Piece>();               // 둘레의 조각 (재사용)
        private readonly List<Building> _buildings = new List<Building>();      // 둘레의 건물 (재사용)
        private readonly YardPage[] _yardPages = new YardPage[YARD_CACHE_SIDE * YARD_CACHE_SIDE];      // 기억해 둔 흙바닥. 존 좌표의 아래 비트가 칸 번호이다

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="store">구조물 저장소</param>
        /// <param name="yards">흙바닥을 그리는 것. null 이면 흙바닥이 없다</param>
        public StructureGroundCover(StructureStore store, IYardPainter yards)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _yards = yards;
        }

        /// <summary>땅에 닿는 부재의 자리를 덧붙인다. (풀)</summary>
        public void CollectBases(float worldX, float worldY, float reach, List<GroundRect> output)
        {
            _store.CollectNear(worldX, worldY, reach, reach, _pieces);
            for (int i = 0; i < _pieces.Count; i++)
                if (_pieces[i].IsGrounded || _pieces[i].Kind.Role == PieceRole.Bridge) output.Add(_pieces[i].Kind.IsRock || _pieces[i].Kind.Role == PieceRole.Bridge ? ToRockRect(_pieces[i]) : ToRect(Footprint.Of(_pieces[i], _store.ZoneSize), GRASS_GAP));

            _store.CollectBuildingsNear(worldX, worldY, reach, reach, _buildings);
            for (int i = 0; i < _buildings.Count; i++) AddBuildingBases(_buildings[i], output);
        }

        /// <summary>길이 지날 수 없는 자리와, 뚫린 곳, 다리를 덧붙인다. 저절로 난 바위는 길을 놓으면 비켜나므로 넣지 않는다. (길 찾기)</summary>
        /// <param name="obstacles">집, 담, 살림</param>
        /// <param name="openings">그 가운데 길이 지날 만큼 넓게 뚫린 곳 (성문)</param>
        /// <param name="bridges">다리</param>
        public void CollectObstacles(double worldX, double worldY, float extentX, float extentY, List<GroundRect> obstacles, List<GroundRect> openings, List<GroundRect> bridges)
        {
            const float ROAD_OPENING = 4.0f;    // 이보다 넓게 뚫려야 길이 지난다 (m)
            const float FLAT = 0.05f;           // 이보다 낮은 부재는 막지 않는다 (m). 다진 마당
            const float APPROACH = 3.0f;        // 뚫린 곳의 앞뒤로 더 비우는 거리 (m)
            _store.CollectNear(worldX, worldY, extentX, extentY, _pieces);
            foreach (Piece piece in _pieces)
            {
                Footprint area = Footprint.Of(piece, _store.ZoneSize);
                if (piece.Kind.Role == PieceRole.Bridge)
                {
                    bridges.Add(ToRect(area, 0.0f));
                    continue;
                }
                if (!piece.IsGrounded || piece.Kind.Rise < FLAT) continue;
                obstacles.Add(ToRect(area, 0.0f));
                if (piece.Kind.OpeningWidth >= ROAD_OPENING)
                    openings.Add(ToRect(new Footprint(area.X, area.Y, piece.Kind.OpeningWidth, area.HalfY * 2.0f + APPROACH * 2.0f, area.Yaw), 0.0f));
            }

            _store.CollectBuildingsNear(worldX, worldY, extentX, extentY, _buildings);
            foreach (Building building in _buildings) obstacles.Add(ToRect(Footprint.Of(building, _store.ZoneSize), 0.0f));
        }

        /// <summary>저절로 난 바위의 자리를 덧붙인다. (풀)</summary>
        public void CollectWildRocks(float worldX, float worldY, float reach, List<GroundRect> output)
        {
            if (_store.Wild == null) return;

            _store.Wild.CollectNear(worldX, worldY, reach, reach, _pieces);
            for (int i = 0; i < _pieces.Count; i++) output.Add(ToRockRect(_pieces[i]));
        }

        /// <summary>존의 저절로 난 바위가 바뀔 때마다 달라지는 값</summary>
        public int GetWildRockVersion(int zoneX, int zoneY)
        {
            return _store.Wild?.FindZone(zoneX, zoneY)?.Version ?? 0;
        }

        /// <summary>존 안에서 나무가 없어야 하는 자리를 채운다.</summary>
        public void CollectTreeless(int zoneX, int zoneY, List<GroundRect> output)
        {
            output.Clear();
            float half = _store.ZoneSize * 0.5f;
            double centerX = (zoneX + 0.5) * _store.ZoneSize;
            double centerY = (zoneY + 0.5) * _store.ZoneSize;
            float reach = half + TREE_GAP;

            _store.CollectNear(centerX, centerY, reach, reach, _pieces);
            for (int i = 0; i < _pieces.Count; i++)
            {
                bool isBridge = _pieces[i].Kind.Role == PieceRole.Bridge;        // 상판은 땅에 닿지 않지만 그 밑에서 나무와 갈대가 뚫고 나오면 안 된다
                if (!_pieces[i].IsGrounded && !isBridge) continue;
                bool isYard = _pieces[i].Kind.IsFence || _pieces[i].Kind.Role == PieceRole.Prop || _pieces[i].Kind.IsRock || isBridge;
                output.Add(ToRect(Footprint.Of(_pieces[i], _store.ZoneSize), isYard ? FENCE_TREE_GAP : TREE_GAP));
            }

            _store.CollectBuildingsNear(centerX, centerY, reach, reach, _buildings);
            for (int i = 0; i < _buildings.Count; i++) output.Add(ToRect(Footprint.Of(_buildings[i], _store.ZoneSize), TREE_GAP));
        }

        /// <summary>존의 흙바닥을 그림으로 채운다. 흙이 없으면 false 이고 그림은 건드리지 않는다. 바뀌지 않은 존은 기억해 둔 것을 준다.</summary>
        public bool FillYards(int zoneX, int zoneY, byte[] mask, int pixels)
        {
            if (_yards == null) return false;

            int version = GetVersion(zoneX, zoneY);
            if (version == 0) return false;     // 둘레에 올라온 존이 없다

            int index = (zoneY & (YARD_CACHE_SIDE - 1)) * YARD_CACHE_SIDE + (zoneX & (YARD_CACHE_SIDE - 1));
            YardPage page = _yardPages[index];
            int length = pixels * pixels;
            bool isKnown = page.Version == version && page.ZoneX == zoneX && page.ZoneY == zoneY && (!page.HasSoil || page.Mask.Length == length);
            if (!isKnown)
            {
                if (page.Mask == null || page.Mask.Length != length) page.Mask = new byte[length];
                page.ZoneX = zoneX;
                page.ZoneY = zoneY;
                page.Version = version;
                page.HasSoil = _yards.Fill(zoneX, zoneY, page.Mask, pixels);
                _yardPages[index] = page;
            }
            if (page.HasSoil) Buffer.BlockCopy(page.Mask, 0, mask, 0, length);
            return page.HasSoil;
        }

        /// <summary>
        /// 그 자리에 마당이나 고샅의 흙이 드러난 정도 (0 ~ 1). 땅을 그리려고 만들어 둔 그림만 읽으므로 싸다. 그림이 아직 없으면 0.
        /// </summary>
        public float GetSoil(double worldX, double worldY)
        {
            int zoneX = _store.ToZone(worldX), zoneY = _store.ToZone(worldY);
            YardPage page = _yardPages[(zoneY & (YARD_CACHE_SIDE - 1)) * YARD_CACHE_SIDE + (zoneX & (YARD_CACHE_SIDE - 1))];
            if (page.Version == 0 || page.ZoneX != zoneX || page.ZoneY != zoneY || !page.HasSoil) return 0.0f;

            int pixels = (int)Math.Round(Math.Sqrt(page.Mask.Length));
            float scale = (pixels - 1) / (float)_store.ZoneSize;
            int x = Math.Max(0, Math.Min(pixels - 1, (int)((worldX - zoneX * (double)_store.ZoneSize) * scale + 0.5)));
            int y = Math.Max(0, Math.Min(pixels - 1, (int)((worldY - zoneY * (double)_store.ZoneSize) * scale + 0.5)));
            return page.Mask[y * pixels + x] / 255.0f;
        }

        /// <summary>존과 이웃 여덟 존의 내용이 바뀔 때마다 달라지는 값</summary>
        public int GetVersion(int zoneX, int zoneY)
        {
            int version = 0;
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    StructureZone zone = _store.FindZone(zoneX + dx, zoneY + dy);
                    unchecked { version = version * 31 + (zone != null ? zone.Version : 0); }
                }
            }
            return version;
        }

        /// <summary>건물의 이어 붙인 기단 가운데 땅에 닿는 것을 덧붙인다.</summary>
        private void AddBuildingBases(Building building, List<GroundRect> output)
        {
            IReadOnlyList<PieceRun> runs = building.Blueprint.Runs;
            for (int i = 0; i < runs.Count; i++)
            {
                if (!runs[i].IsGrounded) continue;

                Footprint area = runs[i].GetFootprint();
                float x = (float)area.X - Blueprint.ORIGIN;
                float y = (float)area.Y - Blueprint.ORIGIN;
                building.RotateToWorld(ref x, ref y);
                output.Add(ToRect(new Footprint(
                    building.ZoneX * (double)_store.ZoneSize + building.LocalX + x,
                    building.ZoneY * (double)_store.ZoneSize + building.LocalY + y,
                    area.HalfX * 2.0f, area.HalfY * 2.0f, building.Yaw + area.Yaw), GRASS_GAP));
            }
        }

        private GroundRect ToRockRect(Piece rock)
        {
            GroundRect rect = ToRect(Footprint.Of(rock, _store.ZoneSize), 0.0f);
            float cover = rock.Kind.Role == PieceRole.Bridge ? BRIDGE_COVER : ROCK_COVER;
            rect.HalfX *= cover;
            rect.HalfY *= cover;
            rect.IsRock = true;
            return rect;
        }

        private static GroundRect ToRect(Footprint area, float gap)
        {
            return new GroundRect
            {
                X = (float)area.X,
                Y = (float)area.Y,
                Cos = (float)Math.Cos(area.Yaw),
                Sin = (float)Math.Sin(area.Yaw),
                HalfX = area.HalfX + gap,
                HalfY = area.HalfY + gap
            };
        }
    }
}