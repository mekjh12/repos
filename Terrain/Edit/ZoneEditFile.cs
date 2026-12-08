using System;
using System.Globalization;
using System.IO;

namespace Terrain.Edit
{
    /// <summary>
    /// 존 편집 파일(.edit) 읽기 / 쓰기. 상태 없음 → 어느 스레드에서나 호출 가능.
    ///
    /// ┌ 파일 포맷 (little-endian) ─────────────────────────────────┐
    /// │ [0]  Magic        4  "ZEDT"                               │
    /// │ [4]  Version      4  1                                    │
    /// │ [8]  Zx           4                                       │
    /// │ [12] Zy           4                                       │
    /// │ [16] TileSize     4  257                                  │
    /// │ [20] PackSize     8  원본 near_elev.pack 크기 (참고용)    │
    /// │ [28] PackTime     8  원본 pack 수정시각 ticks (참고용)    │
    /// │ [36] Reserved     4                                       │
    /// │ [40] Delta        float32 × 257²                          │
    /// └────────────────────────────────────────────────────────────┘
    ///
    /// 경로 : {basePath}/edits/zone_{zx}_{zy}.edit
    /// 쓰기 : {경로}.tmp 에 쓴 뒤 교체 → 쓰는 도중 꺼져도 기존 파일 유지.
    /// </summary>
    public static class ZoneEditFile
    {
        // ── 상수 ─────────────────────────────────────────────────────
        public const string FOLDER_NAME = "edits";      // 편집 폴더 이름
        public const string FILE_EXT = ".edit";         // 편집 파일 확장자
        private const string TMP_EXT = ".tmp";          // 임시 파일 확장자
        private const string FILE_PREFIX = "zone_";     // 파일 이름 접두사

        private const int VERSION = 1;                  // 포맷 버전
        private const int HEADER_SIZE = 40;             // 헤더 크기 (bytes)
        private const int DATA_SIZE = ZoneEditData.TEXEL_COUNT * sizeof(float);     // 델타 본문 크기 (bytes)
        private const long FILE_SIZE = HEADER_SIZE + DATA_SIZE;                     // 정상 파일 크기 (bytes)
        private static readonly byte[] MAGIC = { (byte)'Z', (byte)'E', (byte)'D', (byte)'T' };  // 매직 바이트

        // ── 구조체 ───────────────────────────────────────────────────
        /// <summary>원본 pack 식별 정보. 재베이크 여부 참고용.</summary>
        public struct PackSignature
        {
            public long Size;           // pack 파일 크기 (bytes)
            public long LastWriteTicks; // pack 수정시각 (UTC ticks)
        }

        // ── 공개 정적 함수 ───────────────────────────────────────────
        /// <summary>편집 폴더 경로 ({basePath}/edits).</summary>
        public static string GetFolderPath(string basePath)
        {
            return Path.Combine(basePath, FOLDER_NAME);
        }

        /// <summary>존 편집 파일 경로.</summary>
        public static string GetFilePath(string folder, int zx, int zy)
        {
            string name = FILE_PREFIX
                + zx.ToString(CultureInfo.InvariantCulture) + "_"
                + zy.ToString(CultureInfo.InvariantCulture)
                + FILE_EXT;
            return Path.Combine(folder, name);
        }

