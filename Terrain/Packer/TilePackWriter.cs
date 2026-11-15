using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Terrain.Packer;

namespace Terrain.Streamer
{
    /// <summary>
    /// raw 타일 파일들을 하나의 .pack 파일로 빌드한다.
    ///
    /// 파일명 패턴:
    ///   suffix 없음 : {tileName}_{gx}_{gy}.raw
    ///   suffix 있음 : {tileName}_{gx}_{gy}_{suffix}.raw
    ///
    /// [고정 길이 모드 (v1)] variableLength = false
    ///   모든 타일이 tileBytes 크기. 크기가 다른 파일은 스킵.
    ///
    /// [가변 길이 모드 (v2)] variableLength = true
    ///   파일 크기 그대로 저장, 인덱스에 size 기록.
    ///   tileBytes 인자는 무시되고, 헤더 TileBytes = 가장 큰 타일 크기.
    ///   0 바이트 파일:
    ///     - 신규 빌드 : 스킵
    ///     - 병합 빌드 : 해당 타일을 팩에서 "삭제" (재굽기 시 빈 타일 정리용)
    ///
    /// [병합 모드]
    ///   출력 경로에 .pack 파일이 이미 존재하면 기존 타일을 유지한 채,
    ///   소스 파일에 있는 타일만 upsert(추가/덮어쓰기)한다.
    ///   - 기존 팩과 모드(v1/v2)가 다르면 예외
    ///   - v1: 기존 팩의 TileBytes 와 _tileBytes 가 다르면 예외
    ///   - 병합 후 총 타일 수가 MaxTiles 를 초과하면 예외
    ///   - 임시 파일에 재기록 후 원본과 교체
    /// </summary>
    public class TilePackWriter
    {
        // ── 진행 상황 이벤트 ─────────────────────────────────────────
        public event Action<string> OnLog;
        public event Action<int, int> OnProgress;   // (current, total)

        // ── 설정 ─────────────────────────────────────────────────────
        private readonly string _inputFolder;
        private readonly string _outputPath;
        private readonly string _tileName;
        private readonly string _suffix;
        private readonly int _tileBytes;
        private readonly int _maxTiles;
        private readonly bool _variable;

        public TilePackWriter(
            string inputFolder,
            string outputPath,
            string tileName,
            string suffix,
            int tileBytes,
            int maxTiles = TilePackHeader.DEFAULT_MAX_TILES,
            bool variableLength = false)
        {
            _inputFolder = inputFolder;
            _outputPath = outputPath;
            _tileName = tileName;
            _suffix = suffix;
            _tileBytes = tileBytes;
            _maxTiles = maxTiles;
            _variable = variableLength;
        }

        // ── 팩 파일명 자동 생성 헬퍼 ─────────────────────────────────

        /// <summary>tileName + suffix 로 기본 팩 파일명을 생성한다.</summary>
        public static string MakeDefaultPackName(string tileName, string suffix)
        {
            if (string.IsNullOrWhiteSpace(suffix))
                return tileName + ".pack";
            return tileName + "_" + suffix + ".pack";
        }

        // ── 빌드 진입점 ──────────────────────────────────────────────

        /// <summary>
        /// 출력 파일이 없으면 새로 생성, 있으면 기존 팩에 병합(upsert)한다.
        /// </summary>
        public void Build()
        {
            bool exists = File.Exists(_outputPath);
            if (_variable)
            {
                if (exists) BuildMergeVar();
                else BuildNewVar();
            }
            else
            {
                if (exists) BuildMerge();
                else BuildNew();
            }
        }

        // ════════════════════════════════════════════════════════════
        //  v1 : 고정 길이
        // ════════════════════════════════════════════════════════════

        // ── 신규 빌드 ────────────────────────────────────────────────

