using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Terrain.Packer;

namespace Terrain.Streamer
{
    /// <summary>
    /// .pack 파일을 열고 타일 데이터를 읽는다. v1(고정 길이) / v2(가변 길이) 모두 지원.
    ///
    /// - 생성 시 인덱스 블록을 딕셔너리로 로드 (1회, O(MaxTiles))
    /// - TryRead : O(1) 딕셔너리 조회 → Seek + Read
    /// - 스레드 안전: 메인 스레드(동기 로드)와 백그라운드 스레드가 동시에 호출한다.
    ///   FileStream 의 위치는 공유 상태이므로 Seek~Read 구간을 lock 으로 묶는다.
    ///   _index 는 생성 이후 읽기 전용이라 lock 밖에서 조회해도 안전하다.
    ///
    /// TileBytes 의미:
    ///   v1 : 모든 타일의 크기
    ///   v2 : 가장 큰 타일의 크기 → 버퍼를 TileBytes 로 빌리면 어떤 타일이든 들어간다.
    ///        실제 길이는 TryRead(.., out length) / GetTileSize 로 얻는다.
    /// </summary>
    public sealed class TilePackReader : IDisposable
    {
        // ── 인덱스 항목 ──────────────────────────────────────────────
        private struct TileLoc
        {
            public readonly long Offset;
            public readonly int Size;
            public TileLoc(long offset, int size) { Offset = offset; Size = size; }
        }

        // ── 메타 ─────────────────────────────────────────────────────
        public string PackPath { get; }
        /// <summary>v1: 타일 크기 / v2: 최대 타일 크기.</summary>
        public int TileBytes { get; private set; }
        public int MaxTiles { get; private set; }
        public int TileCount => _index.Count;
        public uint Version { get; private set; }
        /// <summary>v2(가변 길이) 팩이면 true.</summary>
        public bool IsVariableLength => Version == TilePackHeader.VERSION_VAR;
        /// <summary>인덱스 로드 중 무효로 판정되어 제외된 항목 수.</summary>
        public int InvalidEntryCount { get; private set; }

        // ── 내부 ─────────────────────────────────────────────────────
        private readonly FileStream _fs;
        private readonly object _ioLock = new object();
        private readonly Dictionary<(int, int), TileLoc> _index;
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

            try
            {
                LoadIndex(_fs, out uint ver, out int tb, out int mt,
                          out Dictionary<(int, int), TileLoc> idx, out int invalid);
                Version = ver;
                TileBytes = tb;
                MaxTiles = mt;
                _index = idx;
                InvalidEntryCount = invalid;
            }
            catch
            {
                _fs.Dispose();
                throw;
            }

            if (InvalidEntryCount > 0)
                Console.WriteLine(
                    $"[TilePackReader] {Path.GetFileName(packPath)}: 무효 인덱스 {InvalidEntryCount}개 제외");
        }

        // ── 공개 API ─────────────────────────────────────────────────
        /// <summary>읽은 타일을 고치는 것 (놓은 길). null 이면 파일 그대로이다. `RentAndRead` 에만 쓴다</summary>
        public ITileOverlay Overlay { get; set; }

        public bool HasTile(int gx, int gy)
            => _index.ContainsKey((gx, gy)) || (Overlay?.Touches(gx, gy) ?? false);

        /// <summary>팩에 저장된 모든 타일 좌표를 열거한다.</summary>
        public IEnumerable<(int gx, int gy)> GetAllTileKeys()
            => _index.Keys;

        /// <summary>타일의 실제 바이트 수. 없으면 0.</summary>
        public int GetTileSize(int gx, int gy)
            => _index.TryGetValue((gx, gy), out TileLoc loc) ? loc.Size : 0;

        /// <summary>
        /// 타일 데이터를 buf 에 읽어 넣는다. 스레드 안전.
        /// buf 는 호출자가 ArrayPool 등에서 빌려서 넘긴다 (최소 TileBytes 크기 권장).
        /// 타일이 없거나 읽기 실패 시 false 반환.
        /// </summary>
        public bool TryRead(int gx, int gy, byte[] buf)
            => TryRead(gx, gy, buf, out _);

        /// <summary>
        /// 타일 데이터를 buf 에 읽고 실제 길이를 length 로 돌려준다. 스레드 안전.
        /// buf 길이가 타일 크기보다 작으면 ArgumentException.
        /// </summary>
        public bool TryRead(int gx, int gy, byte[] buf, out int length)
        {
            length = 0;
            if (buf == null) throw new ArgumentNullException(nameof(buf));
            if (!_index.TryGetValue((gx, gy), out TileLoc loc))
                return false;
            if (buf.Length < loc.Size)
                throw new ArgumentException(
                    $"버퍼가 작습니다: ({gx},{gy}) 필요={loc.Size} 버퍼={buf.Length}", nameof(buf));

            lock (_ioLock)
            {
                if (_disposed) return false;

                _fs.Seek(loc.Offset, SeekOrigin.Begin);

                int read = 0;
                while (read < loc.Size)
                {
                    int n = _fs.Read(buf, read, loc.Size - read);
                    if (n <= 0) return false;
                    read += n;
                }
            }
            length = loc.Size;
            return true;
        }