        /// <summary>파일 이름(zone_{zx}_{zy}.edit)에서 존 좌표를 꺼낸다. 음수 좌표도 허용.</summary>
        public static bool TryParseKey(string fileName, out int zx, out int zy)
        {
            zx = 0;
            zy = 0;

            string name = Path.GetFileName(fileName);
            if (string.IsNullOrEmpty(name)) return false;
            if (!name.EndsWith(FILE_EXT, StringComparison.OrdinalIgnoreCase)) return false;
            if (!name.StartsWith(FILE_PREFIX, StringComparison.OrdinalIgnoreCase)) return false;

            // "zone_" 와 ".edit" 사이: "{zx}_{zy}"  ('-' 는 '_' 가 아니므로 음수도 안전하게 나뉜다)
            string body = name.Substring(FILE_PREFIX.Length,
                name.Length - FILE_PREFIX.Length - FILE_EXT.Length);
            string[] parts = body.Split('_');
            if (parts.Length != 2) return false;

            return int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out zx)
                && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out zy);
        }

        /// <summary>pack 파일의 크기와 수정시각으로 서명을 만든다. 파일이 없으면 0.</summary>
        public static PackSignature MakePackSignature(string packPath)
        {
            var sig = new PackSignature();
            try
            {
                var info = new FileInfo(packPath);
                if (info.Exists)
                {
                    sig.Size = info.Length;
                    sig.LastWriteTicks = info.LastWriteTimeUtc.Ticks;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                // 서명은 참고용이므로 실패하면 0 으로 둔다
            }
            return sig;
        }

        /// <summary>
        /// 편집 파일을 읽는다.
        /// 크기, 헤더 검증(매직, 버전, 좌표, 타일 크기)에 실패하면 false.
        /// </summary>
        public static bool TryRead(string path, int zx, int zy,
            out float[] delta, out PackSignature signature)
        {
            delta = null;
            signature = default(PackSignature);

            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (fs.Length != FILE_SIZE)
                    {
                        Console.WriteLine($"[ZoneEditFile] 파일 크기 불일치: {path}  ({fs.Length} / {FILE_SIZE})");
                        return false;
                    }

                    byte[] header = new byte[HEADER_SIZE];
                    ReadFully(fs, header, HEADER_SIZE);
                    if (!ValidateHeader(header, zx, zy, out signature))
                    {
                        Console.WriteLine($"[ZoneEditFile] 헤더 검증 실패: {path}");
                        return false;
                    }

                    byte[] data = new byte[DATA_SIZE];
                    ReadFully(fs, data, DATA_SIZE);

                    var result = new float[ZoneEditData.TEXEL_COUNT];
                    Buffer.BlockCopy(data, 0, result, 0, DATA_SIZE);
                    delta = result;
                    return true;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Console.WriteLine($"[ZoneEditFile] 읽기 실패: {path}  {ex.Message}");
                delta = null;
                return false;
            }
        }

        /// <summary>
        /// 편집 파일을 원자적으로 쓴다 (임시 파일 → 교체).
        /// 실패하면 false, 기존 파일은 그대로 남는다.
        /// </summary>
        public static bool Write(string path, int zx, int zy,
            float[] delta, PackSignature signature)
        {
            if (delta == null || delta.Length != ZoneEditData.TEXEL_COUNT) return false;

            string tmp = path + TMP_EXT;
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                byte[] header = new byte[HEADER_SIZE];
                WriteHeader(header, zx, zy, signature);

                byte[] data = new byte[DATA_SIZE];
                Buffer.BlockCopy(delta, 0, data, 0, DATA_SIZE);

                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    fs.Write(header, 0, HEADER_SIZE);
                    fs.Write(data, 0, DATA_SIZE);
                    fs.Flush(true);     // 디스크까지 내린 뒤에 교체
                }

                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Console.WriteLine($"[ZoneEditFile] 쓰기 실패: {path}  {ex.Message}");
                TryDeleteFile(tmp);
                return false;
            }
        }

        /// <summary>편집 파일을 지운다. 없으면 아무것도 하지 않는다.</summary>
        public static void Delete(string path)
        {
            TryDeleteFile(path);
            TryDeleteFile(path + TMP_EXT);
        }

        // ── 비공개 정적 함수 ─────────────────────────────────────────
        /// <summary>헤더 40 bytes 를 buf 에 기록한다.</summary>
        private static void WriteHeader(byte[] buf, int zx, int zy, PackSignature signature)
        {
            Array.Copy(MAGIC, 0, buf, 0, MAGIC.Length);
            Array.Copy(BitConverter.GetBytes(VERSION), 0, buf, 4, 4);
            Array.Copy(BitConverter.GetBytes(zx), 0, buf, 8, 4);
            Array.Copy(BitConverter.GetBytes(zy), 0, buf, 12, 4);
            Array.Copy(BitConverter.GetBytes(ZoneEditData.TILE_SIZE), 0, buf, 16, 4);
            Array.Copy(BitConverter.GetBytes(signature.Size), 0, buf, 20, 8);
            Array.Copy(BitConverter.GetBytes(signature.LastWriteTicks), 0, buf, 28, 8);
            // [36] Reserved 4 bytes : 0 (새 배열이라 이미 0)
        }

        /// <summary>헤더를 검증하고 서명을 꺼낸다.</summary>
        private static bool ValidateHeader(byte[] buf, int zx, int zy, out PackSignature signature)
        {
            signature = default(PackSignature);

            for (int i = 0; i < MAGIC.Length; i++)
                if (buf[i] != MAGIC[i]) return false;

            if (BitConverter.ToInt32(buf, 4) != VERSION) return false;
            if (BitConverter.ToInt32(buf, 8) != zx) return false;
            if (BitConverter.ToInt32(buf, 12) != zy) return false;
            if (BitConverter.ToInt32(buf, 16) != ZoneEditData.TILE_SIZE) return false;

            signature.Size = BitConverter.ToInt64(buf, 20);
            signature.LastWriteTicks = BitConverter.ToInt64(buf, 28);
            return true;
        }

        /// <summary>정확히 count 바이트를 읽을 때까지 반복한다. 모자라면 EndOfStreamException.</summary>
        private static void ReadFully(Stream s, byte[] buf, int count)
        {
            int read = 0;
            while (read < count)
            {
                int n = s.Read(buf, read, count - read);
                if (n <= 0) throw new EndOfStreamException("[ZoneEditFile] 예상보다 짧은 파일");
                read += n;
            }
        }

        /// <summary>파일을 지운다. 실패해도 예외를 던지지 않는다.</summary>
        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // 삭제 실패는 무시 (임시 파일 정리 용도)
            }
        }
    }
}