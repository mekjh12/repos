using Common;
using OpenGL;
using System;
using System.Collections.Generic;
using System.IO;
using static Terrain.Loader.AsyncHeightmapLoader;

namespace Terrain.Loader
{
    /// <summary>
    /// 타일 기반 지형 스트리밍
    /// </summary>
    public class TerrainStreamer
    {
        private const float WORLD_POSITION_OFFSET = 0.0f;

        private readonly AsyncHeightmapLoader _loader;
        private readonly string _heightmapBasePath;
        private bool _isAllTilesReady = false;
        private bool _loadCompleteEvent = false;


        private int _currentTileX = 0;// int.MinValue;
        private int _currentTileY = 0;// int.MinValue;

        private readonly int _tileRadius = 3;
        private readonly string _tileFileSuffix = "";

        private int _pendingTileCount = 0;  // 추가

        private HashSet<string> _loadedTiles = new HashSet<string>();
        private HashSet<string> _newVisibleTiles = new HashSet<string>();
        private HashSet<string> _toUnloadTiles = new HashSet<string>();

        // ────────────────────────────────────────────────
        // 속성
        // ────────────────────────────────────────────────
        public AsyncHeightmapLoader GetLoader() => _loader;
        public string CurrentTileCoords => $"{_currentTileX}x{_currentTileY}";
        public int CurrentTileX => _currentTileX;
        public int CurrentTileY => _currentTileY;
        public uint CurrentMapTextureId => GetCurrentTexture();
        public int TileRadius => _tileRadius;
        public bool IsAllTilesReady => _isAllTilesReady;

        // ────────────────────────────────────────────────
        // 생성자 (Start/Stop 제거)
        // ────────────────────────────────────────────────

        public TerrainStreamer(
            string heightmapBasePath,
            int tileRadius,
            InterpolateMethod method,
            int maxUploadsPerFrame = 1,
            string tileFileSuffix = "",
            TileFormat tileFormat = default,
            bool keepCpuData = false)
        {
            _tileRadius = tileRadius;
            _tileFileSuffix = tileFileSuffix;
            _heightmapBasePath = heightmapBasePath;

            _loader = new AsyncHeightmapLoader(
                tileFileSuffix,
                tileFormat,
                method,
                maxCacheSize: 128,
                maxUploadsPerFrame: maxUploadsPerFrame,
                keepCpuData: keepCpuData);

            // Start() / Stop() 제거: 워커 스레드 없음
        }

        public bool ConsumeLoadCompleteEvent()
        {
            if (_loadCompleteEvent)
            {
                _loadCompleteEvent = false;
                return true;
            }
            return false;
        }

        public bool IsTileReady(int tileX, int tileY)
        { 
            return _loader.IsTileUploadComplete(tileX, tileY);
        }

        // ────────────────────────────────────────────────
        // 높이 샘플링
        // ────────────────────────────────────────────────

        public float? SampleHeightByUV(int tileX, int tileY, float u, float v)
            => _loader.SampleHeightByUV(tileX, tileY, u, v);

        public float? SampleHeight(int tileX, int tileY, float localX, float localY)
            => _loader.SampleHeight(tileX, tileY, localX, localY);

        // ────────────────────────────────────────────────
        // 스트리밍 업데이트 (매 프레임)
        // ────────────────────────────────────────────────

        /// <summary>
        /// 플레이어 위치 업데이트 (메인 스레드)
        /// </summary>
        public void UpdateStreaming(float duration, float worldX, float worldY)
        {
            GetTileCoord(worldX, worldY, out int newTileX, out int newTileY);

            if (newTileX != _currentTileX || newTileY != _currentTileY)
            {
                _currentTileX = newTileX;
                _currentTileY = newTileY;
                _isAllTilesReady = false;
                _loadCompleteEvent = false;  // 이동 시 이벤트도 리셋
                UpdateVisibleTiles();
            }

            _loader.Update();

            if (_loader.CheckUploadCompleted())
            {
                _isAllTilesReady = true;
                _loadCompleteEvent = true;   // 이벤트 발생
            }
        }

