using Common;
using OpenGL;
using System.Collections.Generic;
using Terrain.Loader2;

namespace Terrain.Streamer
{
    /// <summary>
    /// 존 엣지 레벨 맵(Outer 테셀 하한) 비동기 빌드.
    /// <para>
    /// 존 고도맵이 GPU 에 올라가면 큐에 넣고, 매 프레임 최대 <see cref="EDGE_MAP_PER_FRAME"/> 개씩
    /// 컴퓨트로 굽는다. 굽기 전에는 핸들이 0 이라 TCS 가 거리 레벨만 쓴다.
    /// </para>
    /// <para>
    /// 오차 맵(ZoneStreamer.ErrorMap.cs)과 같은 큐 흐름으로 관리한다.
    /// EnqueueEdgeLevel 은 EnqueueErrorMap 과 함께 존 GPU 업로드 직후 호출한다.
    /// </para>
    /// </summary>
    public partial class ZoneStreamer
    {
        private const int EDGE_MAP_PER_FRAME = 2;

        private sealed class EdgeLevelEntry
        {
            public uint TexId;
            public ulong Handle;
        }

        private ZoneEdgeLevelShader _edgeLevelShader;
        private readonly Queue<uint> _edgeTexPool = new Queue<uint>(TEX_POOL_SIZE);
        private readonly Queue<(int, int)> _edgeLevelQueue = new Queue<(int, int)>();
        private readonly HashSet<(int, int)> _edgeLevelQueued = new HashSet<(int, int)>();
        private readonly Dictionary<ZoneCachedTile, EdgeLevelEntry> _edgeLevels
            = new Dictionary<ZoneCachedTile, EdgeLevelEntry>();

        // ── 속성 ─────────────────────────────────────────────────────
        public int EdgeLevelQueueCount => _edgeLevelQueue.Count;
        public int EdgeLevelCount => _edgeLevels.Count;

        /// <summary>존 엣지 레벨 맵 bindless 핸들. 아직 굽기 전이거나 존이 없으면 0.</summary>
        public ulong GetEdgeLevelHandle(int zx, int zy)
            => TryGetZone((zx, zy), out var tile) && _edgeLevels.TryGetValue(tile, out var e)
               ? e.Handle : 0UL;

        // ── 초기화 (생성자에서 호출) ─────────────────────────────────
        private void InitEdgeLevel()
        {
            _edgeLevelShader = new ZoneEdgeLevelShader(StrRes.PROJECT_PATH);

            for (int i = 0; i < TEX_POOL_SIZE; i++)
                _edgeTexPool.Enqueue(ZoneEdgeLevelShader.CreateMapTexture());
        }

        // ── 큐 등록 (존 GPU 업로드 직후 호출, EnqueueErrorMap 과 함께) ──
        private void EnqueueEdgeLevel((int, int) key)
        {
            if (_edgeLevelQueued.Add(key))
                _edgeLevelQueue.Enqueue(key);
        }

        // ── 매 프레임 처리 (Update 에서 호출) ────────────────────────
        private void DrainEdgeLevelQueue()
        {
            int built = 0;
            while (built < EDGE_MAP_PER_FRAME && _edgeLevelQueue.Count > 0)
            {
                var key = _edgeLevelQueue.Dequeue();
                _edgeLevelQueued.Remove(key);

                if (!TryGetZone(key, out var tile) || tile.ElevHandle == 0) continue;
                if (_edgeLevels.ContainsKey(tile)) continue;

                uint texId = _edgeTexPool.Count > 0
                    ? _edgeTexPool.Dequeue()
                    : ZoneEdgeLevelShader.CreateMapTexture();

                _edgeLevelShader.Build(tile.ElevHandle, texId);

                ulong handle = MakeResident(texId);
                if (handle == 0)
                {
                    ReturnEdgeTex(texId);
                    continue;
                }

                _edgeLevels[tile] = new EdgeLevelEntry { TexId = texId, Handle = handle };
                built++;
            }
        }

        // ── 해제 (ReleaseGpu 에서 호출) ──────────────────────────────
        private void ReleaseEdgeLevel(ZoneCachedTile tile)
        {
            if (tile == null || !_edgeLevels.TryGetValue(tile, out var e)) return;

            if (e.Handle != 0) Gl.MakeTextureHandleNonResidentARB(e.Handle);
            ReturnEdgeTex(e.TexId);
            _edgeLevels.Remove(tile);
        }

        private void ReturnEdgeTex(uint texId)
        {
            if (texId == 0) return;
            if (_edgeTexPool.Count < TEX_POOL_SIZE) _edgeTexPool.Enqueue(texId);
            else Gl.DeleteTextures(texId);
        }

        // ── Dispose 에서 호출 (타일 ReleaseGpu 이후) ─────────────────
        private void DisposeEdgeLevel()
        {
            foreach (var e in _edgeLevels.Values)
            {
                if (e.Handle != 0) Gl.MakeTextureHandleNonResidentARB(e.Handle);
                Gl.DeleteTextures(e.TexId);
            }
            _edgeLevels.Clear();

            while (_edgeTexPool.Count > 0) Gl.DeleteTextures(_edgeTexPool.Dequeue());

            _edgeLevelQueue.Clear();
            _edgeLevelQueued.Clear();

            _edgeLevelShader?.Dispose();
            _edgeLevelShader = null;
        }
    }
}