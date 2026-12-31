using Common.Abstractions;
using System;
using System.Collections.Generic;

namespace Structures
{
    /// <summary>
    /// # 먼 마을의 흙바닥 (StructureFarYards)
    /// 저장된 존을 백그라운드에서 읽어, 가까운 땅과 같은 식(`IYardPainter`)으로 흙바닥을 그린 뒤 성긴 그림으로 줄인다
    ///
    /// - 타일 하나(존 4 × 4)와 바로 둘레의 존을 한꺼번에 읽는다. 저장소(`StructureStore`)는 건드리지 않고 따로 하나를 만들어 쓴다
    /// - 집을 짓거나 지우면 저장한 뒤에 그 타일과 이웃 타일의 버전이 바뀐다
    /// </summary>
    public sealed class StructureFarYards : IFarYards
    {
        private const int ZONES = StructureFarStreamer.ZONES_PER_TILE;      // 타일 한 변의 존 수
        private const int BORDER = 1;               // 타일의 밖으로 더 읽는 존. 이웃 존의 담장과 고샅이 넘어온다

        private readonly StructureStreamer _streamer;                       // 저장된 존을 읽는 곳
        private readonly int _zoneSize;                                     // 존 한 변 (m)
        private readonly Dictionary<(int, int), int> _versions = new Dictionary<(int, int), int>();     // 타일 -> 바뀐 횟수
        private readonly Func<StructureStore, IYardPainter> _createPainter;     // 저장소의 흙바닥을 그리는 것을 만든다
        private byte[] _mask;                       // 존 하나의 흙바닥 (1 m 간격, 재사용)

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="streamer">구조물 스트리머</param>
        /// <param name="zoneSize">존 한 변의 길이 (m)</param>
        /// <param name="createPainter">저장소를 받아 그 흙바닥을 그리는 것을 만든다. 백그라운드에서 부른다</param>
        public StructureFarYards(StructureStreamer streamer, int zoneSize, Func<StructureStore, IYardPainter> createPainter)
        {
            _streamer = streamer ?? throw new ArgumentNullException(nameof(streamer));
            _zoneSize = zoneSize;
            _createPainter = createPainter ?? throw new ArgumentNullException(nameof(createPainter));
            _streamer.ZoneSaved += OnZoneSaved;
        }

        /// <summary>타일의 내용이 바뀔 때마다 달라지는 값</summary>
        public int GetVersion(int tileX, int tileY) => _versions.TryGetValue((tileX, tileY), out int version) ? version : 0;

        /// <summary>타일의 흙바닥을 그린다. 흙이 하나도 없으면 false. (백그라운드)</summary>
        public bool Fill(int tileX, int tileY, byte[] cover, int pixels)
        {
            StructureStore store = new StructureStore(_zoneSize);
            bool isEmpty = true;
            for (int y = -BORDER; y < ZONES + BORDER; y++)
                for (int x = -BORDER; x < ZONES + BORDER; x++)
                {
                    StructureZone zone = _streamer.ReadSavedZone(tileX * ZONES + x, tileY * ZONES + y);
                    if (zone == null) continue;
                    store.AddZone(zone);
                    isEmpty = false;
                }
            if (isEmpty) return false;

            Array.Clear(cover, 0, pixels * pixels);
            int side = _zoneSize + 1;
            if (_mask == null) _mask = new byte[side * side];
            IYardPainter yards = _createPainter(store);
            bool hasSoil = false;
            for (int y = 0; y < ZONES; y++)
                for (int x = 0; x < ZONES; x++)
                {
                    if (!yards.Fill(tileX * ZONES + x, tileY * ZONES + y, _mask, side)) continue;
                    Shrink(cover, pixels, x * pixels / ZONES, y * pixels / ZONES, pixels / ZONES);
                    hasSoil = true;
                }
            return hasSoil;
        }

        /// <summary>존 하나의 흙바닥을 줄여 그림의 제자리에 넣는다.</summary>
        /// <param name="left">넣을 자리의 왼쪽 텍셀</param>
        /// <param name="bottom">넣을 자리의 아래 텍셀</param>
        /// <param name="size">존 하나가 차지하는 텍셀 수</param>
        private void Shrink(byte[] cover, int pixels, int left, int bottom, int size)
        {
            int step = _zoneSize / size, side = _zoneSize + 1;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float sum = 0.0f;
                    for (int j = 0; j < step; j++)
                        for (int i = 0; i < step; i++) sum += GetWeight(_mask[(y * step + j) * side + x * step + i]);
                    cover[(bottom + y) * pixels + left + x] = (byte)(sum * 255.0f / (step * step) + 0.5f);
                }
        }

        /// <summary>흙이 드러난 정도 (0 ~ 1). `inc_yard_ground.glsl` 의 `YardWeight` 에서 노이즈를 뺀 것과 같게</summary>
        private static float GetWeight(byte mask)
        {
            float t = Math.Max(0.0f, Math.Min(1.0f, (mask / 255.0f - 0.30f) / 0.40f));
            return t * t * (3.0f - 2.0f * t);
        }

        /// <summary>존을 저장했다. 그 존과 이웃 존이 든 타일의 버전을 올린다.</summary>
        private void OnZoneSaved(int zoneX, int zoneY)
        {
            int firstX = ToTile(zoneX - BORDER), lastX = ToTile(zoneX + BORDER), firstY = ToTile(zoneY - BORDER), lastY = ToTile(zoneY + BORDER);
            for (int y = firstY; y <= lastY; y++)
                for (int x = firstX; x <= lastX; x++) _versions[(x, y)] = GetVersion(x, y) + 1;
        }

        private static int ToTile(int zone) => (int)Math.Floor(zone / (double)ZONES);
    }
}