        private void BuildNew()
        {
            var entries = CollectEntries();
            if (entries.Count == 0)
            {
                Log("매칭되는 raw 파일이 없습니다.");
                return;
            }

            if (entries.Count > _maxTiles)
                throw new InvalidOperationException(
                    string.Format("타일 수({0})가 MaxTiles({1})를 초과합니다.",
                        entries.Count, _maxTiles));

            Log(string.Format("[신규] 총 {0}개 타일 → {1}", entries.Count, _outputPath));

            EnsureOutputDir();

            using (var fs = new FileStream(
                _outputPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var bw = new BinaryWriter(fs, Encoding.ASCII))
            {
                WriteHeader(bw, entries.Count);
                WriteIndexBlock(bw, entries);
                WriteDataBlock(bw, entries, 0);
            }

            Log("빌드 완료.");
        }

        // ── 병합 빌드 ────────────────────────────────────────────────

        private void BuildMerge()
        {
            // ── 1. 새 소스 파일 수집 ─────────────────────────────────
            var newEntries = CollectEntries();
            if (newEntries.Count == 0)
            {
                Log("매칭되는 raw 파일이 없습니다. 기존 팩을 그대로 유지합니다.");
                return;
            }

            Log(string.Format("[병합] 소스 {0}개 파일 감지 → 기존 팩 로드 중...", newEntries.Count));

            // ── 2. 기존 팩 전체를 메모리로 로드 ─────────────────────
            // key: (gx, gy)  value: 타일 바이트 배열
            var merged = new Dictionary<(int, int), byte[]>();
            int existingMaxTiles;

            using (var reader = new TilePackReader(_outputPath))
            {
                if (reader.IsVariableLength)
                    throw new InvalidOperationException(
                        "기존 팩이 가변 길이(v2)입니다. 고정 길이(v1)로 병합할 수 없습니다.");

                // TileBytes 일치 확인
                if (reader.TileBytes != _tileBytes)
                    throw new InvalidOperationException(
                        string.Format(
                            "기존 팩의 TileBytes({0})와 현재 설정({1})이 다릅니다. " +
                            "병합할 수 없습니다.",
                            reader.TileBytes, _tileBytes));

                existingMaxTiles = reader.MaxTiles;

                Log(string.Format("  기존 팩: {0}개 타일 (MaxTiles={1})",
                    reader.TileCount, existingMaxTiles));

                // 기존 타일 전부 읽기
                foreach (var (gx, gy) in reader.GetAllTileKeys())
                {
                    byte[] buf = new byte[_tileBytes];
                    if (reader.TryRead(gx, gy, buf))
                        merged[(gx, gy)] = buf;
                    else
                        Log(string.Format("  [경고] 기존 타일 ({0},{1}) 읽기 실패 — 스킵", gx, gy));
                }
            }

            // ── 3. 새 소스 파일 upsert ───────────────────────────────
            int addedCount = 0;
            int replacedCount = 0;

            foreach (var (gx, gy, path) in newEntries)
            {
                var fileInfo = new FileInfo(path);
                if (fileInfo.Length != _tileBytes)
                {
                    Log(string.Format("  [경고] 크기 불일치 스킵: {0}  expected={1}  actual={2}",
                        Path.GetFileName(path), _tileBytes, fileInfo.Length));
                    continue;
                }

                byte[] buf = new byte[_tileBytes];
                using (var fs = new FileStream(
                    path, FileMode.Open, FileAccess.Read,
                    FileShare.Read, 65536, FileOptions.SequentialScan))
                {
                    int read = 0;
                    while (read < _tileBytes)
                    {
                        int n = fs.Read(buf, read, _tileBytes - read);
                        if (n <= 0) break;
                        read += n;
                    }
                }

                bool isReplace = merged.ContainsKey((gx, gy));
                merged[(gx, gy)] = buf;

                if (isReplace) replacedCount++;
                else addedCount++;
            }

            Log(string.Format("  upsert 결과: 추가 {0}개, 덮어쓰기 {1}개  →  합계 {2}개",
                addedCount, replacedCount, merged.Count));

            // ── 4. MaxTiles 결정: 기존·신규 중 더 큰 값 사용 ─────────
            int finalMaxTiles = Math.Max(existingMaxTiles, _maxTiles);

            if (merged.Count > finalMaxTiles)
                throw new InvalidOperationException(
                    string.Format(
                        "병합 후 타일 수({0})가 MaxTiles({1})를 초과합니다.",
                        merged.Count, finalMaxTiles));

            // ── 5. 병합된 전체 타일을 정렬된 리스트로 변환 ───────────
            var finalList = ToSortedList(merged);

            // ── 6. 임시 파일에 재기록 ────────────────────────────────
            string tmpPath = _outputPath + ".tmp";

            Log(string.Format("  임시 파일 재기록: {0}", tmpPath));

            EnsureOutputDir();

            using (var fs = new FileStream(
                tmpPath, FileMode.Create, FileAccess.Write, FileShare.None,
                bufferSize: 1 << 20))   // 1 MB 쓰기 버퍼
            using (var bw = new BinaryWriter(fs, Encoding.ASCII))
            {
                WriteMergedHeader(bw, finalList.Count, finalMaxTiles);
                WriteMergedIndexBlock(bw, finalList, finalMaxTiles);
                WriteMergedDataBlock(bw, finalList);
            }

            // ── 7. 원본과 교체 ───────────────────────────────────────
            ReplaceOutput(tmpPath);

            Log(string.Format("병합 완료. 최종 타일 수: {0}", merged.Count));
        }

        // ── 병합 전용 헤더/인덱스/데이터 기록 ───────────────────────

        private void WriteMergedHeader(BinaryWriter bw, int tileCount, int maxTiles)
        {
            bw.Write(Encoding.ASCII.GetBytes(TilePackHeader.MAGIC));
            bw.Write(TilePackHeader.VERSION_FIXED);
            bw.Write((uint)_tileBytes);
            bw.Write((uint)maxTiles);
            bw.Write((uint)tileCount);
            bw.Write(0L);   // padding
        }

        private void WriteMergedIndexBlock(
            BinaryWriter bw,
            List<(int gx, int gy, byte[] data)> entries,
            int maxTiles)
        {
            long dataStart = TilePackHeader.DataBlockOffset(maxTiles);
            long cursor = dataStart;

            foreach (var entry in entries)
            {
                bw.Write(entry.gx);
                bw.Write(entry.gy);
                bw.Write(cursor);
                cursor += _tileBytes;
            }

            int unused = maxTiles - entries.Count;
            for (int i = 0; i < unused; i++)
            {
                bw.Write(TilePackHeader.UNUSED_SENTINEL);
                bw.Write(0);
                bw.Write(0L);
            }
        }

        private void WriteMergedDataBlock(
            BinaryWriter bw,
            List<(int gx, int gy, byte[] data)> entries)
        {
            int total = entries.Count;
            for (int i = 0; i < total; i++)
            {
                bw.Write(entries[i].data, 0, _tileBytes);
                if (OnProgress != null) OnProgress(i + 1, total);
                Log(string.Format("  [{0}/{1}] ({2},{3}) 기록",
                    i + 1, total, entries[i].gx, entries[i].gy));
            }
        }

        // ── 신규 빌드 전용 기록 메서드 ──────────────────────────────

        private void WriteHeader(BinaryWriter bw, int tileCount)
        {
            bw.Write(Encoding.ASCII.GetBytes(TilePackHeader.MAGIC));
            bw.Write(TilePackHeader.VERSION_FIXED);
            bw.Write((uint)_tileBytes);
            bw.Write((uint)_maxTiles);
            bw.Write((uint)tileCount);
            bw.Write(0L);   // padding
        }

        private void WriteIndexBlock(BinaryWriter bw,
            List<(int gx, int gy, string path)> entries)
        {
            long dataStart = TilePackHeader.DataBlockOffset(_maxTiles);
            long cursor = dataStart;

            foreach (var entry in entries)
            {
                bw.Write(entry.Item1);  // gx
                bw.Write(entry.Item2);  // gy
                bw.Write(cursor);
                cursor += _tileBytes;
            }

            int unused = _maxTiles - entries.Count;
            for (int i = 0; i < unused; i++)
            {
                bw.Write(TilePackHeader.UNUSED_SENTINEL);
                bw.Write(0);
                bw.Write(0L);
            }
        }

        private void WriteDataBlock(BinaryWriter bw,
            List<(int gx, int gy, string path)> entries,
            int startIndex)
        {
            byte[] buf = new byte[_tileBytes];
            int total = entries.Count;

            for (int i = startIndex; i < total; i++)
            {
                int gx = entries[i].Item1;
                int gy = entries[i].Item2;
                string path = entries[i].Item3;

                using (var fs = new FileStream(
                    path, FileMode.Open, FileAccess.Read,
                    FileShare.Read, 65536, FileOptions.SequentialScan))
                {
                    if (fs.Length != _tileBytes)
                    {
                        Log(string.Format("[경고] 크기 불일치 스킵: {0}  expected={1}  actual={2}",
                            Path.GetFileName(path), _tileBytes, fs.Length));
                        Array.Clear(buf, 0, _tileBytes);
                    }
                    else
                    {
                        int read = 0;
                        while (read < _tileBytes)
                        {
                            int n = fs.Read(buf, read, _tileBytes - read);
                            if (n <= 0) break;
                            read += n;
                        }
                    }
                }

                bw.Write(buf, 0, _tileBytes);

                if (OnProgress != null) OnProgress(i + 1, total);
                Log(string.Format("  [{0}/{1}] ({2},{3}) 완료", i + 1, total, gx, gy));
            }
        }

        // ════════════════════════════════════════════════════════════
        //  v2 : 가변 길이
        // ════════════════════════════════════════════════════════════

        // ── 신규 빌드 ────────────────────────────────────────────────

        private void BuildNewVar()
        {
            var files = CollectEntries();
            var entries = new List<(int gx, int gy, string path, int size)>(files.Count);
            int maxSize = 0;
            int skippedEmpty = 0;
            long totalBytes = 0;

            foreach (var (gx, gy, path) in files)
            {
                long len = new FileInfo(path).Length;
                if (len <= 0) { skippedEmpty++; continue; }
                if (len > int.MaxValue)
                    throw new InvalidOperationException(
                        "타일 파일이 너무 큽니다 (2GB 초과): " + Path.GetFileName(path));

                entries.Add((gx, gy, path, (int)len));
                if (len > maxSize) maxSize = (int)len;
                totalBytes += len;
            }

            if (skippedEmpty > 0)
                Log(string.Format("  빈 파일 {0}개 스킵", skippedEmpty));

            if (entries.Count == 0)
            {
                Log("매칭되는 (비어 있지 않은) raw 파일이 없습니다.");
                return;
            }

            if (entries.Count > _maxTiles)
                throw new InvalidOperationException(
                    string.Format("타일 수({0})가 MaxTiles({1})를 초과합니다.",
                        entries.Count, _maxTiles));

            Log(string.Format("[신규·가변] 총 {0}개 타일, 최대 {1} bytes → {2}",
                entries.Count, maxSize, _outputPath));

            EnsureOutputDir();
            string tmpPath = _outputPath + ".tmp";

            using (var fs = new FileStream(
                tmpPath, FileMode.Create, FileAccess.Write, FileShare.None,
                bufferSize: 1 << 20))
            using (var bw = new BinaryWriter(fs, Encoding.ASCII))
            {
                var keys = new List<(int gx, int gy, int size)>(entries.Count);
                foreach (var e in entries) keys.Add((e.gx, e.gy, e.size));

                WriteHeaderV2(bw, entries.Count, _maxTiles, maxSize);
                WriteIndexBlockV2(bw, keys, _maxTiles);

                byte[] buf = new byte[maxSize];
                int total = entries.Count;
                for (int i = 0; i < total; i++)
                {
                    var e = entries[i];
                    int read = 0;
                    using (var src = new FileStream(
                        e.path, FileMode.Open, FileAccess.Read,
                        FileShare.Read, 65536, FileOptions.SequentialScan))
                    {
                        if (src.Length != e.size)
                            throw new IOException(
                                "빌드 중 파일 크기가 바뀌었습니다: " + Path.GetFileName(e.path));
                        while (read < e.size)
                        {
                            int n = src.Read(buf, read, e.size - read);
                            if (n <= 0) break;
                            read += n;
                        }
                    }
                    if (read != e.size)
                        throw new IOException(
                            string.Format("부분 읽기: {0} ({1}/{2})",
                                Path.GetFileName(e.path), read, e.size));

                    bw.Write(buf, 0, e.size);
                    if (OnProgress != null) OnProgress(i + 1, total);
                }
            }

            ReplaceOutput(tmpPath);

            Log(string.Format("빌드 완료. {0}개 타일, 데이터 {1:F2} MB, 평균 {2} bytes",
                entries.Count, totalBytes / (1024.0 * 1024.0), totalBytes / entries.Count));
        }

        // ── 병합 빌드 ────────────────────────────────────────────────

        private void BuildMergeVar()
        {
            var newEntries = CollectEntries();
            if (newEntries.Count == 0)
            {
                Log("매칭되는 raw 파일이 없습니다. 기존 팩을 그대로 유지합니다.");
                return;
            }

            Log(string.Format("[병합·가변] 소스 {0}개 파일 감지 → 기존 팩 로드 중...", newEntries.Count));

            var merged = new Dictionary<(int, int), byte[]>();
            int existingMaxTiles;

            using (var reader = new TilePackReader(_outputPath))
            {
                if (!reader.IsVariableLength)
                    throw new InvalidOperationException(
                        "기존 팩이 고정 길이(v1)입니다. 가변 길이(v2)로 병합할 수 없습니다. " +
                        "기존 팩을 지우고 새로 빌드하세요.");

                existingMaxTiles = reader.MaxTiles;
                Log(string.Format("  기존 팩: {0}개 타일 (MaxTiles={1}, 최대 {2} bytes)",
                    reader.TileCount, existingMaxTiles, reader.TileBytes));

                byte[] tmp = new byte[reader.TileBytes];
                foreach (var (gx, gy) in reader.GetAllTileKeys())
                {
                    if (reader.TryRead(gx, gy, tmp, out int len))
                    {
                        byte[] data = new byte[len];
                        Buffer.BlockCopy(tmp, 0, data, 0, len);
                        merged[(gx, gy)] = data;
                    }
                    else
                    {
                        Log(string.Format("  [경고] 기존 타일 ({0},{1}) 읽기 실패 — 스킵", gx, gy));
                    }
                }
            }

            // upsert / 0 바이트 = 삭제
            int added = 0, replaced = 0, removed = 0;
            foreach (var (gx, gy, path) in newEntries)
            {
                long len = new FileInfo(path).Length;
                if (len <= 0)
                {
                    if (merged.Remove((gx, gy))) removed++;
                    continue;
                }
                if (len > int.MaxValue)
                    throw new InvalidOperationException(
                        "타일 파일이 너무 큽니다 (2GB 초과): " + Path.GetFileName(path));

                byte[] data = File.ReadAllBytes(path);
                bool isReplace = merged.ContainsKey((gx, gy));
                merged[(gx, gy)] = data;
                if (isReplace) replaced++; else added++;
            }

            Log(string.Format("  upsert 결과: 추가 {0}개, 덮어쓰기 {1}개, 삭제 {2}개  →  합계 {3}개",
                added, replaced, removed, merged.Count));

            int finalMaxTiles = Math.Max(existingMaxTiles, _maxTiles);
            if (merged.Count > finalMaxTiles)
                throw new InvalidOperationException(
                    string.Format("병합 후 타일 수({0})가 MaxTiles({1})를 초과합니다.",
                        merged.Count, finalMaxTiles));

            var finalList = ToSortedList(merged);

            int maxSize = 1;   // 빈 팩이어도 헤더 TileBytes > 0 유지
            foreach (var e in finalList)
                if (e.data.Length > maxSize) maxSize = e.data.Length;

            string tmpPath = _outputPath + ".tmp";
            Log(string.Format("  임시 파일 재기록: {0}", tmpPath));
            EnsureOutputDir();

            using (var fs = new FileStream(
                tmpPath, FileMode.Create, FileAccess.Write, FileShare.None,
                bufferSize: 1 << 20))
            using (var bw = new BinaryWriter(fs, Encoding.ASCII))
            {
                var keys = new List<(int gx, int gy, int size)>(finalList.Count);
                foreach (var e in finalList) keys.Add((e.gx, e.gy, e.data.Length));

                WriteHeaderV2(bw, finalList.Count, finalMaxTiles, maxSize);
                WriteIndexBlockV2(bw, keys, finalMaxTiles);

                int total = finalList.Count;
                for (int i = 0; i < total; i++)
                {
                    bw.Write(finalList[i].data);
                    if (OnProgress != null) OnProgress(i + 1, total);
                }
            }

            ReplaceOutput(tmpPath);

            Log(string.Format("병합 완료. 최종 타일 수: {0}, 최대 {1} bytes", merged.Count, maxSize));
        }

        // ── v2 헤더/인덱스 기록 ─────────────────────────────────────

        private static void WriteHeaderV2(BinaryWriter bw, int tileCount, int maxTiles, int maxTileBytes)
        {
            bw.Write(Encoding.ASCII.GetBytes(TilePackHeader.MAGIC));
            bw.Write(TilePackHeader.VERSION_VAR);
            bw.Write((uint)maxTileBytes);
            bw.Write((uint)maxTiles);
            bw.Write((uint)tileCount);
            bw.Write(0L);   // padding
        }

        /// <summary>인덱스 순서 = 데이터 기록 순서. 호출자가 같은 순서로 데이터를 써야 한다.</summary>
        private static void WriteIndexBlockV2(BinaryWriter bw,
            List<(int gx, int gy, int size)> entries, int maxTiles)
        {
            long cursor = TilePackHeader.DataBlockOffset(maxTiles, TilePackHeader.VERSION_VAR);

            foreach (var e in entries)
            {
                bw.Write(e.gx);
                bw.Write(e.gy);
                bw.Write(cursor);
                bw.Write(e.size);
                bw.Write(0);     // reserved
                cursor += e.size;
            }

            int unused = maxTiles - entries.Count;
            for (int i = 0; i < unused; i++)
            {
                bw.Write(TilePackHeader.UNUSED_SENTINEL);
                bw.Write(0);
                bw.Write(0L);
                bw.Write(0);
                bw.Write(0);
            }
        }

        // ── 공통 헬퍼 ────────────────────────────────────────────────

        private List<(int gx, int gy, string path)> CollectEntries()
        {
            string patternStr = string.IsNullOrWhiteSpace(_suffix)
                ? string.Format(@"^{0}_(-?\d+)_(-?\d+)\.raw$", Regex.Escape(_tileName))
                : string.Format(@"^{0}_(-?\d+)_(-?\d+)_{1}\.raw$",
                    Regex.Escape(_tileName), Regex.Escape(_suffix));

            var regex = new Regex(patternStr, RegexOptions.IgnoreCase);
            var result = new List<(int, int, string)>();

            foreach (string path in Directory.GetFiles(_inputFolder, "*.raw"))
            {
                string name = Path.GetFileName(path);
                var m = regex.Match(name);
                if (!m.Success) continue;

                int gx = int.Parse(m.Groups[1].Value);
                int gy = int.Parse(m.Groups[2].Value);
                result.Add((gx, gy, path));
            }

            result.Sort((a, b) =>
            {
                int c = a.Item1.CompareTo(b.Item1);
                return c != 0 ? c : a.Item2.CompareTo(b.Item2);
            });

            return result;
        }

        private static List<(int gx, int gy, byte[] data)> ToSortedList(
            Dictionary<(int, int), byte[]> merged)
        {
            var list = new List<(int gx, int gy, byte[] data)>(merged.Count);
            foreach (var kv in merged)
                list.Add((kv.Key.Item1, kv.Key.Item2, kv.Value));

            list.Sort((a, b) =>
            {
                int c = a.gx.CompareTo(b.gx);
                return c != 0 ? c : a.gy.CompareTo(b.gy);
            });
            return list;
        }

        /// <summary>임시 파일로 원본 교체 (.bak 없이).</summary>
        private void ReplaceOutput(string tmpPath)
        {
            if (File.Exists(_outputPath)) File.Delete(_outputPath);
            File.Move(tmpPath, _outputPath);
        }

        private void EnsureOutputDir()
        {
            string dir = Path.GetDirectoryName(_outputPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
        }

        private void Log(string msg)
        {
            if (OnLog != null) OnLog(msg);
        }
    }
}