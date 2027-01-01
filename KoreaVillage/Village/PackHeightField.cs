using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using Terrain.Edit;
using Terrain.Farm;
using Terrain.Streamer;
using Structures;

namespace KoreaVillage
{
    /// <summary>
    /// # 고도 파일에서 바로 읽는 높이 (PackHeightField)
    /// 고도 pack 의 타일을 필요할 때 읽어 높이를 준다. 지형이 화면에 올라오지 않은 먼 곳에도 마을을 놓기 위한 것이다
    ///
    /// - 존(`near_elev.pack`)과 중거리 타일(`mid_elev_low.pack`)에 함께 쓴다
    /// - 존은 강(`RiverBed`)과 논밭(`FarmGround`)에 맞춰 닦고, 곡괭이로 판 곳(`.edit`)도 더한다
    ///
    /// ! 높이를 섞는 방법은 `ZoneStreamer.SampleHeight` 와, 닦는 차례는 `ZoneStreamer.ShapeGround` 와 같아야 한다. 다르면 집이 뜨거나 묻힌다
    /// > 한 번에 한 스레드에서만 쓴다
    /// </summary>
    internal sealed class PackHeightField
    {
        private const int MAX_FREE = 32;                // 다시 쓰려고 남겨 두는 배열의 최대 수

        private readonly TilePackReader _pack;          // 고도 (R32f)
        private readonly int _tileSize;                 // 타일 한 변 (m)
        private readonly int _pixels;                   // 타일 한 변의 텍셀 수
        private readonly FarmStore _farms;              // 논밭 (null = 닦지 않는다)
        private readonly IZoneShaper _river;            // 강 (null = 다듬지 않는다)
        private readonly string _editFolder;            // 지형 편집 폴더 (null = 편집을 보지 않는다)
        private readonly Dictionary<(int, int), float[]> _tiles
            = new Dictionary<(int, int), float[]>();    // 읽은 타일. 없는 타일은 null 로 적어 둔다
        private readonly Stack<float[]> _free = new Stack<float[]>();   // 다시 쓸 배열

        /// <summary>
        /// 생성자
        /// </summary>
        /// <param name="pack">고도 pack</param>
        /// <param name="tileSize">타일 한 변의 길이 (m)</param>
        /// <param name="pixels">타일 한 변의 텍셀 수</param>
        /// <param name="editFolder">높이에 더할 지형 편집의 폴더 (존만). 없으면 null</param>
        /// <param name="farms">땅을 닦을 논밭 (존만). 없으면 null</param>
        /// <param name="river">수면에 맞춰 땅을 다듬는 것 (존만). 없으면 null</param>
        public PackHeightField(TilePackReader pack, int tileSize, int pixels, string editFolder, FarmStore farms = null, IZoneShaper river = null)
        {
            _pack = pack ?? throw new ArgumentNullException(nameof(pack));
            _tileSize = tileSize;
            _pixels = pixels;
            _farms = farms;
            _river = river;
            if (editFolder != null && Directory.Exists(editFolder)) _editFolder = editFolder;
        }

        /// <summary>그 자리의 타일이 파일에 있는가</summary>
        public bool HasTile(double worldX, double worldY)
        {
            return _pack.HasTile(ToTile(worldX), ToTile(worldY));
        }

        /// <summary>높이 (m). 타일이 없거나 읽지 못했으면 null</summary>
        public float? Sample(double worldX, double worldY)
        {
            int tileX = ToTile(worldX), tileY = ToTile(worldY);
            if (!_tiles.TryGetValue((tileX, tileY), out float[] heights))
            {
                heights = ReadTile(tileX, tileY);
                _tiles.Add((tileX, tileY), heights);
            }
            if (heights == null) return null;

            // 코너 정렬: 타일 한 변이 텍셀 [0, _pixels - 1] 에 대응한다
            float x = (float)((worldX - tileX * (double)_tileSize) / _tileSize) * (_pixels - 1);
            float y = (float)((worldY - tileY * (double)_tileSize) / _tileSize) * (_pixels - 1);
            int ix = Math.Max(0, Math.Min(_pixels - 2, (int)x));
            int iy = Math.Max(0, Math.Min(_pixels - 2, (int)y));
            float s = x - ix, t = y - iy;

            int index = iy * _pixels + ix;
            float low = heights[index] * (1.0f - s) + heights[index + 1] * s;
            float high = heights[index + _pixels] * (1.0f - s) + heights[index + _pixels + 1] * s;
            return low * (1.0f - t) + high * t;
        }

        /// <summary>읽어 둔 것을 버린다. 배열은 남겨 두었다가 다시 쓴다.</summary>
        public void Clear()
        {
            foreach (float[] heights in _tiles.Values)
                if (heights != null && _free.Count < MAX_FREE) _free.Push(heights);
            _tiles.Clear();
        }

        private float[] ReadTile(int tileX, int tileY)
        {
            int byteCount = _pixels * _pixels * sizeof(float);
            byte[] bytes = _pack.RentAndRead(tileX, tileY, out int length);
            if (bytes == null) return null;

            try
            {
                if (length < byteCount) return null;

                float[] heights = _free.Count > 0 ? _free.Pop() : new float[_pixels * _pixels];
                Buffer.BlockCopy(bytes, 0, heights, 0, byteCount);
                _river?.Shape(heights, tileX, tileY);
                ZoneFarm farm = _farms?.Find(tileX, tileY);
                if (farm != null) FarmGround.Shape(heights, tileX, tileY, farm.Plots);
                AddEdits(tileX, tileY, heights);
                return heights;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(bytes);
            }
        }

        /// <summary>곡괭이로 판 만큼 높이를 바꾼다.</summary>
        private void AddEdits(int tileX, int tileY, float[] heights)
        {
            if (_editFolder == null) return;

            string path = ZoneEditFile.GetFilePath(_editFolder, tileX, tileY);
            if (!File.Exists(path) || !ZoneEditFile.TryRead(path, tileX, tileY, out float[] delta, out _) || delta.Length != heights.Length) return;

            for (int i = 0; i < heights.Length; i++) heights[i] += delta[i];
        }

        private int ToTile(double world)
        {
            return (int)Math.Floor(world / _tileSize);
        }
    }
}