        /// <summary>
        /// ArrayPool 에서 버퍼를 빌려 읽고 반환한다.
        /// 호출자가 사용 후 ArrayPool&lt;byte&gt;.Shared.Return(buf) 해야 한다.
        /// </summary>
        public byte[] RentAndRead(int gx, int gy)
            => RentAndRead(gx, gy, out _);

        /// <summary>
        /// ArrayPool 에서 버퍼를 빌려 읽고, 실제 길이를 length 로 돌려준다.
        /// 버퍼 길이는 length 이상이다 (ArrayPool 특성상 더 클 수 있음).
        /// 호출자가 사용 후 ArrayPool&lt;byte&gt;.Shared.Return(buf) 해야 한다.
        /// 실패 시 null (반납 불필요).
        /// </summary>
        public byte[] RentAndRead(int gx, int gy, out int length)
        {
            ITileOverlay overlay = Overlay;
            if (overlay == null || !overlay.Touches(gx, gy)) return RentAndReadRaw(gx, gy, out length);

            byte[] buf = RentAndReadRaw(gx, gy, out length);
            if (buf == null)
            {
                if (_index.ContainsKey((gx, gy))) return null;      // 읽기 실패

                length = TileBytes;
                buf = ArrayPool<byte>.Shared.Rent(length);
                for (int i = 0; i < length; i++) buf[i] = 0xFF;
            }
            overlay.Apply(buf, gx, gy);
            return buf;
        }

        /// <summary>파일에 있는 그대로 읽는다 (`Overlay` 로 고치지 않는다). 나머지는 `RentAndRead` 와 같다.</summary>
        public byte[] RentAndReadRaw(int gx, int gy, out int length)
        {
            length = 0;
            if (!_index.TryGetValue((gx, gy), out TileLoc loc))
                return null;

            // v1 은 loc.Size == TileBytes 이므로 기존 동작과 동일
            byte[] buf = ArrayPool<byte>.Shared.Rent(loc.Size);
            if (TryRead(gx, gy, buf, out length)) return buf;
            ArrayPool<byte>.Shared.Return(buf);
            return null;
        }

        // ── 인덱스 로드 ──────────────────────────────────────────────
        private static void LoadIndex(FileStream fs,
            out uint version, out int tileBytes, out int maxTiles,
            out Dictionary<(int, int), TileLoc> index, out int invalid)
        {
            using (var br = new BinaryReader(fs, Encoding.ASCII, leaveOpen: true))
            {
                string magic = Encoding.ASCII.GetString(br.ReadBytes(8));
                if (magic != TilePackHeader.MAGIC)
                    throw new InvalidDataException("유효하지 않은 팩 파일 매직: " + magic);

                version = br.ReadUInt32();
                if (!TilePackHeader.IsSupportedVersion(version))
                    throw new InvalidDataException("지원하지 않는 팩 버전: " + version);

                tileBytes = (int)br.ReadUInt32();
                maxTiles = (int)br.ReadUInt32();
                int tileCount = (int)br.ReadUInt32();
                br.ReadInt64();  // padding

                if (tileBytes <= 0 || maxTiles < 0)
                    throw new InvalidDataException(
                        $"헤더 값 이상: TileBytes={tileBytes} MaxTiles={maxTiles}");

                bool isVar = version == TilePackHeader.VERSION_VAR;
                long dataStart = TilePackHeader.DataBlockOffset(maxTiles, version);
                long fileLen = fs.Length;

                index = new Dictionary<(int, int), TileLoc>(Math.Max(0, tileCount));
                invalid = 0;

                for (int i = 0; i < maxTiles; i++)
                {
                    int gx = br.ReadInt32();
                    int gy = br.ReadInt32();
                    long offset = br.ReadInt64();
                    int size = tileBytes;
                    if (isVar)
                    {
                        size = br.ReadInt32();
                        br.ReadInt32();  // reserved
                    }

                    if (gx == TilePackHeader.UNUSED_SENTINEL) continue;

                    // 안전장치: 크기/범위가 이상한 항목은 제외
                    if (size <= 0 || size > tileBytes ||
                        offset < dataStart || offset + size > fileLen)
                    {
                        invalid++;
                        continue;
                    }

                    index[(gx, gy)] = new TileLoc(offset, size);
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