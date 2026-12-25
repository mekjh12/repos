using Newtonsoft.Json;
using System;
using System.Drawing;
using System.IO;
using System.Text;

namespace BillBoard
{
    /// <summary>
    /// 구운 임포스터를 파일로 저장·불러오기. 같은 키·같은 설정이면 다시 굽지 않는다.
    ///
    ///   {key}.imp           본 캐시 — 설정·바운딩 구 + 압축한 그림 (읽어서 그대로 GPU 에 올림)
    ///   {key}.json          사람이 보는 메타데이터 (읽기에는 쓰지 않음)
    ///   {key}_albedo.png / {key}_normal.png               확인용 (SaveDebugImages 일 때)
    ///   {key}_albedo_grid.png / {key}_normal_grid.png     확인용 (불투명 + 칸 테두리)
    ///
    /// 예전 형식 (json + png 두 장, 또는 압축하지 않은 버전 1 의 .imp) 이면 그것을 읽고 압축한 .imp 로 바꿔 둔다 → 다시 굽지 않는다.
    ///
    /// .imp 형식 (little-endian)
    ///   char[4] "IMPC", u16 버전, u16 예약
    ///   i32 FrameSize, YawCount, PitchCount   f32 PitchMinDeg, PitchMaxDeg
    ///   i32 Supersample                       f32 Padding
    ///   f32 CenterX, CenterY, CenterZ, Radius i32 Width, Height
    ///   string Key, SourceName  (BinaryWriter 형식)
    ///   버전 2: i32 길이 + AlbedoBlocks 바이트, i32 길이 + NormalBlocks 바이트 (모든 밉)
    ///   버전 1: i32 길이 + Albedo 바이트, i32 길이 + NormalDepth 바이트 (읽기만)
    /// </summary>
    public sealed class ImpostorCache
    {
        private const string MAGIC = "IMPC";
        /// <summary>.imp 형식이 바뀌면 올린다. RAW_VERSION 도 아니면 버리고 다시 굽는다. (2 = 압축)</summary>
        public const ushort BINARY_VERSION = 2;
        /// <summary>압축하지 않은 예전 .imp. 읽어서 압축한다.</summary>
        private const ushort RAW_VERSION = 1;
        private const int IO_BUFFER = 1 << 20;

        public string Directory { get; }

        /// <summary>확인용 PNG 도 함께 저장 (느림: 2048² PNG 네 장). 기본 끔.</summary>
        public bool SaveDebugImages { get; set; } = false;

        public ImpostorCache(string directory)
        {
            if (string.IsNullOrEmpty(directory)) throw new ArgumentException("캐시 폴더가 비어 있습니다.", nameof(directory));
            Directory = directory;
            System.IO.Directory.CreateDirectory(directory);
        }

        public string BinaryPath(string key) => Path.Combine(Directory, SafeKey(key) + ".imp");
        public string MetadataPath(string key) => Path.Combine(Directory, SafeKey(key) + ".json");
        public string AlbedoPath(string key) => Path.Combine(Directory, SafeKey(key) + "_albedo.png");
        public string NormalPath(string key) => Path.Combine(Directory, SafeKey(key) + "_normal.png");
        public string AlbedoDebugPath(string key) => Path.Combine(Directory, SafeKey(key) + "_albedo_grid.png");
        public string NormalDebugPath(string key) => Path.Combine(Directory, SafeKey(key) + "_normal_grid.png");

        /// <summary>
        /// 캐시에서 불러온다. .imp → (없으면) 예전 json+png 순서.
        /// 파일이 없거나, 형식 버전·설정·크기가 다르면 false.
        /// </summary>
        public bool TryLoad(string key, ImpostorSettings expected, out ImpostorData data)
        {
            if (!TryLoadBinary(key, expected, out data) && !TryLoadPng(key, expected, out data)) return false;
            if (data.IsCompressed) return true;

            // 예전 형식에서 읽었다 → 압축하고, 다음부터 빠르게 읽도록 .imp 를 바꿔 둔다
            data.Compress();
            try { WriteBinary(data, BinaryPath(key)); }
            catch (Exception ex) { Console.WriteLine($"[Impostor] .imp 변환 저장 실패 '{key}': {ex.Message}"); }
            return true;
        }

