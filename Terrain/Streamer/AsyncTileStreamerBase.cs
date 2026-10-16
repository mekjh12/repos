using System;
using System.Collections.Generic;
using System.IO;

namespace Terrain.Streamer
{
    /// <summary>
    /// 캐시된 타일에 블렌드 페이드인이 필요한 경우 구현하는 인터페이스.
    /// </summary>
    public interface IFadableTile
    {
        float BlendFactor { get; set; }
        float FadeSpeed { get; }
    }

    /// <summary>
    /// 우선순위 큐 기반 비동기 타일 스트리머 공통 기반 클래스.
    ///
    /// ┌ 공통으로 처리하는 것 ──────────────────────────────────┐
    /// │ · 캐시(_cache) / 은퇴(_retiring) 생명주기              │
    /// │ · BlendFactor 페이드인                                  │
    /// │ · TTL 만료 + 상한 초과 은퇴 타일 해제                  │
    /// │ · 매 프레임 Update 흐름                                 │
    /// │ · TryGetTile / GetTileCoord / FileExists 유틸           │
    /// └────────────────────────────────────────────────────────┘
    ///
    /// ┌ 서브클래스가 구현하는 것 ──────────────────────────────┐
    /// │ · MaxRadius / RetireTtl / RetireMinAge / MaxRetiredCount│
    /// │ · DrainUploadQueue   – 업로드 큐 소비 (메인스레드)     │
    /// │ · RefreshVisibleTiles – 요청 큐에 새 타일 적재          │
    /// │ · FlushRequestQueues  – 타일 변경 시 요청 큐 플러시     │
    /// │ · ReleaseGpu          – GPU 리소스 해제                 │
    /// └────────────────────────────────────────────────────────┘
    /// </summary>
    public abstract class AsyncTileStreamerBase<TTile> : IDisposable
        where TTile : class, IFadableTile
    {
        // ── 서브클래스 설정 값 (프로퍼티로 재정의) ──────────────
        /// <summary>활성 범위 반경 (Chebyshev 거리 기준)</summary>
        protected abstract int MaxRadius { get; }
        /// <summary>은퇴 타일 자동 GPU 해제까지 대기 시간 (초)</summary>
        protected abstract float RetireTtl { get; }
        /// <summary>페이드 중 조기 해제 방지 최소 나이 (초)</summary>
        protected abstract float RetireMinAge { get; }
        /// <summary>은퇴 딕셔너리 최대 보관 수</summary>
        protected abstract int MaxRetiredCount { get; }

        // ── 공통 필드 ────────────────────────────────────────────
        protected readonly string _basePath;
        protected readonly HashSet<string> _existingFiles;

        // ─── 타일 좌표 계산용 ────────────────────────────────────
        protected readonly int _worldTileSize;
        protected int _currentTileX = int.MinValue;
        protected int _currentTileY = int.MinValue;

        protected readonly Dictionary<(int, int), TTile> _cache 
            = new Dictionary<(int, int), TTile>();              // 캐시 딕셔너리
        protected readonly Dictionary<(int, int), RetiredEntry> _retiring 
            = new Dictionary<(int, int), RetiredEntry>();       // 은퇴용 딕셔너리
        protected readonly HashSet<(int, int)> _pendingLoads 
            = new HashSet<(int, int)>();                        // 
        protected readonly List<(int, int)> _tmpKeys 
            = new List<(int, int)>();                           // 계산용 임시 리스트

        protected volatile bool _disposed = false;

        // ── 중첩 타입 ────────────────────────────────────────────
        protected class RetiredEntry
        {
            public TTile Tile;
            public float RetiredAt;
        }

        // ── 속성 ─────────────────────────────────────────────────
        public int CurrentTileX => _currentTileX;
        public int CurrentTileY => _currentTileY;
        public int CacheCount => _cache.Count;
        public int RetiringCount => _retiring.Count;
        public int PendingLoadsCount => _pendingLoads.Count;

        public bool IsPending(int tx, int ty) => _pendingLoads.Contains((tx, ty));

        // ── 생성자 ───────────────────────────────────────────────
        protected AsyncTileStreamerBase(
            string basePath,
            int worldTileSize,
            HashSet<string> existingFiles)
        {
            _basePath = basePath;
            _worldTileSize = worldTileSize;
            _existingFiles = existingFiles;
        }

        // ── 매 프레임 공통 흐름 ──────────────────────────────────
        /// <summary>
        /// 매 프레임 호출.
        /// </summary>
        public void Update(float currentTime, float deltaTime, float worldX, float worldY)
        {
            // 업로드 소비
            DrainUploadQueue();

            // 페이드인
            foreach (var tile in _cache.Values)
            {
                if (tile.BlendFactor >= 1.0f) continue;
                tile.BlendFactor = Math.Min(tile.BlendFactor + tile.FadeSpeed * deltaTime, 1.0f);
            }

            // 만료 은퇴 정리
            ReleaseExpiredRetired(currentTime);

            // 타일 좌표 갱신(변경시에만)
            GetTileCoord(worldX, worldY, out int tx, out int ty);
            if (tx == _currentTileX && ty == _currentTileY) return;

            _currentTileX = tx;
            _currentTileY = ty;

            FlushRequestQueues();
            RetireOutOfRange(currentTime);
            TrimRetired(currentTime);
            RefreshVisibleTiles();
        }

        // ── 추상 메서드 ──────────────────────────────────────────
        /// <summary>완성된 페이로드를 GPU에 올린다. 메인스레드, 매 프레임 호출.</summary>
        protected abstract void DrainUploadQueue();

        /// <summary>현재 중심 기준으로 보여야 할 타일들을 요청 큐에 적재한다.</summary>
        protected abstract void RefreshVisibleTiles();

        /// <summary>타일의 GPU 리소스(핸들·텍스처)를 해제하고 풀에 반납한다.</summary>
        protected abstract void ReleaseGpu(TTile tile);

        /// <summary>타일 변경 시 잔여 요청 큐를 비운다.</summary>
        protected abstract void FlushRequestQueues();

        // ── 범위 판정 ────────────────────────────────────────────
        /// <summary>현재 중심과의 Chebyshev 거리를 반환한다.</summary>
        protected int GetChebyshevDist((int, int) key)
            => Math.Max(
                Math.Abs(key.Item1 - _currentTileX),
                Math.Abs(key.Item2 - _currentTileY));

        protected bool IsInRange((int, int) key) => GetChebyshevDist(key) <= MaxRadius;

        // ── 은퇴 관리 ────────────────────────────────────────────
        /// <summary>범위 밖 캐시 타일을 은퇴 목록으로 이동한다.</summary>
        protected void RetireOutOfRange(float currentTime)
        {
            _tmpKeys.Clear();
            foreach (var key in _cache.Keys)
                if (!IsInRange(key)) _tmpKeys.Add(key);

            foreach (var key in _tmpKeys)
            {
                if (_retiring.ContainsKey(key)) { _cache.Remove(key); continue; }
                _retiring[key] = new RetiredEntry { Tile = _cache[key], RetiredAt = currentTime };
                _cache.Remove(key);
            }
        }

        /// <summary>은퇴 목록이 상한을 초과하면 가장 오래된 항목 1개를 해제한다.</summary>
        protected void TrimRetired(float currentTime)
        {
            while (_retiring.Count > MaxRetiredCount)
            {
                (int, int) oldest = default;
                float oldestTime = float.MaxValue;
                bool found = false;

                foreach (var kv in _retiring)
                {
                    if (IsInRange(kv.Key)) continue;
                    if (currentTime - kv.Value.RetiredAt < RetireMinAge) continue;
                    if (kv.Value.RetiredAt < oldestTime)
                    {
                        oldestTime = kv.Value.RetiredAt;
                        oldest = kv.Key;
                        found = true;
                    }
                }

                if (!found) break;
                ReleaseGpu(_retiring[oldest].Tile);
                _retiring.Remove(oldest);
            }
        }

        /// <summary>TTL이 만료된 은퇴 타일을 GPU에서 해제한다.</summary>
        protected void ReleaseExpiredRetired(float currentTime)
        {
            if (_retiring.Count == 0) return;

            _tmpKeys.Clear();
            foreach (var kv in _retiring)
            {
                if (IsInRange(kv.Key)) continue;
                if (currentTime - kv.Value.RetiredAt >= RetireTtl)
                    _tmpKeys.Add(kv.Key);
            }

            foreach (var key in _tmpKeys)
            {
                ReleaseGpu(_retiring[key].Tile);
                _retiring.Remove(key);
            }
        }

        // ── 공통 유틸 ────────────────────────────────────────────
        /// <summary>캐시 + 은퇴 목록 모두를 검색한다.</summary>
        protected bool TryGetTile((int, int) key, out TTile tile)
        {
            if (_cache.TryGetValue(key, out tile)) return true;
            if (_retiring.TryGetValue(key, out var r) && r.Tile != null)
            {
                tile = r.Tile;
                return true;
            }
            tile = null;
            return false;
        }

        public void GetTileCoord(float worldX, float worldY, out int tileX, out int tileY)
        {
            tileX = (int)Math.Floor(worldX / _worldTileSize);
            tileY = (int)Math.Floor(worldY / _worldTileSize);
        }

        protected bool FileExists(string path)
        {
            string full = Path.GetFullPath(path);
            return _existingFiles != null
                ? _existingFiles.Contains(full)
                : File.Exists(path);
        }

        // ── Dispose ──────────────────────────────────────────────
        public virtual void Dispose()
        {
            _disposed = true;
            foreach (var tile in _cache.Values) ReleaseGpu(tile);
            foreach (var e in _retiring.Values) ReleaseGpu(e.Tile);
            _cache.Clear();
            _retiring.Clear();
        }
    }
}