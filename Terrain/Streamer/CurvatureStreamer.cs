using System;
using System.Collections.Generic;
using Terrain.Loader2;

namespace Terrain.Streamer
{
    /// <summary>
    /// IO 스트리밍과 Curvature SSBO 업로드를 단일 책임으로 묶은 스트리머.
    /// 호출부는 Update(x, y) 한 줄만 부르면 된다.
    /// </summary>
    public sealed class CurvatureStreamer : IDisposable
    {
        private readonly SyncTerrainStreamer _streamer;
        private readonly CurvatureSSBO _ssbo;

        private int _lastUploadedX = int.MinValue;
        private int _lastUploadedY = int.MinValue;

        public int CurrentTileX => _streamer.CurrentTileX;
        public int CurrentTileY => _streamer.CurrentTileY;
        public uint SsboId => _ssbo.SsboId;

        public CurvatureStreamer(
            string basePath,
            string tileName,
            string suffix,
            TileFormat format,
            int tileRadius,
            int worldTileSize,
            CurvatureSSBO ssbo,
            HashSet<string> existingFiles = null)
        {
            _streamer = new SyncTerrainStreamer(
                basePath, tileName, suffix,
                format, tileRadius, worldTileSize,
                keepCpuData: true,          // SSBO 업로드용 CPU 데이터 보관
                existingFiles: existingFiles);

            _ssbo = ssbo;
        }

        /// <summary>
        /// [동기처리] 타일 좌표를 계산하여 업데이트하고, IO 완료 후 중심 타일이 바뀌었을 때만 SSBO를 재업로드한다.
        /// <para>* 중심 좌표가 바뀌었으면 타일을 갱신한다.</para>
        /// <para>* 중심 좌표가 바뀌지 않으면 다음 프레임까지 갱신하지 않는다.</para>
        /// </summary>
        public void Update(float worldX, float worldY)
        {
            _streamer.LoadIO(worldX, worldY);

            int tx = _streamer.CurrentTileX;
            int ty = _streamer.CurrentTileY;

            if (tx == _lastUploadedX && ty == _lastUploadedY) return;

            _ssbo.Upload(tx, ty, (x, y) => _streamer.GetCpuDataBytes(x, y));
            _lastUploadedX = tx;
            _lastUploadedY = ty;
        }

        public void BindSSBO(int slot) => _ssbo.Bind(slot);
        public void UnbindSSBO(int slot) => _ssbo.Unbind(slot);

        public void Dispose()
        {
            _streamer.Dispose();
            _ssbo.Dispose();
        }
    }
}