        /// <summary>파일로 저장한다. 아직 압축하지 않았으면 압축한다 (data 의 압축 전 픽셀은 없어진다).</summary>
        public void Save(ImpostorData data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            data.Validate();
            string key = data.Key;

            System.IO.Directory.CreateDirectory(Directory);   // 실행 중에 폴더를 지웠어도 다시 만든다
            File.WriteAllText(MetadataPath(key),
                JsonConvert.SerializeObject(ImpostorMetadata.From(data), Formatting.Indented), Encoding.UTF8);

            if (SaveDebugImages && !data.IsCompressed)      // 압축하기 전의 픽셀로 그린다
            {
                int frame = data.Settings.FrameSize;
                ImpostorImageIO.SavePng(data.Albedo, data.Width, data.Height, AlbedoPath(key));
                ImpostorImageIO.SavePng(data.NormalDepth, data.Width, data.Height, NormalPath(key));
                ImpostorImageIO.SaveDebugPng(data.Albedo, data.Width, data.Height, AlbedoDebugPath(key), frame, Color.Red);
                ImpostorImageIO.SaveDebugPng(data.NormalDepth, data.Width, data.Height, NormalDebugPath(key), frame, Color.Lime);
            }

            data.Compress();
            WriteBinary(data, BinaryPath(key));
        }

        // =================================================================
        //  .imp (바이너리)
        // =================================================================

