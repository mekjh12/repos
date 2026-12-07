using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Terrain
{
    /// <summary>
    /// .pack 파일 랜덤 접근 리더.
    ///
    /// ┌ 파일 포맷 ──────────────────────────────────────────────────┐
    /// │ [0x0000] Header     32 bytes                                │
    /// │ [0x0020] IndexBlock MaxTiles × 16 bytes (기본 1024 × 16)   │
    /// │ [0x4020] DataBlock  타일 데이터 순차 append                 │
    /// └────────────────────────────────────────────────────────────┘
    ///
    /// 생성 시 IndexBlock 전체를 1회 순회해
    /// Dictionary&lt;(gx,gy), offset&gt; 을 메모리에 구성한다.
    /// 이후 TryRead / HasTile 은 O(1) 딕셔너리 룩업으로 처리한다.
    ///
    /// ┌ 스레드 안전성 ──────────────────────────────────────────────┐
    /// │ · HasTile   : 인덱스는 생성 후 읽기 전용 → lock 없이 안전   │
    /// │ · TryRead   : FileStream 하나를 Seek+Read 하므로 _ioLock 으로 │
    /// │               한 묶음으로 보호 (메인 동기 로드 ↔ 백그라운드) │
    /// │ · Dispose   : _ioLock 안에서 닫음 → 읽는 중이면 끝날 때까지  │
    /// │               대기, 이후 TryRead 는 false 반환               │
    /// └────────────────────────────────────────────────────────────┘
    /// </summary>
    public sealed class TilePackReader : IDisposable
    {
        // ── Header 상수 ──────────────────────────────────────────────
        private const int HEADER_SIZE = 32;                                     // 헤더 크기 (bytes)
        private const int INDEX_ENTRY_BYTES = 16;                               // gx(4) + gy(4) + offset(8)
        private static readonly byte[] MAGIC = Encoding.ASCII.GetBytes("TILEPACK"); // 매직 바이트

        private const int GX_SENTINEL = int.MinValue;                           // 빈 인덱스 슬롯 표시

        // ── 필드 ────────────────────────────────────────────────────
        private readonly FileStream _stream;    // pack 파일 스트림 (단일, _ioLock 으로 보호)
        private readonly int _tileBytes;        // 타일 1개 크기 (bytes)
        private readonly int _maxTiles;         // 인덱스 슬롯 수
        private readonly int _tileCount;        // 실제 저장된 타일 수
        private readonly long _indexStart;      // IndexBlock 시작 오프셋 (= 0x0020)
        private readonly long _dataStart;       // DataBlock 시작 오프셋 (= 0x0020 + MaxTiles*16)

        private readonly Dictionary<(int gx, int gy), long> _index
            = new Dictionary<(int, int), long>();   // 타일 좌표 → 데이터 오프셋 (생성 후 읽기 전용)

        private readonly object _ioLock = new object();     // Seek+Read 원자성 보장용 잠금
        private bool _disposed = false;                     // Dispose 여부 (_ioLock 안에서만 접근)

        // ── 속성 ────────────────────────────────────────────────────
        /// <summary>타일 1개 데이터 크기 (bytes). 버퍼 크기 결정에 사용.</summary>
        public int TileBytes => _tileBytes;

        /// <summary>실제 저장된 타일 수.</summary>
        public int TileCount => _tileCount;

        /// <summary>인덱스 최대 슬롯 수.</summary>
        public int MaxTiles => _maxTiles;

        // ── 생성자 ──────────────────────────────────────────────────
        /// <summary>
        /// pack 파일을 열고 인덱스를 메모리에 로드한다.
        /// </summary>
        /// <param name="packPath">열 .pack 파일 경로</param>
        /// <exception cref="InvalidDataException">매직 바이트 또는 버전 불일치</exception>
        public TilePackReader(string packPath)
        {
            _stream = new FileStream(
                packPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 4096,
                FileOptions.RandomAccess);

            // ── Header 파싱 ──────────────────────────────────────────
            byte[] header = new byte[HEADER_SIZE];
            ReadFully(_stream, header, 0, HEADER_SIZE);

            // Magic 검증
            for (int i = 0; i < 8; i++)
                if (header[i] != MAGIC[i])
                    throw new InvalidDataException(
                        $"[TilePackReader] 매직 불일치: {packPath}");

            int version = BitConverter.ToInt32(header, 8);
            if (version != 1)
                throw new InvalidDataException(
                    $"[TilePackReader] 지원하지 않는 버전 {version}: {packPath}");

            _tileBytes = BitConverter.ToInt32(header, 12);
            _maxTiles = BitConverter.ToInt32(header, 16);
            _tileCount = BitConverter.ToInt32(header, 20);

            _indexStart = HEADER_SIZE;
            _dataStart = HEADER_SIZE + (long)_maxTiles * INDEX_ENTRY_BYTES;

            // ── IndexBlock 로드 ──────────────────────────────────────
            LoadIndex();
        }

        // ── 공개 API ────────────────────────────────────────────────

        /// <summary>
        /// 타일이 pack에 존재하는지 O(1)로 확인한다.
        /// 인덱스는 생성 후 변경되지 않으므로 어느 스레드에서나 lock 없이 호출 가능.
        /// </summary>
        public bool HasTile(int gx, int gy)
            => _index.ContainsKey((gx, gy));

        /// <summary>
        /// 타일 데이터를 buf 에 읽는다. 스레드 안전.
        /// buf 는 최소 TileBytes 크기여야 한다.
        /// </summary>
        /// <returns>성공하면 true, 타일 없음 / 읽기 실패 / Dispose 후에는 false</returns>
        public bool TryRead(int gx, int gy, byte[] buf)
        {
            if (!_index.TryGetValue((gx, gy), out long offset))
                return false;

            // Seek 와 Read 사이에 다른 스레드가 위치를 옮기지 못하게 한 묶음으로 잠근다.
            lock (_ioLock)
            {
                if (_disposed) return false;

                _stream.Seek(offset, SeekOrigin.Begin);
                int read = 0;
                while (read < _tileBytes)
                {
                    int n = _stream.Read(buf, read, _tileBytes - read);
                    if (n <= 0)
                    {
                        Console.WriteLine(
                            $"[TilePackReader] 부분 읽기: gx={gx} gy={gy}  read={read}/{_tileBytes}");
                        return false;
                    }
                    read += n;
                }
            }
            return true;
        }

        /// <summary>
        /// ArrayPool 에서 버퍼를 빌려 타일 데이터를 읽는다. 스레드 안전.
        /// 성공 시 caller 가 ArrayPool&lt;byte&gt;.Shared.Return() 으로 반납해야 한다.
        /// 실패 시 null 반환 (반납 불필요).
        /// </summary>
        public byte[] RentAndRead(int gx, int gy)
        {
            // 없는 타일이면 버퍼를 빌리지도 않는다.
            if (!_index.ContainsKey((gx, gy)))
                return null;

            byte[] buf = ArrayPool<byte>.Shared.Rent(_tileBytes);
            if (TryRead(gx, gy, buf))
                return buf;

            ArrayPool<byte>.Shared.Return(buf);
            return null;
        }

        // ── Dispose ─────────────────────────────────────────────────
        /// <summary>
        /// 진행 중인 읽기가 끝날 때까지 기다린 뒤 스트림을 닫는다.
        /// 이후의 TryRead / RentAndRead 는 예외 없이 실패(false / null)를 반환한다.
        /// </summary>
        public void Dispose()
        {
            lock (_ioLock)
            {
                if (_disposed) return;
                _disposed = true;
                _stream?.Dispose();
            }
        }

        // ── 내부 ────────────────────────────────────────────────────

        /// <summary>IndexBlock 전체를 순회해 딕셔너리를 구성한다. 생성자에서만 호출.</summary>
        private void LoadIndex()
        {
            _stream.Seek(_indexStart, SeekOrigin.Begin);

            byte[] entryBuf = new byte[INDEX_ENTRY_BYTES];

            for (int i = 0; i < _maxTiles; i++)
            {
                ReadFully(_stream, entryBuf, 0, INDEX_ENTRY_BYTES);

                int gx = BitConverter.ToInt32(entryBuf, 0);
                int gy = BitConverter.ToInt32(entryBuf, 4);
                long offset = BitConverter.ToInt64(entryBuf, 8);

                // sentinel 슬롯은 건너뜀
                if (gx == GX_SENTINEL) continue;

                _index[(gx, gy)] = offset;
            }
        }

        // ── 정적 헬퍼 ───────────────────────────────────────────────

        /// <summary>정확히 count 바이트를 읽을 때까지 반복한다.</summary>
        private static void ReadFully(Stream s, byte[] buf, int offset, int count)
        {
            int read = 0;
            while (read < count)
            {
                int n = s.Read(buf, offset + read, count - read);
                if (n <= 0)
                    throw new EndOfStreamException(
                        $"[TilePackReader] 예상보다 짧은 파일 (읽음={read}/{count})");
                read += n;
            }
        }
    }
}