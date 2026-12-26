using Common;
using OpenGL;
using System.Collections.Generic;
using Terrain.Loader2;

namespace Terrain.Streamer
{
    /// <summary>
    /// 존 오차 맵(테셀 상한) 비동기 빌드.
    /// <para>
    /// 존 고도맵이 GPU 에 올라가면 큐에 넣고, 매 프레임 최대 <see cref="ERROR_MAP_PER_FRAME"/> 개씩
    /// 컴퓨트로 굽는다. 굽기 전에는 핸들이 0 이라 TCS 가 거리 레벨만 쓴다.
    /// </para>
    /// <para>
    /// 오차 맵은 <see cref="ZoneCachedTile"/> 객체를 키로 보관한다.
    /// 타일이 은퇴 후 복귀해도 같은 객체라 다시 굽지 않고, ReleaseGpu 에서 함께 해제된다.
    /// </para>
    /// </summary>
    public partial class ZoneStreamer
    {
        private const int ERROR_MAP_PER_FRAME = 2;

        private sealed class ErrorMapEntry
        {
            public uint TexId;
            public ulong Handle;
        }

        private ZoneErrorMapShader _errorMapShader;
        private readonly Queue<uint> _errorTexPool = new Queue<uint>(TEX_POOL_SIZE);
        private readonly Queue<(int, int)> _errorMapQueue = new Queue<(int, int)>();
        private readonly HashSet<(int, int)> _errorMapQueued = new HashSet<(int, int)>();
        private readonly Dictionary<ZoneCachedTile, ErrorMapEntry> _errorMaps
            = new Dictionary<ZoneCachedTile, ErrorMapEntry>();

        // ── 속성 ─────────────────────────────────────────────────────
        public int ErrorMapQueueCount => _errorMapQueue.Count;
        public int ErrorMapCount => _errorMaps.Count;

        /// <summary>존 오차 맵 bindless 핸들. 아직 굽기 전이거나 존이 없으면 0.</summary>
        public ulong GetErrorMapHandle(int zx, int zy)
            => TryGetZone((zx, zy), out var tile) && _errorMaps.TryGetValue(tile, out var e)
               ? e.Handle : 0UL;

        // ── 초기화 (생성자에서 호출) ─────────────────────────────────
        private void InitErrorMap()
        {
            _errorMapShader = new ZoneErrorMapShader(StrRes.PROJECT_PATH);

            for (int i = 0; i < TEX_POOL_SIZE; i++)
                _errorTexPool.Enqueue(ZoneErrorMapShader.CreateMapTexture());
        }

        // ── 큐 등록 (존 GPU 업로드 직후 호출) ────────────────────────
        private void EnqueueErrorMap((int, int) key)
        {
            if (_errorMapQueued.Add(key))
                _errorMapQueue.Enqueue(key);
        }

        // ── 매 프레임 처리 (Update 에서 호출) ────────────────────────
        private void DrainErrorMapQueue()
        {
            int built = 0;
            while (built < ERROR_MAP_PER_FRAME && _errorMapQueue.Count > 0)
            {
                var key = _errorMapQueue.Dequeue();
                _errorMapQueued.Remove(key);

                // 그 사이 해제됐거나 이미 구운 존은 건너뜀 (처리 수에 넣지 않음)
                if (!TryGetZone(key, out var tile) || tile.ElevHandle == 0) continue;
                if (_errorMaps.ContainsKey(tile)) continue;

                uint texId = _errorTexPool.Count > 0
                    ? _errorTexPool.Dequeue()
                    : ZoneErrorMapShader.CreateMapTexture();

                // 굽기 → 배리어 → 상주 순서
                _errorMapShader.Build(tile.ElevHandle, texId);

                ulong handle = MakeResident(texId);
                if (handle == 0)
                {
                    ReturnErrorTex(texId);
                    continue;
                }

                _errorMaps[tile] = new ErrorMapEntry { TexId = texId, Handle = handle };
                built++;
            }
        }

        // ── 다시 굽기 (지형 편집이 멈춘 뒤 SettleIdleEdits 에서 호출) ─
        /// <summary>이미 구운 오차 맵을 지금 고도로 다시 굽는다. 아직 굽지 않은 존은 큐에서 구울 때 새 고도를 읽으므로 건너뛴다.</summary>
        private void RebuildErrorMap(ZoneCachedTile tile)
        {
            if (tile.ElevHandle == 0 || !_errorMaps.TryGetValue(tile, out var e)) return;
            _errorMapShader.Build(tile.ElevHandle, e.TexId);
        }

        // ── 해제 (ReleaseGpu 에서 호출) ──────────────────────────────
        private void ReleaseErrorMap(ZoneCachedTile tile)
        {
            if (tile == null || !_errorMaps.TryGetValue(tile, out var e)) return;

            if (e.Handle != 0) Gl.MakeTextureHandleNonResidentARB(e.Handle);
            ReturnErrorTex(e.TexId);
            _errorMaps.Remove(tile);
        }

        private void ReturnErrorTex(uint texId)
        {
            if (texId == 0) return;
            if (_errorTexPool.Count < TEX_POOL_SIZE) _errorTexPool.Enqueue(texId);
            else Gl.DeleteTextures(texId);
        }

        // ── Dispose 에서 호출 (타일 ReleaseGpu 이후) ─────────────────
        private void DisposeErrorMap()
        {
            foreach (var e in _errorMaps.Values)
            {
                if (e.Handle != 0) Gl.MakeTextureHandleNonResidentARB(e.Handle);
                Gl.DeleteTextures(e.TexId);
            }
            _errorMaps.Clear();

            while (_errorTexPool.Count > 0) Gl.DeleteTextures(_errorTexPool.Dequeue());

            _errorMapQueue.Clear();
            _errorMapQueued.Clear();

            _errorMapShader?.Dispose();
            _errorMapShader = null;
        }
    }
}