        // ────────────────────────────────────────────────
        // 타일 로드/언로드
        // ────────────────────────────────────────────────

        /// <summary>
        /// 현재 타일 기준 반경 내 타일 로드, 벗어난 타일 언로드
        /// </summary>
        private void UpdateVisibleTiles()
        {
            _loader.ResetForNewTileSet();  // ← 추가 (세대 증가 + 카운터 리셋)

            _newVisibleTiles.Clear();
            _pendingTileCount = 0;

            for (int dy = -_tileRadius; dy <= _tileRadius; dy++)
            {
                for (int dx = -_tileRadius; dx <= _tileRadius; dx++)
                {
                    int tx = _currentTileX + dx;
                    int ty = _currentTileY + dy;
                    string key = $"{tx}_{ty}";
                    _newVisibleTiles.Add(key);

                    int priority = Math.Abs(dx) + Math.Abs(dy);
                    string path = GetTilePath(tx, ty);
                    _loader.RequestLoad(path, tx, ty, priority);
                    _pendingTileCount++;
                }
            }

            // 범위 벗어난 타일 언로드
            _toUnloadTiles.Clear();
            foreach (string key in _loadedTiles)
            {
                if (!_newVisibleTiles.Contains(key))
                    _toUnloadTiles.Add(key);
            }

            foreach (string key in _toUnloadTiles)
            {
                var (x, y) = ParseTileKey(key);
                _loader.UnloadTile(x, y);
            }

            var temp = _loadedTiles;
            _loadedTiles = _newVisibleTiles;
            _newVisibleTiles = temp;

            Console.WriteLine($"[Streaming] 타일 이동: ({_currentTileX}, {_currentTileY}), " +
                              $"로드된 타일: {_loadedTiles.Count}");
        }

        // ────────────────────────────────────────────────
        // 텍스처 조회
        // ────────────────────────────────────────────────

        public uint GetTileTexture(int tileX, int tileY)
        {
            uint? tid = _loader.GetTileTexture(tileX, tileY);
            return tid ?? 0;
        }

        public bool HasCachedTile(int tileX, int tileY)
            => _loader.HasCachedTile(tileX, tileY);

        private uint GetCurrentTexture()
        {
            uint? tid = _loader.GetTileTexture(_currentTileX, _currentTileY);
            return tid ?? 0;
        }

        // ────────────────────────────────────────────────
        // AABB
        // ────────────────────────────────────────────────

        public AABB3f GetTileAABB(int tileX, int tileY)
            => _loader.GetTileAABB(tileX, tileY);

        public void SetTileAABBColor(int tileX, int tileY, Vertex4f color)
            => _loader.SetTileAABBColor(tileX, tileY, color);

        // ────────────────────────────────────────────────
        // 유틸
        // ────────────────────────────────────────────────

        /// <summary>
        /// 월드 좌표 → 타일 좌표
        /// </summary>
        public void GetTileCoord(float worldX, float worldY, out int tileX, out int tileY)
        {
            int size = Constants.TERRAIN_TILE_SIZE;
            tileX = (int)Math.Floor((worldX + WORLD_POSITION_OFFSET) / size);
            tileY = (int)Math.Floor((worldY + WORLD_POSITION_OFFSET) / size);
        }

        private string GetTilePath(int tileX, int tileY)
            => Path.Combine(_heightmapBasePath, $"tile_{tileX}_{tileY}{_tileFileSuffix}.raw");

        private static (int x, int y) ParseTileKey(string key)
        {
            string[] parts = key.Split('_');
            return (int.Parse(parts[0]), int.Parse(parts[1]));
        }

        public void PrintTiles()
        {
            Console.WriteLine("------------------------------");
            for (int i = 0; i < 9; i++)
            {
                string txt = "";
                for (int j = 0; j < 9; j++)
                    txt += $"{GetTileTexture(j, i)},";
                Console.WriteLine(txt);
            }
        }

        public byte[] GetCpuDataBytes(int tileX, int tileY)
            => _loader.GetCpuDataBytes(tileX, tileY);

        public void PrintStats() => _loader.PrintStats();

        public void Cleanup() => _loader.Cleanup();
    }
}