        private bool TryLoadBinary(string key, ImpostorSettings expected, out ImpostorData data)
        {
            data = null;
            string path = BinaryPath(key);
            if (!File.Exists(path)) return false;

            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, IO_BUFFER, FileOptions.SequentialScan))
                using (var r = new BinaryReader(fs, Encoding.UTF8))
                {
                    if (Encoding.ASCII.GetString(r.ReadBytes(4)) != MAGIC) return false;
                    ushort version = r.ReadUInt16();
                    if (version != BINARY_VERSION && version != RAW_VERSION) return false;
                    r.ReadUInt16();

                    var settings = new ImpostorSettings
                    {
                        FrameSize = r.ReadInt32(),
                        YawCount = r.ReadInt32(),
                        PitchCount = r.ReadInt32(),
                        PitchMinDeg = r.ReadSingle(),
                        PitchMaxDeg = r.ReadSingle(),
                        Supersample = r.ReadInt32(),
                        Padding = r.ReadSingle(),
                    };
                    if (expected != null && !settings.SameLayout(expected)) return false;

                    var d = new ImpostorData
                    {
                        Settings = settings,
                        CenterX = r.ReadSingle(),
                        CenterY = r.ReadSingle(),
                        CenterZ = r.ReadSingle(),
                        Radius = r.ReadSingle(),
                        Width = r.ReadInt32(),
                        Height = r.ReadInt32(),
                    };
                    d.Key = r.ReadString();
                    d.SourceName = r.ReadString();
                    if (string.IsNullOrEmpty(d.Key)) d.Key = key;

                    if (version == RAW_VERSION)
                    {
                        int expectedBytes = d.Width * d.Height * 4;
                        d.Albedo = ReadBlock(r, expectedBytes);
                        d.NormalDepth = ReadBlock(r, expectedBytes);
                        if (d.Albedo == null || d.NormalDepth == null) return false;
                    }
                    else
                    {
                        int levels = settings.MipLevels;
                        d.AlbedoBlocks = ReadBlock(r, ImpostorBlockCompressor.GetTotalBytes(d.Width, d.Height, levels, ImpostorBlockCompressor.COLOR_ALPHA_BLOCK));
                        d.NormalBlocks = ReadBlock(r, ImpostorBlockCompressor.GetTotalBytes(d.Width, d.Height, levels, ImpostorBlockCompressor.COLOR_BLOCK));
                        if (!d.IsCompressed) return false;
                    }

                    d.Validate();
                    data = d;
                    return true;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Impostor] .imp 읽기 실패 '{key}': {ex.Message}");
                data = null;
                return false;
            }
        }

        /// <summary>길이가 맞지 않거나 파일이 잘렸으면 null.</summary>
        private static byte[] ReadBlock(BinaryReader r, int expectedBytes)
        {
            int len = r.ReadInt32();
            if (len != expectedBytes) return null;
            byte[] bytes = r.ReadBytes(len);
            return bytes.Length == len ? bytes : null;
        }

        /// <summary>압축한 임포스터를 쓴다. 임시 파일에 다 쓴 뒤 바꿔 넣는다 → 쓰다 멈춰도 깨진 .imp 가 남지 않는다.</summary>
        private static void WriteBinary(ImpostorData d, string path)
        {
            d.Validate();
            string tmp = path + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, IO_BUFFER))
            using (var w = new BinaryWriter(fs, Encoding.UTF8))
            {
                w.Write(Encoding.ASCII.GetBytes(MAGIC));
                w.Write(BINARY_VERSION);
                w.Write((ushort)0);

                ImpostorSettings s = d.Settings;
                w.Write(s.FrameSize);
                w.Write(s.YawCount);
                w.Write(s.PitchCount);
                w.Write(s.PitchMinDeg);
                w.Write(s.PitchMaxDeg);
                w.Write(s.Supersample);
                w.Write(s.Padding);

                w.Write(d.CenterX);
                w.Write(d.CenterY);
                w.Write(d.CenterZ);
                w.Write(d.Radius);
                w.Write(d.Width);
                w.Write(d.Height);
                w.Write(d.Key ?? "");
                w.Write(d.SourceName ?? "");

                w.Write(d.AlbedoBlocks.Length);
                w.Write(d.AlbedoBlocks);
                w.Write(d.NormalBlocks.Length);
                w.Write(d.NormalBlocks);
            }

            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        // =================================================================
        //  예전 형식 (json + png) — 읽기만
        // =================================================================

        private bool TryLoadPng(string key, ImpostorSettings expected, out ImpostorData data)
        {
            data = null;
            string meta = MetadataPath(key), albedo = AlbedoPath(key), normal = NormalPath(key);
            if (!File.Exists(meta) || !File.Exists(albedo) || !File.Exists(normal)) return false;

            try
            {
                var m = JsonConvert.DeserializeObject<ImpostorMetadata>(File.ReadAllText(meta, Encoding.UTF8));
                if (m == null || m.Version != ImpostorMetadata.CURRENT_VERSION) return false;

                ImpostorSettings settings = m.ToSettings();
                if (expected != null && !settings.SameLayout(expected)) return false;

                byte[] a = ImpostorImageIO.LoadPng(albedo, out int aw, out int ah);
                byte[] n = ImpostorImageIO.LoadPng(normal, out int nw, out int nh);
                if (aw != m.Width || ah != m.Height || nw != m.Width || nh != m.Height) return false;

                data = new ImpostorData
                {
                    Key = m.Key ?? key,
                    SourceName = m.SourceName,
                    Settings = settings,
                    CenterX = m.CenterX,
                    CenterY = m.CenterY,
                    CenterZ = m.CenterZ,
                    Radius = m.Radius,
                    Width = m.Width,
                    Height = m.Height,
                    Albedo = a,
                    NormalDepth = n,
                };
                data.Validate();
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Impostor] PNG 캐시 읽기 실패 '{key}': {ex.Message}");
                data = null;
                return false;
            }
        }

        /// <summary>파일 이름에 쓸 수 없는 문자를 '_' 로.</summary>
        public static string SafeKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return "impostor";
            var sb = new StringBuilder(key.Length);
            char[] invalid = Path.GetInvalidFileNameChars();
            foreach (char c in key) sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
            return sb.ToString();
        }
    }
}