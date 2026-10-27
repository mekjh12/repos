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

        public TilePackWriter(
            string inputFolder,
            string outputPath,
            string tileName,
            string suffix,
            int tileBytes,
            int maxTiles = TilePackHeader.DEFAULT_MAX_TILES)
        {
            _inputFolder = inputFolder;
            _outputPath = outputPath;
            _tileName = tileName;
            _suffix = suffix;
            _tileBytes = tileBytes;
            _maxTiles = maxTiles;
        }

        // ── 팩 파일명 자동 생성 헬퍼 ─────────────────────────────────

        /// <summary>tileName + suffix 로 기본 팩 파일명을 생성한다.</summary>
        public static string MakeDefaultPackName(string tileName, string suffix)
        {
            if (string.IsNullOrWhiteSpace(suffix))
                return tileName + ".pack";
            return tileName + "_" + suffix + ".pack";
        }

        // ── 빌드 ─────────────────────────────────────────────────────

        /// <summary>
        /// 입력 폴더에서 패턴에 맞는 raw 파일을 모두 찾아 pack 파일을 생성한다.
        /// 기존 pack 파일이 있으면 덮어쓴다.
        /// </summary>
        public void Build()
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

            Log(string.Format("총 {0}개 타일 발견 → {1}", entries.Count, _outputPath));

            string dir = Path.GetDirectoryName(_outputPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);

            using (var fs = new FileStream(
                _outputPath, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var bw = new BinaryWriter(fs, Encoding.ASCII))
            {
                WriteHeader(bw, entries.Count);
                WriteIndexBlock(bw, entries);
                WriteDataBlock(bw, entries);
            }

            Log("빌드 완료.");
        }

        // ── private ──────────────────────────────────────────────────

        private List<(int gx, int gy, string path)> CollectEntries()
        {
            // 패턴: {tileName}_{gx}_{gy}.raw  또는  {tileName}_{gx}_{gy}_{suffix}.raw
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

        private void WriteHeader(BinaryWriter bw, int tileCount)
        {
            bw.Write(Encoding.ASCII.GetBytes(TilePackHeader.MAGIC));
            bw.Write(TilePackHeader.VERSION);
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
            List<(int gx, int gy, string path)> entries)
        {
            byte[] buf = new byte[_tileBytes];
            int total = entries.Count;

            for (int i = 0; i < total; i++)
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

        private void Log(string msg)
        {
            if (OnLog != null) OnLog(msg);
        }
    }
}