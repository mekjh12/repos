using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Terrain.Packer;

namespace Terrain.Streamer
{
    /// <summary>
    /// .pack 파일을 열고 타일 데이터를 읽는다.
    ///
    /// - 생성 시 인덱스 블록을 딕셔너리로 로드 (1회, O(MaxTiles))
    /// - TryRead : O(1) 딕셔너리 조회 → Seek + Read
    /// - 스레드 안전: 메인 스레드(동기 로드)와 백그라운드 스레드가 동시에 호출한다.
    ///   FileStream 의 위치는 공유 상태이므로 Seek~Read 구간을 lock 으로 묶는다.
    ///   _index 는 생성 이후 읽기 전용이라 lock 밖에서 조회해도 안전하다.
    /// </summary>
    public sealed class TilePackReader : IDisposable
    {
        // ── 메타 ─────────────────────────────────────────────────────
        public string PackPath { get; }
        public int TileBytes { get; private set; }
        public int MaxTiles { get; private set; }
        public int TileCount => _index.Count;
        public uint Version { get; private set; }

        // ── 내부 ─────────────────────────────────────────────────────
        private readonly FileStream _fs;
        private readonly object _ioLock = new object();
        private readonly Dictionary<(int, int), long> _index;
        private bool _disposed;

        // ── 생성 ─────────────────────────────────────────────────────
        public TilePackReader(string packPath)
        {
            PackPath = packPath;

            _fs = new FileStream(
                packPath,
                FileMode.Open, FileAccess.Read,
                FileShare.Read, bufferSize: 4096,
                FileOptions.RandomAccess);

            LoadIndex(_fs, out uint ver, out int tb, out int mt, out var idx);
            Version = ver;
            TileBytes = tb;
            MaxTiles = mt;
            _index = idx;
        }

        // ── 공개 API ─────────────────────────────────────────────────
        public bool HasTile(int gx, int gy)
            => _index.ContainsKey((gx, gy));

        /// <summary>팩에 저장된 모든 타일 좌표를 열거한다.</summary>
        public IEnumerable<(int gx, int gy)> GetAllTileKeys()
            => _index.Keys;

        /// <summary>
        /// 타일 데이터를 buf 에 읽어 넣는다. 스레드 안전.
        /// buf 는 호출자가 ArrayPool 등에서 빌려서 넘긴다 (최소 TileBytes 크기).
        /// 타일이 없거나 읽기 실패 시 false 반환.
        /// </summary>
        public bool TryRead(int gx, int gy, byte[] buf)
        {
            if (!_index.TryGetValue((gx, gy), out long offset))
                return false;

            lock (_ioLock)
            {
                if (_disposed) return false;

                _fs.Seek(offset, SeekOrigin.Begin);

                int read = 0;
                while (read < TileBytes)
                {
                    int n = _fs.Read(buf, read, TileBytes - read);
                    if (n <= 0) return false;
                    read += n;
                }
                return true;
            }
        }

        /// <summary>
        /// ArrayPool 에서 버퍼를 빌려 읽고 반환한다.
        /// 호출자가 사용 후 ArrayPool&lt;byte&gt;.Shared.Return(buf) 해야 한다.
        /// </summary>
        public byte[] RentAndRead(int gx, int gy)
        {
            byte[] buf = ArrayPool<byte>.Shared.Rent(TileBytes);
            if (TryRead(gx, gy, buf)) return buf;
            ArrayPool<byte>.Shared.Return(buf);
            return null;
        }

        // ── 인덱스 로드 ──────────────────────────────────────────────
        private static void LoadIndex(FileStream fs,
            out uint version, out int tileBytes, out int maxTiles,
            out Dictionary<(int, int), long> index)
        {
            using (var br = new BinaryReader(fs, Encoding.ASCII, leaveOpen: true))
            {
                string magic = Encoding.ASCII.GetString(br.ReadBytes(8));
                if (magic != TilePackHeader.MAGIC)
                    throw new InvalidDataException("유효하지 않은 팩 파일 매직: " + magic);

                version = br.ReadUInt32();
                tileBytes = (int)br.ReadUInt32();
                maxTiles = (int)br.ReadUInt32();
                int tileCount = (int)br.ReadUInt32();
                br.ReadInt64();  // padding

                index = new Dictionary<(int, int), long>(tileCount);

                for (int i = 0; i < maxTiles; i++)
                {
                    int gx = br.ReadInt32();
                    int gy = br.ReadInt32();
                    long offset = br.ReadInt64();

                    if (gx != TilePackHeader.UNUSED_SENTINEL)
                        index[(gx, gy)] = offset;
                }
            }
        }

        // ── Dispose ──────────────────────────────────────────────────
        public void Dispose()
        {
            lock (_ioLock)
            {
                if (_disposed) return;
                _disposed = true;
                _fs.Dispose();
            }
        }
    }
}